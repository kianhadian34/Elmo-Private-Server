using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ElmoSimulator.Setup;

/// <summary>
/// The control panel — what a player opens after the installer has run once. It never installs:
/// it starts/stops the server, launches the patched client, resets the starter account and opens
/// the folder or log. A machine without an installation gets an invitation to run the installer.
/// </summary>
public sealed class PanelWindow : Window
{
    private readonly InstallerService service = new();
    private readonly TextBlock headline = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme.Fg, Margin = new Thickness(0, 0, 0, 10) };
    private readonly TextBlock message = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0), MinHeight = 18 };
    private readonly TextBlock gameLine = new() { Foreground = Theme.Fg, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock tablesLine = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock dbLine = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock clockLine = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap };
    private Button startButton = null!, stopButton = null!, launchButton = null!;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string lastState = "";

    /// <summary>Last write time of setup-state.json we rendered — the panel refreshes when it changes (P560).</summary>
    private DateTime stateStamp;

    /// <summary>True between the Start server click and the StartServer call returning (P560).</summary>
    private bool starting;

    /// <summary>When the current message line should clear itself — a stale error under a green headline lies.</summary>
    private DateTime messageExpires;

    /// <summary>When the last "Start server" was pressed — the panel reports how long the server took to listen.</summary>
    private DateTime? started;

    public PanelWindow()
    {
        Title = "ElmoSimulator";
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
        Width = 700;
        Height = 500;
        MinWidth = 640;
        MinHeight = 460;
        Background = Theme.Bg;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var root = new StackPanel { Margin = new Thickness(26, 22, 26, 18) };
        root.Children.Add(new TextBlock
        {
            Text = "ELMOSIMULATOR",
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Accent,
        });
        root.Children.Add(new TextBlock
        {
            Text = "Girls' Frontline 2: Exileum — private server",
            Foreground = Theme.Muted,
            Margin = new Thickness(0, 2, 0, 16),
        });

        if (service.IsInstalled)
        {
            root.Children.Add(headline);
            root.Children.Add(BuildFactsCard());
            root.Children.Add(RunRow());
            root.Children.Add(ToolsRow());
            root.Children.Add(message);

            timer.Tick += (_, _) => Poll();
            Loaded += (_, _) => Poll();
        }
        else
        {
            root.Children.Add(new TextBlock
            {
                Text = "Not installed yet",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Bad,
                Margin = new Thickness(0, 0, 0, 8),
            });
            root.Children.Add(new TextBlock
            {
                Text = "Run ElmoSimulator.Setup.exe first — it finds the game, prepares PostgreSQL and the certificate, " +
                       "and deploys the patcher. Afterwards this window is all you need.",
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14),
            });

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var install = MakeButton("Run the installer", LaunchInstaller, primary: true);
            install.Margin = new Thickness(0);
            row.Children.Add(install);
            row.Children.Add(MakeButton("Open folder", () =>
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppContext.BaseDirectory}\"") { UseShellExecute = true })));
            root.Children.Add(row);
            root.Children.Add(message);
        }

        Content = root;

        SourceInitialized += (_, _) =>
        {
            IntPtr handle = new WindowInteropHelper(this).Handle;
            int enabled = 1;
            _ = DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
        };

        if (service.IsInstalled)
        {
            RefreshFacts();
            timer.Start();
        }

        // P544: closing the panel used to leave the server (and the private PostgreSQL) running — the server
        // kept :7001 and its folder, and the database kept the extracted folder as its working directory, so
        // neither could be deleted. Stop both on the way out; refuse while the game is up, because the game
        // needs the server it is talking to.
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (InstallerService.GameRunning())
        {
            e.Cancel = true;
            message.Foreground = Theme.Bad;
            Say("the game is still running — close it first, the server has to stay up while it does", Theme.Bad);
            return;
        }

        service.StopServer(_ => { });
        if (PostgresPortable.IsInstalled) PostgresPortable.Stop();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>P551: reopen every banner window in the client's own gacha table, at the clock the server serves.</summary>
    private void ExtendBannerWindows()
    {
        string? folder = InstallerService.LoadLastFolder();
        if (folder is null)
        {
            Say("no game folder — run Setup / repair and pick the game folder", Theme.Bad);
            return;
        }

        InstallerService.StepResult result = service.RefreshBanners(folder, line => Say(line, Theme.Muted, 120));
        Say(result.Message, result.Ok ? Theme.Muted : Theme.Bad, 20);
        RefreshFacts();
    }

    /// <summary>Show a message with a lifetime, so the next state change cannot inherit it.</summary>
    private void Say(string text, Brush colour, double seconds = 12)
    {
        message.Text = text;
        message.Foreground = colour;
        messageExpires = DateTime.Now.AddSeconds(seconds);
    }

    /// <summary>
    /// The state block: a two-column grid (label | value) inside a subtle card, so every value starts at the
    /// same x and a long path wraps inside its own column instead of running past the label of the next row.
    /// </summary>
    private UIElement BuildFactsCard()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // The tables row carries its own action: "Extend banners" sits at the right edge of the value it
        // changes, instead of a floating button between two fact rows (P559).
        var tablesPanel = new DockPanel { LastChildFill = true };
        Button extend = MakeSmallButton("Extend banners", ExtendBannerWindows);
        DockPanel.SetDock(extend, Dock.Right);
        tablesPanel.Children.Add(extend);
        tablesPanel.Children.Add(tablesLine);

        AddFactRow(grid, 0, "game", gameLine);
        AddFactRow(grid, 1, "tables", tablesPanel);
        AddFactRow(grid, 2, "database", dbLine);
        AddFactRow(grid, 3, "clock", clockLine);

        return new Border
        {
            Background = Theme.Panel,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 14),
            Child = grid,
        };
    }

    private static void AddFactRow(Grid grid, int row, string label, FrameworkElement value)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var caption = new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = Theme.Muted,
            Margin = new Thickness(0, 2, 0, 0),
        };
        Grid.SetRow(caption, row);
        Grid.SetColumn(caption, 0);
        grid.Children.Add(caption);

        value.Margin = new Thickness(0, 0, 0, row == 3 ? 0 : 6);
        Grid.SetRow(value, row);
        Grid.SetColumn(value, 1);
        grid.Children.Add(value);
    }

    private static Button MakeSmallButton(string text, Action action)
    {
        var button = new Button
        {
            Content = text,
            MinHeight = 24,
            Padding = new Thickness(9, 2, 9, 2),
            FontSize = 11.5,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Style = Theme.ButtonStyle,
        };
        button.Click += (_, _) => action();
        return button;
    }

    private UIElement RunRow()
    {
        // Three equal columns — the primary action no longer carries a different width, so the row reads as one
        // set of three choices and only the highlight moves between them.
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 4) };
        startButton = MakeButton("Start server", StartServer, primary: true);
        stopButton = MakeButton("Stop server", StopServer);
        launchButton = MakeButton("Launch game", LaunchGame);
        grid.Children.Add(startButton);
        grid.Children.Add(stopButton);
        grid.Children.Add(launchButton);
        return grid;
    }

    /// <summary>
    /// The highlighted button is always the action that makes sense now: Start while the server is down, Launch
    /// game while it is up, and the one that does not apply is disabled rather than inviting a no-op.
    /// </summary>
    private void ApplyButtonState(bool up, bool starting)
    {
        startButton.IsEnabled = !up && !starting;
        stopButton.IsEnabled = up || starting;
        startButton.Style = up || starting ? Theme.ButtonStyle : Theme.PrimaryButtonStyle;
        launchButton.Style = up ? Theme.PrimaryButtonStyle : Theme.ButtonStyle;
    }

    private UIElement ToolsRow()
    {
        var section = new StackPanel();

        section.Children.Add(new Border
        {
            Height = 1,
            Background = Theme.BorderColor,
            Margin = new Thickness(0, 10, 0, 14),
        });

        section.Children.Add(new TextBlock
        {
            Text = "MAINTENANCE",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Muted,
            Margin = new Thickness(0, 0, 0, 10),
        });

        // A grid, not a wrap panel: six buttons in three aligned columns look deliberate at any window width,
        // where wrapping produced ragged rows with an orphan on the second line.
        var grid = new UniformGrid { Columns = 3 };

        grid.Children.Add(MakeButton("Reset starter account", ResetStarter));
        grid.Children.Add(MakeButton("Open server folder", () =>
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{service.InstallRoot}\"") { UseShellExecute = true })));
        grid.Children.Add(MakeButton("Open log", OpenLog));
        if (PostgresPortable.IsInstalled) grid.Children.Add(MakeButton("Stop database", StopDatabase));
        if (PostgresPortable.IsInstalled) grid.Children.Add(MakeButton("Remove PostgreSQL", RemovePostgres));
        grid.Children.Add(MakeButton("Setup / repair", LaunchInstaller));

        section.Children.Add(grid);
        return section;
    }

    private static Button MakeButton(string text, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = text,
            Margin = new Thickness(0, 0, 8, 8),
            MinHeight = 34,
            Padding = new Thickness(14, 6, 14, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Style = primary ? Theme.PrimaryButtonStyle : Theme.ButtonStyle,
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void RefreshFacts()
    {
        // The client's clock is the server's (SC_Sync.timestamp), and every date gate — doll visibility, banner
        // windows — is judged against it. P553: 2027-02-01 12:00 UTC, four days past Cecilia's gate.
        DateTime pin = DateTimeOffset.FromUnixTimeSeconds(InstallerService.ServerClockPin).UtcDateTime;
        clockLine.Text = $"{pin:yyyy-MM-dd HH:mm} UTC (pinned — doll release gates and banner windows use this)";
        RefreshFactsCore();
    }

    private void RefreshFactsCore()
    {
        string? folder = InstallerService.LoadLastFolder();
        GameInstall? game = folder is null ? null : InstallerService.Inspect(folder);
        gameLine.Text = folder is null
            ? "no folder remembered — run Setup / repair"
            : game is null
                ? $"{folder} — GF2_Exilium.exe not found there (moved or deleted?) — run Setup / repair"
                : $"{game.Path}   ({game.Version}{(game.Supported ? "" : " — unsupported")})";
        gameLine.Foreground = game is { Supported: true } ? Theme.Fg : Theme.Bad;

        // The build is not the content: say which table set the client holds, and when it is older than the one
        // this release ships — that is what decides the banners and whether 705 MB download on the first start.
        string? held = game?.TableVersion;
        string? bundled = service.BundledTableVersion;
        if (held is { Length: > 0 })
        {
            if (bundled is { Length: > 0 } && bundled != held)
            {
                tablesLine.Text = $"{held} — this release ships {bundled}; the server will download {held} at first start";
                tablesLine.Foreground = Theme.Accent;
            }
            else
            {
                tablesLine.Text = bundled is null ? held : $"{held} — matches this release";
                tablesLine.Foreground = Theme.Muted;
            }
        }
        else
        {
            tablesLine.Text = bundled is null ? "unknown" : $"not readable — this release ships {bundled}";
            tablesLine.Foreground = Theme.Muted;
        }

        Dictionary<string, string>? parts = ParseConnection(service.ConnectionString);
        if (parts is null)
        {
            dbLine.Text = "not configured";
            dbLine.Foreground = Theme.Bad;
        }
        else
        {
            string host = parts.GetValueOrDefault("host", "localhost");
            string port = parts.GetValueOrDefault("port", "5432");
            string name = parts.GetValueOrDefault("database", "elmosimulator");
            string flavour = PostgresPortable.IsInstalled ? "private" : "installed";
            dbLine.Text = $"{flavour} PostgreSQL {host}:{port} / {name}";
        }
    }

    private static Dictionary<string, string>? ParseConnection(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection)) return null;
        try
        {
            return connection.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .Where(pair => pair.Length == 2)
                .ToDictionary(pair => pair[0].Trim().ToLowerInvariant(), pair => pair[1].Trim());
        }
        catch
        {
            return null;
        }
    }

    private async void StartServer()
    {
        started = DateTime.Now;

        // P560: the click must answer immediately. StartServer can sit for seconds in PostgreSQL's
        // EnsureRunning before the process is spawned; doing that on the UI thread froze the window with no
        // visible change. Say what is happening, disable Start, and do the work off the UI thread.
        starting = true;
        headline.Text = "Server starting…";
        headline.Foreground = Theme.Accent;
        Say("server is starting — the first start also migrates the database", Theme.Muted, 300);
        ApplyButtonState(false, starting: true);
        timer.Start();

        InstallerService.StepResult result;
        try
        {
            result = await Task.Run(() =>
                service.StartServer(line => Dispatcher.Invoke(() => Say(line, Theme.Muted, 120))));
        }
        catch (Exception ex)
        {
            starting = false;
            Say($"could not start the server: {ex.Message}", Theme.Bad, 30);
            return;
        }

        starting = false;
        Say(result.Message, result.Ok ? Theme.Muted : Theme.Bad);
        Poll();
    }

    private void StopServer()
    {
        starting = false;
        started = null;
        InstallerService.StepResult result = service.StopServer(line => Say(line, Theme.Muted, 120));
        message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
        Say(result.Message, result.Ok ? Theme.Muted : Theme.Bad);
    }

    private async void LaunchGame()
    {
        string? folder = InstallerService.LoadLastFolder();
        GameInstall? game = folder is null ? null : InstallerService.Inspect(folder);
        if (game is null)
        {
            message.Foreground = Theme.Bad;
            Say("no game folder — run Setup / repair and pick the game folder", Theme.Bad);
            return;
        }

        // P547: never launch the client into a server that is not listening. On a first start (migrations) the
        // client came up with nothing to talk to and closed itself — which reads as "the client disappeared".
        if (!InstallerService.IsServerUp(InstallerService.GamePort))
        {
            message.Foreground = Theme.Muted;
            Say($"waiting for the server to listen on {InstallerService.GamePort} before launching the game…", Theme.Muted, 300);
            started ??= DateTime.Now;

            InstallerService.StepResult start = service.StartServer(line => Say(line, Theme.Muted, 300));
            if (!start.Ok)
            {
                Say(start.Message, Theme.Bad);
                return;
            }

            timer.Start();

            bool up = await Task.Run(() => InstallerService.WaitForServer(InstallerService.GamePort, TimeSpan.FromSeconds(150)));
            if (!up)
            {
                message.Foreground = Theme.Bad;
                Say("the server did not come up — Open log shows why", Theme.Bad, 30);
                return;
            }
        }

        InstallerService.StepResult result = service.LaunchGame(game, line => Say(line, Theme.Muted, 120));
        message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
        Say(result.Message, result.Ok ? Theme.Muted : Theme.Bad);
    }

    private void OpenLog()
    {
        string log = Path.Combine(service.InstallRoot, "logs", "server.log");
        if (!File.Exists(log))
        {
            message.Foreground = Theme.Muted;
            Say("no log yet — start the server first", Theme.Bad);
            return;
        }

        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{log}\"") { UseShellExecute = true });
    }

    private void ResetStarter()
    {
        MessageBoxResult answer = MessageBox.Show(this,
            "Restore the starter account?\n\nThis deletes the current account data — guns, items, costumes, stage " +
            "records, weapon mods — and re-applies the starter snapshot. A full database dump is written to " +
            "Server\\backups first.",
            "Reset starter account", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        message.Foreground = Theme.Muted;
        Say("resetting the starter account…", Theme.Muted, 300);
        var lines = new List<string>();

        Task.Run(() => service.ResetStarter(line => { lock (lines) lines.Add(line); }))
            .ContinueWith(task =>
            {
                InstallerService.StepResult result = task.IsFaulted
                    ? new InstallerService.StepResult(false, task.Exception?.GetBaseException().Message ?? "failed")
                    : task.Result;

                string detail;
                lock (lines) detail = string.Join(" · ", lines);
                message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
                Say(result.Ok
                        ? $"starter account restored{(detail.Length > 0 ? $" — {detail}" : "")}"
                        : $"reset failed: {result.Message}",
                    result.Ok ? Theme.Muted : Theme.Bad);
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Stop the private database without deleting it — frees the data folder, keeps the account.</summary>
    private void StopDatabase()
    {
        InstallerService.StepResult stopped = service.StopServer(line => Say(line, Theme.Muted, 120));
        (bool ok, string detail) = PostgresPortable.Stop();
        Say(ok
                ? $"database stopped — {detail}{(stopped.Ok ? " (server stopped first)" : "")}"
                : $"could not stop the database: {detail}",
            ok ? Theme.Ok : Theme.Bad, 20);
        RefreshFacts();
    }

    /// <summary>Remove the private cluster the installer unpacked, so the user is not stuck with it.</summary>
    private void RemovePostgres()
    {
        MessageBoxResult answer = MessageBox.Show(this,
            "Remove the private PostgreSQL?\n\nThis stops the database, deletes its folder and clears the connection "
            + "string, so the app counts as not installed until you run setup again. Your account data in that "
            + "database is lost.",
            "Remove PostgreSQL", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        message.Foreground = Theme.Muted;
        Say("removing the private PostgreSQL…", Theme.Muted, 300);
        var lines = new List<string>();

        Task.Run(() => service.RemovePortablePostgres(line => { lock (lines) lines.Add(line); }))
            .ContinueWith(task =>
            {
                InstallerService.StepResult result = task.IsFaulted
                    ? new InstallerService.StepResult(false, task.Exception?.GetBaseException().Message ?? "failed")
                    : task.Result;

                string detail;
                lock (lines) detail = string.Join(" · ", lines);
                message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
                Say(result.Ok
                        ? $"private PostgreSQL removed{(detail.Length > 0 ? $" — {detail}" : "")} — run Setup / repair to reinstall"
                        : $"removal failed: {result.Message}",
                    result.Ok ? Theme.Muted : Theme.Bad);
                RefreshFacts();
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void LaunchInstaller()
    {
        var wizard = new MainWindow();
        Application.Current.MainWindow = wizard;
        wizard.Show();
        Close();
    }

    private void Poll()
    {
        if (!service.IsInstalled) return;

        // P560: the facts were read once at construction. The panel outlives an install/repair — the installer
        // writes setup-state.json while this window is open — so a stale snapshot kept saying "no folder
        // remembered" after the folder had been saved. Refresh whenever the file changes.
        DateTime stamp = File.Exists(InstallerService.StatePath)
            ? File.GetLastWriteTimeUtc(InstallerService.StatePath)
            : DateTime.MinValue;
        if (stamp != stateStamp)
        {
            stateStamp = stamp;
            RefreshFacts();
        }

        bool up = InstallerService.IsServerUp(InstallerService.GamePort);
        string state;

        if (service.Server is { HasExited: true } dead)
        {
            state = $"exited:{dead.ExitCode}";
            if (state != lastState)
            {
                headline.Foreground = Theme.Bad;
                headline.Text = $"Server exited (code {dead.ExitCode}) — Open log";
                ApplyButtonState(false, false);
            }
        }
        else if (up)
        {
            state = "up";
            if (state != lastState)
            {
                headline.Foreground = Theme.Ok;
                headline.Text = service.Server is null
                    ? $"Server running — port {InstallerService.GamePort} (started outside this panel)"
                    : $"Server running — port {InstallerService.GamePort}";
                headline.Foreground = Theme.Ok;
                ApplyButtonState(true, false);
                if (started is not null)
                {
                    Say($"server took {(DateTime.Now - started.Value).TotalSeconds:0.0}s from Start server to listening",
                        Theme.Muted, 20);
                }

                // The headline and the status line say "listening"; the small line below still showed the
                // last action's message ("server starting") forever because nothing replaced it.
                if (message.Text.Contains("starting", StringComparison.OrdinalIgnoreCase))
                    Say("server ready — press Launch game", Theme.Muted, 8);
            }
        }
        else if (service.Server is { HasExited: false } || starting)
        {
            // `starting` covers the window between the click and the process being spawned (PostgreSQL
            // EnsureRunning can take seconds); without it the poll would flash "Server stopped" mid-start.
            state = "starting";
            if (state != lastState)
            {
                headline.Foreground = Theme.Accent;
                headline.Text = "Server starting — the first start also migrates the database";
                ApplyButtonState(false, true);
            }
        }
        else
        {
            state = "down";
            if (state != lastState)
            {
                headline.Foreground = Theme.Fg;
                headline.Text = "Server stopped";
                ApplyButtonState(false, false);
            }
        }

        if (message.Text.Length > 0 && DateTime.Now > messageExpires) message.Text = "";
        lastState = state;
    }
}
