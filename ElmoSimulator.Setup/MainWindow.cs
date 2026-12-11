using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ElmoSimulator.Setup;

/// <summary>
/// The release wizard: welcome → game folder → prerequisites → install → play.
/// Code-only WPF on purpose: one file, no XAML generator, easy to audit.
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly Brush Bg = Theme.Bg;
    private static readonly Brush Panel = Theme.Panel;
    private static readonly Brush Fg = Theme.Fg;
    private static readonly Brush Muted = Theme.Muted;
    private static readonly Brush Accent = Theme.Accent;
    private static readonly Brush Ok = Theme.Ok;
    private static readonly Brush Bad = Theme.Bad;

    private readonly InstallerService service = new();
    private readonly List<GameInstall> installs = new();
    private readonly string[] stepNames = { "Welcome", "Game folder", "Prerequisites", "Install", "Play" };

    private int step;
    private GameInstall? selected;
    private bool postgresOk;
    private bool installOk;
    private InstallerService.PostgresInstall? detectedPostgres;
    private bool prereqScanned;

    /// <summary>QA: pretend no PostgreSQL is registered, so the portable path can be exercised.</summary>
    public static bool ForcePortable;
    private string thumbprint = "";

    private readonly StackPanel stepList = new();
    private readonly ContentControl body = new();
    private readonly Button backButton;
    private readonly Button nextButton;
    private readonly TextBlock status = new();

    /// <summary>The install outcome, in the page rather than only in the log — a fresh-VM user needs to be told the
    /// install succeeded and that **Next** is the way forward (P538).</summary>
    private readonly TextBlock installResult = new()
    {
        Foreground = Ok,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 10),
        Visibility = Visibility.Collapsed,
    };

    // Prerequisite fields (created once, read during install).
    private readonly TextBox hostBox = Field("localhost");
    private readonly TextBox portBox = Field("5432");
    private readonly TextBox userBox = Field("postgres");
    private readonly PasswordBox passwordBox = new()
    {
        Password = "password", Width = 220, Background = Theme.FieldBg, Foreground = Fg,
        BorderBrush = Theme.BorderColor, Style = Theme.PasswordFieldStyle,
    };
    private readonly TextBlock probeResult = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock portResult = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar pgProgress = new()
    {
        Height = 6, Minimum = 0, Maximum = 100, Value = 0,
        Background = Theme.FieldBg, Foreground = Accent, BorderBrush = Theme.BorderColor,
        Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 6),
    };
    private readonly TextBlock pgInstallStatus = new() { Foreground = Muted, TextWrapping = TextWrapping.Wrap };
    private readonly Button pgInstallButton = new();
    private StackPanel? pgInstallPanel;

    // Install log.
    private readonly CheckBox defenderExclusion = new()
    {
        Content = "Add a Windows Defender exclusion for the game folder (asks for administrator)",
        IsChecked = true,
        Foreground = Fg,
        Margin = new Thickness(0, 0, 0, 6),
    };
    private readonly TextBlock defenderNote = new()
    {
        Text = "Windows Defender flags our launcher — an unsigned program that patches the game in memory — as "
             + "Trojan:Win32/Bearfoos.A!ml. That is a false positive, but Defender quarantines the file without an "
             + "exclusion and Launch game stops working.",
        Foreground = Muted,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 12),
    };

    private readonly TextBox installLog = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        Background = Theme.FieldBg,
        Foreground = Fg,
        BorderBrush = Theme.BorderColor,
        Style = Theme.FieldStyle,
        Height = 300,
        FontFamily = new FontFamily("Consolas"),
        FontSize = 12,
    };

    private readonly TextBlock finishStatus = new() { Foreground = Muted, Margin = new Thickness(0, 10, 0, 0) };

    public MainWindow(int startStep = 0)
    {
        Title = "ElmoSimulator — setup";
        // PNG, not the .ico: WPF's decoder rejects the multi-size ico Pillow writes
        // (System.IO.FileFormatException at construction, which killed the whole window).
        // Guarded as well - a missing cosmetic asset must never stop the installer.
        try
        {
            Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/app-256.png"));
        }
        catch (Exception)
        {
            // Keep the default icon.
        }
        Width = 940;
        Height = 660;
        Background = Bg;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        installs.AddRange(service.Discover());

        // The setup is an installer only: it always starts at Welcome, even after an install (that is
        // then a repair). Running the server is ElmoSimulator.Client's job.

        AllowDrop = true;
        Drop += (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } dropped)
                AdoptFolder(dropped[0]);
        };

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var left = new Border
        {
            Background = Panel,
            Padding = new Thickness(20),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = "ELMOSIMULATOR",
                        FontSize = 18,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Accent,
                        Margin = new Thickness(0, 0, 0, 4),
                    },
                    new TextBlock
                    {
                        Text = "Private server setup",
                        FontSize = 12,
                        Foreground = Muted,
                        Margin = new Thickness(0, 0, 0, 24),
                    },
                    stepList,
                },
            },
        };
        Grid.SetColumn(left, 0);
        root.Children.Add(left);

        var right = new Grid();
        right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var content = new Border { Padding = new Thickness(32, 24, 32, 8), Child = body };
        Grid.SetRow(content, 0);
        right.Children.Add(content);

        backButton = MakeButton("Back", () => ShowStep(step - 1));
        nextButton = MakeButton("Next", Advance, primary: true);
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(24, 0, 24, 18),
            Children = { status, backButton, nextButton },
        };
        status.Foreground = Muted;
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(0, 0, 16, 0);
        Grid.SetRow(bar, 1);
        right.Children.Add(bar);

        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        Content = root;

        ShowStep(Math.Clamp(startStep, 0, 4));
        RefreshStepList();

        // Dark title bar (Windows 10 1809+), so the OS chrome matches the wizard.
        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            int enabled = 1;
            _ = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    // ---- chrome --------------------------------------------------------------------------

    private static TextBox Field(string text) => new()
    {
        Text = text, Width = 220, Background = Theme.FieldBg, Foreground = Fg,
        BorderBrush = Theme.BorderColor, Style = Theme.FieldStyle,
    };

    private Button MakeButton(string text, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            Margin = new Thickness(8, 0, 0, 0),
            Style = primary ? Theme.PrimaryButtonStyle : Theme.ButtonStyle,
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Fg,
        Margin = new Thickness(0, 0, 0, 14),
    };

    private TextBlock Para(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Muted,
        Margin = new Thickness(0, 0, 0, 10), LineHeight = 20,
    };

    private void RefreshStepList()
    {
        stepList.Children.Clear();
        for (int i = 0; i < stepNames.Length; i++)
        {
            stepList.Children.Add(new TextBlock
            {
                Text = $"{(i == step ? "▸ " : "   ")}{i + 1}. {stepNames[i]}",
                Foreground = i == step ? Accent : (i < step ? Ok : Muted),
                FontSize = 13,
                Margin = new Thickness(0, 0, 0, 10),
            });
        }
    }

    private void ShowStep(int index)
    {
        step = Math.Clamp(index, 0, stepNames.Length - 1);
        body.Content = step switch
        {
            0 => WelcomePage(),
            1 => FolderPage(),
            2 => PrereqPage(),
            3 => InstallPage(),
            4 => FinishPage(),
            _ => WelcomePage(),
        };
        RefreshStepList();
        backButton.IsEnabled = step > 0 && step < 4;
        nextButton.IsEnabled = CanAdvance();
        nextButton.Content = step == 3 ? "Continue" : step == 4 ? "Done" : "Next";
        status.Text = step == 1 && selected is not null && !selected.Supported
            ? "This build is not supported — choose another folder."
            : "";
    }

    private void Advance()
    {
        if (step == 4)
        {
            Close();
            return;
        }
        if (CanAdvance()) ShowStep(step + 1);
    }

    private bool CanAdvance() => step switch
    {
        1 => selected is { Supported: true },
        2 => postgresOk,   // the runtime ships with the build, so it is reported, not required
        3 => installOk,
        _ => true,
    };

    // ---- pages ---------------------------------------------------------------------------

    private UIElement WelcomePage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Welcome"));
        panel.Children.Add(Para(
            "This wizard installs the ElmoSimulator private server for Girls' Frontline 2: Exilium. " +
            "It finds the game you already own, prepares the local certificate and database, deploys the " +
            "patcher, and starts the server and the game."));
        panel.Children.Add(Para(
            "Nothing here modifies the game's data files. The patcher is two files placed next to " +
            "GF2_Exilium.exe, and the certificate is installed for your Windows account only."));

        var found = new TextBlock
        {
            Text = installs.Count == 0
                ? "No game installation detected yet — the next page lets you browse for one."
                : $"Detected {installs.Count} installation(s):",
            Foreground = installs.Count == 0 ? Muted : Ok,
            Margin = new Thickness(0, 10, 0, 6),
        };
        panel.Children.Add(found);

        foreach (GameInstall install in installs)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"  {install.Version}  ·  {install.Path}",
                Foreground = install.Supported ? Fg : Muted,
                Margin = new Thickness(0, 0, 0, 4),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        return panel;
    }

    private UIElement FolderPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Game folder"));
        panel.Children.Add(Para(
            "Pick the game's install folder — the one with GF2_Exilium.exe in it. Not sure? " +
            "Pick the folder above it: for the Darkwinter client that is GF2Exilium (the one containing " +
            "“GF2 Game”), for Steam it is EXILIUM. The wizard finds GF2_Exilium.exe itself and shows the " +
            "build it found. A copied install works the same way."));

        var choose = MakeButton("Select install folder…", BrowseFolder);
        choose.HorizontalAlignment = HorizontalAlignment.Left;
        choose.Margin = new Thickness(0, 0, 0, 8);
        panel.Children.Add(choose);

        panel.Children.Add(new TextBlock
        {
            Text = "Detected automatically (the original install; copies are not registered):",
            Foreground = Muted,
            Margin = new Thickness(0, 4, 0, 6),
        });

        var detail = new TextBlock { Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };

        var list = new ListBox
        {
            Height = 150,
            Background = Theme.FieldBg,
            Foreground = Fg,
            BorderBrush = Theme.BorderColor,
            ItemContainerStyle = Theme.ListItemStyle,
            Padding = new Thickness(4),
            Margin = new Thickness(0, 0, 0, 10),
        };
        foreach (GameInstall install in installs)
        {
            var item = new ListBoxItem
            {
                Content = $"{install.Version}   ·   {install.Source}\n{install.Path}",
                Tag = install,
                Foreground = install.Supported ? Fg : Muted,
                Padding = new Thickness(8, 5, 8, 5),
            };
            list.Items.Add(item);
            if (install.Path == selected?.Path) list.SelectedItem = item;
        }
        if (list.SelectedItem is null && list.Items.Count > 0) list.SelectedIndex = 0;
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is ListBoxItem { Tag: GameInstall install })
            {
                selected = install;
                detail.Text = $"{install.Detail}\nBuild: {install.BuildId ?? "unknown"}";
                detail.Foreground = install.Supported ? Ok : Bad;
                status.Text = install.Supported ? "" : "This build is not supported — choose another folder.";
                nextButton.IsEnabled = CanAdvance();
            }
        };

        // The initial selection is set before the handler exists, so adopt it explicitly —
        // otherwise Next starts disabled until the user clicks a row.
        if (list.SelectedItem is ListBoxItem { Tag: GameInstall preselected })
        {
            selected = preselected;
            detail.Text = $"{preselected.Detail}\nBuild: {preselected.BuildId ?? "unknown"}";
            detail.Foreground = preselected.Supported ? Ok : Bad;
        }

        var scan = MakeButton("Scan drives", () =>
        {
            var found = service.ScanDrives(m => status.Text = m);
            foreach (GameInstall install in found)
            {
                if (installs.All(i => !i.Path.Equals(install.Path, StringComparison.OrdinalIgnoreCase)))
                    installs.Add(install);
            }
            ShowStep(1);
        });
        scan.HorizontalAlignment = HorizontalAlignment.Left;
        scan.Margin = new Thickness(0, 0, 0, 10);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(scan);

        if (selected is not null)
        {
            detail.Text = $"{selected.Detail}\nBuild: {selected.BuildId ?? "unknown"}";
            detail.Foreground = selected.Supported ? Ok : Bad;
        }

        panel.Children.Add(list);
        panel.Children.Add(buttons);
        panel.Children.Add(detail);
        return panel;
    }

    private void BrowseFolder()
    {
        string initial = InstallerService.LoadLastFolder() is { Length: > 0 } remembered && Directory.Exists(remembered)
            ? Path.GetDirectoryName(remembered) ?? remembered
            : installs.FirstOrDefault() is { } first
                ? Path.GetDirectoryName(first.Path) ?? first.Path
                : "";

        var dialog = new OpenFolderDialog
        {
            Title = "Select the GF2 Exilium install folder (or the folder above it)",
            InitialDirectory = initial,
        };
        if (dialog.ShowDialog(this) == true) AdoptFolder(dialog.FolderName);
    }

    /// <summary>The build line, plus the table set the client holds and how it compares to the release.</summary>
    private string FolderDetail(GameInstall install)
    {
        string text = $"{install.Detail}\nBuild: {install.BuildId ?? "unknown"}";
        if (install.TableVersion is { Length: > 0 } held)
        {
            string? bundled = service.BundledTableVersion;
            text += $"\nTables: {held}";
            if (bundled is { Length: > 0 } && bundled != held)
                text += $"     this release ships {bundled} — update the game, or the server will download {held} at first start";
        }

        return text;
    }

    /// <summary>True when the client's table set differs from the one this release bundles.</summary>
    private bool TablesStale(GameInstall install) =>
        install.TableVersion is { Length: > 0 } held &&
        service.BundledTableVersion is { Length: > 0 } bundled &&
        bundled != held;

    /// <summary>
    /// Adopt a folder chosen by Browse or drag-and-drop. A copied install has no registry trace, and
    /// users naturally pick the install root (…\GF2Exilium) rather than …\GF2 Game — the resolver
    /// walks up to three levels and down to three to find the folder that holds GF2_Exilium.exe.
    /// </summary>
    private void AdoptFolder(string path)
    {
        (GameInstall? install, string message) = InstallerService.ResolvePicked(path);
        if (install is null)
        {
            MessageBox.Show(this, message, "ElmoSimulator setup", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        InstallerService.SaveLastFolder(install.Path);
        installs.RemoveAll(i => i.Path.Equals(install.Path, StringComparison.OrdinalIgnoreCase));
        installs.Insert(0, install);
        selected = install;
        ShowStep(1);
        status.Text = message;
    }

    private UIElement PrereqPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Prerequisites"));
        panel.Children.Add(Para(
            "The server needs PostgreSQL. This step looks for it and connects for you — you only type a " +
            "password if it is not one PostgreSQL commonly uses. Ports 443 and 7001 must be free."));

        var grid = new Grid { Margin = new Thickness(0, 6, 0, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        string[] labels = { "Host", "Port", "User", "Password" };
        UIElement[] fields = { hostBox, portBox, userBox, passwordBox };
        for (int i = 0; i < labels.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var label = new TextBlock { Text = labels[i], Foreground = Muted, Margin = new Thickness(0, 6, 0, 6) };
            Grid.SetRow(label, i);
            grid.Children.Add(label);
            Grid.SetRow(fields[i], i);
            Grid.SetColumn(fields[i], 1);
            grid.Children.Add(fields[i]);
        }
        panel.Children.Add(grid);

        var test = MakeButton("Test connection", TestPostgres);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        test.Margin = new Thickness(0, 4, 0, 10);
        panel.Children.Add(test);
        panel.Children.Add(probeResult);
        panel.Children.Add(portResult);

        pgInstallPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 14, 0, 0) };
        if (pgInstallButton.Content is null)
        {
            pgInstallButton.Content = PostgresPortable.BundledZip is not null
                ? "Install PostgreSQL for me"
                : "Install PostgreSQL for me (about 317 MB download)";
            pgInstallButton.Style = Theme.ButtonStyle;
            pgInstallButton.HorizontalAlignment = HorizontalAlignment.Left;
            pgInstallButton.Click += (_, _) => InstallPostgres();
        }

        pgInstallPanel.Children.Add(pgInstallButton);
        pgInstallPanel.Children.Add(pgProgress);
        pgInstallPanel.Children.Add(pgInstallStatus);
        panel.Children.Add(pgInstallPanel);

        // Only offer the manual download when this build really has no bundled archive.
        var download = new TextBlock
        {
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = PostgresPortable.BundledZip is null ? Visibility.Visible : Visibility.Collapsed,
        };
        var hyperlink = new Hyperlink(new Run("Download PostgreSQL 16 — postgresql.org/download")) { Foreground = Accent };
        hyperlink.RequestNavigate += (_, e) =>
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        };
        download.Inlines.Add(hyperlink);
        panel.Children.Add(download);

        TestPorts();
        if (!prereqScanned)
        {
            prereqScanned = true;
            ScanPostgres();
        }

        return panel;
    }

    /// <summary>
    /// Find PostgreSQL and configure it without asking. Detection is a registry lookup; connecting is
    /// psql with the handful of passwords a Windows install is usually given. Anything non-default falls
    /// back to the password field, with the host/port/user already filled in.
    /// </summary>
    private void ScanPostgres()
    {
        if (pgInstallPanel is not null) pgInstallPanel.Visibility = Visibility.Collapsed;

        IReadOnlyList<InstallerService.PostgresInstall> found = ForcePortable
            ? Array.Empty<InstallerService.PostgresInstall>()
            : InstallerService.DetectPostgresInstalls();

        if (found.Count == 0)
        {
            if (PostgresPortable.IsInstalled)
            {
                UsePortablePostgres();
                return;
            }

            detectedPostgres = null;
            postgresOk = false;
            probeResult.Foreground = Bad;
            probeResult.Text = PostgresPortable.BundledZip is not null
                ? "No PostgreSQL on this machine. The setup carries a private copy and installs it for you — no " +
                  "administrator password, no Windows service, and it is removed with this wizard's folder."
                : "No PostgreSQL on this machine. The setup can install a private copy for you — no administrator " +
                  "password, no Windows service, and it lives inside this wizard's folder so it is removed with it.";
            if (pgInstallPanel is not null) pgInstallPanel.Visibility = Visibility.Visible;
            nextButton.IsEnabled = CanAdvance();
            return;
        }

        detectedPostgres = found[0];
        hostBox.Text = "localhost";
        portBox.Text = detectedPostgres.Port.ToString();
        userBox.Text = detectedPostgres.SuperUser;

        string state = InstallerService.ServiceState(detectedPostgres.ServiceName);
        if (state != "running")
        {
            postgresOk = false;
            probeResult.Foreground = Bad;
            probeResult.Text =
                $"{detectedPostgres.Branding} is installed, but its service ({detectedPostgres.ServiceName}) is {state}. " +
                "Start it from services.msc, then press Test connection.";
            nextButton.IsEnabled = CanAdvance();
            return;
        }

        (InstallerService.PostgresProbe probe, string password) = InstallerService.AutoConnect(detectedPostgres);
        if (probe.Ok)
        {
            postgresOk = true;
            passwordBox.Password = password;
            probeResult.Foreground = Ok;
            probeResult.Text = $"{detectedPostgres.Branding} detected and connected — nothing to fill in here.";
        }
        else
        {
            postgresOk = false;
            probeResult.Foreground = Muted;
            probeResult.Text =
                $"{detectedPostgres.Branding} detected at {detectedPostgres.BaseDirectory}. Type the password you chose " +
                "when PostgreSQL was installed, then press Test connection.";
            passwordBox.Focus();
        }

        nextButton.IsEnabled = CanAdvance();
    }

    /// <summary>The private PostgreSQL the setup installed itself (no service, no registry entry).</summary>
    private void UsePortablePostgres()
    {
        int port = InstallerService.LoadPort() ?? PostgresPortable.PickPort();
        (bool running, string message) = PostgresPortable.EnsureRunning(port);

        hostBox.Text = "localhost";
        portBox.Text = port.ToString();
        userBox.Text = "postgres";
        passwordBox.Password = "";

        if (!running)
        {
            postgresOk = false;
            probeResult.Foreground = Bad;
            probeResult.Text = $"The private PostgreSQL is installed but did not start: {message}";
            nextButton.IsEnabled = CanAdvance();
            return;
        }

        InstallerService.PostgresProbe probe = InstallerService.ProbePostgres("localhost", port, "postgres", "");
        postgresOk = probe.Ok;
        probeResult.Foreground = probe.Ok ? Ok : Bad;
        probeResult.Text = probe.Ok
            ? $"Private PostgreSQL is running on port {port} — nothing to fill in here."
            : $"Private PostgreSQL started ({message}) but did not answer: {probe.Message}";
        nextButton.IsEnabled = CanAdvance();
    }

    /// <summary>Download, unpack, initdb — with the percentage the operator asked for.</summary>
    private async void InstallPostgres()
    {
        pgInstallButton.IsEnabled = false;
        pgProgress.Visibility = Visibility.Visible;
        pgProgress.Value = 0;
        pgInstallStatus.Foreground = Muted;

        var progress = new Progress<PostgresPortable.Progress>(p =>
        {
            pgProgress.Value = p.Fraction * 100;
            pgInstallStatus.Text = $"{p.Phase} — {p.Detail} ({p.Fraction * 100:0}%)";
        });

        try
        {
            await Task.Run(async () => await PostgresPortable.InstallAsync(progress, CancellationToken.None));

            int port = PostgresPortable.PickPort();
            InstallerService.SavePort(port);
            (bool running, string message) = PostgresPortable.EnsureRunning(port);
            pgProgress.Value = 100;
            pgInstallStatus.Foreground = running ? Ok : Bad;
            pgInstallStatus.Text = running ? $"PostgreSQL ready on port {port}." : message;

            prereqScanned = true;
            UsePortablePostgres();
        }
        catch (Exception ex)
        {
            pgProgress.Visibility = Visibility.Collapsed;
            pgInstallStatus.Foreground = Bad;
            pgInstallStatus.Text = $"Install failed: {ex.Message}";
            pgInstallButton.IsEnabled = true;
        }
    }

    private void TestPorts()
    {
        bool p7001 = InstallerService.PortIsFree(7001);
        bool p443 = InstallerService.PortIsFree(443);
        portResult.Text = $"Port 7001: {(p7001 ? "free" : "in use (a server may already be running)")}\n" +
                          $"Port 443:  {(p443 ? "free" : "in use (a server may already be running)")}";
        portResult.Foreground = p7001 && p443 ? Ok : Muted;

        // P537: no .NET check. Both the setup exe and the published server are **self-contained**
        // (`-r win-x64 --self-contained true`), so a machine with no .NET at all runs this fine — the
        // previous "dotnet not found — install the .NET 8 runtime" line made fresh-VM users think the
        // install was blocked by something they had to go and download. There is nothing to check.
    }

    private void TestPostgres()
    {
        var probe = InstallerService.ProbePostgres(hostBox.Text, int.Parse(portBox.Text), userBox.Text, passwordBox.Password);
        postgresOk = probe.Ok;
        probeResult.Text = probe.Ok ? $"OK — {probe.ServerVersion}" : $"Failed: {probe.Message}";
        probeResult.Foreground = probe.Ok ? Ok : Bad;
        nextButton.IsEnabled = CanAdvance();
        TestPorts();
    }

    private UIElement InstallPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading("Install"));
        panel.Children.Add(Para(
            "This creates the local certificate (trusted for your account), creates the database, " +
            "deploys goon.dll + launcher.exe next to the game, and writes the server configuration."));

        string? missingPayload = service.MissingPayloadFile();
        if (missingPayload is not null)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"This release is incomplete: {missingPayload} is missing. Windows Defender can quarantine "
                     + "launcher.exe out of an extracted folder before setup runs. Add the exclusion below, then "
                     + "extract the release again (or re-download it) and reopen this installer.",
                Foreground = Bad,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10),
            });
        }

        panel.Children.Add(defenderExclusion);
        panel.Children.Add(defenderNote);

        var run = MakeButton("Install now", RunInstall);
        run.HorizontalAlignment = HorizontalAlignment.Left;
        run.Margin = new Thickness(0, 0, 0, 12);
        panel.Children.Add(run);
        panel.Children.Add(installResult);
        panel.Children.Add(installLog);
        return panel;
    }

    private async void RunInstall()
    {
        if (selected is null) return;

        GameInstall target = selected;
        string host = hostBox.Text;
        string portText = portBox.Text;
        string user = userBox.Text;
        string password = passwordBox.Password;
        bool wantExclusion = defenderExclusion.IsChecked == true;

        installOk = false;
        installLog.Clear();
        installResult.Visibility = Visibility.Collapsed;
        installResult.Text = string.Empty;
        nextButton.IsEnabled = false;
        status.Text = "installing…";

        void Log(string message) => Dispatcher.BeginInvoke(() =>
        {
            installLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}\n");
            installLog.ScrollToEnd();
        });

        try
        {
            // Everything below is blocking (certificate store, psql processes, file copies, the
            // WScript.Shell shortcut). On the UI thread it froze the window for seconds; the log
            // lines are marshalled back instead.
            await Task.Run(() =>
            {
                Log($"target: {target.Path} ({target.Version}, {target.BuildId})");

                // P544: a repair must not run against a live server — `appsettings.json` and
                // `run-server.cmd` are rewritten below, and a running server holds both.
                InstallerService.StepResult stopped = service.StopServer(_ => { });
                Log($"server: {stopped.Message}");

                thumbprint = InstallerService.EnsureCertificate(out bool reused, out string trustMessage);
                if (!trustMessage.Contains("trusted", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(trustMessage);
                Log($"certificate {(reused ? "reused" : "created")} — SAN IP:127.0.0.1, {trustMessage}");
                Log($"thumbprint: {thumbprint}");

                var (dbOk, dbMessage) = InstallerService.CreateDatabase(
                    host, int.Parse(portText), user, password, "elmosimulator");
                Log($"database: {dbMessage}");
                if (!dbOk) throw new InvalidOperationException(dbMessage);

                if (wantExclusion)
                {
                    (bool needsExclusion, string defenderDetail) = InstallerService.DefenderExclusionState(target.Path);
                    Log($"Windows Defender: {defenderDetail}");
                    string exclusionMessage = "";
                    bool added = needsExclusion &&
                                 InstallerService.AddDefenderExclusion(
                                     new[] { target.Path, Path.Combine(service.PayloadRoot, "Patcher") }, out exclusionMessage);

                    if (added)
                        Log("Defender exclusion added for the game folder and the patcher payload (administrator)");
                    else if (needsExclusion)
                        Log($"Defender exclusion not added: {exclusionMessage} — the launcher may be quarantined");
                }

                InstallerService.StepResult deploy = service.DeployPatcher(target, Log);
                if (!deploy.Ok) throw new InvalidOperationException(deploy.Message);

                // P551: the banner rail obeys the client's own table windows, and a client update closes them all.
                // Extending them here is what keeps the back catalogue live without a manual script afterwards.
                InstallerService.StepResult banners = service.RefreshBanners(target.Path, Log);
                if (!banners.Ok) Log($"banners: {banners.Message} (the rail will show retail's live set only)");

                // Defender removes the pair the moment it sees it; say so instead of reporting success.
                foreach (string deployed in new[] { InstallerService.PatcherDll, InstallerService.LauncherExe })
                {
                    if (!File.Exists(Path.Combine(target.Path, deployed)))
                        throw new InvalidOperationException(
                            $"{deployed} is missing after deployment — Windows Defender quarantined it. " +
                            "Add the exclusion (it needs administrator) and press Install now again.");
                }

                string connection =
                    $"Host={host};Port={portText};Database=elmosimulator;Username={user};Password={password}";
                InstallerService.StepResult config = service.WriteConfiguration(connection, thumbprint, Log);
                if (!config.Ok) throw new InvalidOperationException(config.Message);

                InstallerService.StepResult script = service.WriteRunScript(target, 7001, Log);
                if (!script.Ok) throw new InvalidOperationException(script.Message);

                InstallerService.StepResult tables = service.EnsureTables(Log, target.Path);
                if (!tables.Ok) throw new InvalidOperationException(tables.Message);

                installOk = true;
                InstallerService.SaveLastFolder(target.Path);

                // The panel **is** this exe; the old `..\..\ElmoSimulator.exe` guess pointed at nothing and WScript
                // wrote a shortcut with an empty target (P538).
                string launcherPath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ElmoSimulator.exe");
                InstallerService.CreateDesktopShortcut(launcherPath, "ElmoSimulator", Log);
            service.RegisterUninstall(InstallerService.ReleaseVersion, Log);
                Log("install complete");
            });

            status.Text = "";
            installResult.Foreground = Ok;
            installResult.Text = "Installation complete. Press Next to finish.";
            installResult.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Log($"FAILED: {ex.Message}");
            status.Text = "Install failed — see the log.";
            status.Foreground = Bad;
            installResult.Foreground = Bad;
            installResult.Text = "Installation did not complete — fix the cause above and press Install now again.";
            installResult.Visibility = Visibility.Visible;
        }

        nextButton.IsEnabled = CanAdvance();
    }

    private UIElement FinishPage()
    {
        var panel = new StackPanel();
        panel.Children.Add(Heading(service.IsInstalled ? "Installed" : "Finish"));
        panel.Children.Add(Para(service.IsInstalled
            ? "Setup is done. From now on you use this same ElmoSimulator.exe — the panel starts the server, launches "
              + "the game and resets the starter account. Keep this installer for repairs: running it again rewrites "
              + "the certificate, database connection and patched files."
            : "Setup is not complete yet — go back to the Install step."));

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 6) };
        var launch = MakeButton("Open ElmoSimulator", LaunchClient, primary: true);
        launch.Margin = new Thickness(0);
        var folder = MakeButton("Open folder", () =>
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppContext.BaseDirectory}\"") { UseShellExecute = true }));
        var shortcut = MakeButton("Create desktop shortcut", CreateShortcut);
        row.Children.Add(launch);
        row.Children.Add(folder);
        row.Children.Add(shortcut);
        panel.Children.Add(row);
        panel.Children.Add(finishStatus);
        return panel;
    }

    private void LaunchClient()
    {
        var panel = new PanelWindow();
        Application.Current.MainWindow = panel;
        panel.Show();
        Close();
    }

    private void CreateShortcut()
    {
        string launcher = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "ElmoSimulator.exe");

        bool ok = InstallerService.CreateDesktopShortcut(launcher, "ElmoSimulator", line =>
        {
            finishStatus.Foreground = Ok;
            finishStatus.Text = line;
        });
        if (!ok) finishStatus.Foreground = Bad;
    }

}
