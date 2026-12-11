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
    private readonly TextBlock message = new() { Foreground = Theme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock serverLine = new() { Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock gameLine = new() { Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 2) };
    private readonly TextBlock dbLine = new() { Foreground = Theme.Muted, Margin = new Thickness(0, 0, 0, 12) };
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private string lastState = "";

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
        Height = 470;
        MinWidth = 640;
        MinHeight = 440;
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
            root.Children.Add(serverLine);
            root.Children.Add(gameLine);
            root.Children.Add(dbLine);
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
            message.Text = "the game is still running — close it first, the server has to stay up while it does";
            return;
        }

        service.StopServer(_ => { });
        if (PostgresPortable.IsInstalled) PostgresPortable.Stop();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private UIElement RunRow()
    {
        // Equal-height buttons on one line: the primary action wider than the rest, a fixed gutter between, and no
        // wrapping — three buttons fit the 640 px minimum by design, not by accident.
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        var start = MakeButton("Start server", StartServer, primary: true);
        start.MinWidth = 176;
        row.Children.Add(start);
        row.Children.Add(MakeButton("Stop server", StopServer));
        row.Children.Add(MakeButton("Launch game", LaunchGame));
        return row;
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
            MinWidth = 150,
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
        string? folder = InstallerService.LoadLastFolder();
        GameInstall? game = folder is null ? null : InstallerService.Inspect(folder);
        gameLine.Text = game is null
            ? "game: no folder remembered — run Setup / repair"
            : $"game: {game.Path}  ({game.Version}{(game.Supported ? "" : ", unsupported")})";
        gameLine.Foreground = game is { Supported: true } ? Theme.Muted : Theme.Bad;

        Dictionary<string, string>? parts = ParseConnection(service.ConnectionString);
        if (parts is null)
        {
            dbLine.Text = "database: not configured";
            dbLine.Foreground = Theme.Bad;
        }
        else
        {
            string host = parts.GetValueOrDefault("host", "localhost");
            string port = parts.GetValueOrDefault("port", "5432");
            string name = parts.GetValueOrDefault("database", "elmosimulator");
            string flavour = PostgresPortable.IsInstalled ? "private" : "installed";
            dbLine.Text = $"database: {flavour} PostgreSQL {host}:{port} / {name}";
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

    private void StartServer()
    {
        started = DateTime.Now;
        InstallerService.StepResult result = service.StartServer(line => message.Text = line);
        message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
        message.Text = result.Message;
        timer.Start();
        Poll();
    }

    private void StopServer()
    {
        started = null;
        InstallerService.StepResult result = service.StopServer(line => message.Text = line);
        message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
        message.Text = result.Message;
    }

    private async void LaunchGame()
    {
        string? folder = InstallerService.LoadLastFolder();
        GameInstall? game = folder is null ? null : InstallerService.Inspect(folder);
        if (game is null)
        {
            message.Foreground = Theme.Bad;
            message.Text = "no game folder — run Setup / repair and pick the game folder";
            return;
        }

        // P547: never launch the client into a server that is not listening. On a first start (migrations) the
        // client came up with nothing to talk to and closed itself — which reads as "the client disappeared".
        if (!InstallerService.IsServerUp(7001))
        {
            message.Foreground = Theme.Muted;
            message.Text = "waiting for the server to listen on 7001 before launching the game…";
            started ??= DateTime.Now;

            InstallerService.StepResult start = service.StartServer(line => message.Text = line);
            if (!start.Ok)
            {
                message.Foreground = Theme.Bad;
                message.Text = start.Message;
                return;
            }

            timer.Start();

            bool up = await Task.Run(() => InstallerService.WaitForServer(7001, TimeSpan.FromSeconds(150)));
            if (!up)
            {
                message.Foreground = Theme.Bad;
                message.Text = "the server did not come up — Open log shows why";
                return;
            }
        }

        InstallerService.StepResult result = service.LaunchGame(game, line => message.Text = line);
        message.Foreground = result.Ok ? Theme.Ok : Theme.Bad;
        message.Text = result.Message;
    }

    private void OpenLog()
    {
        string log = Path.Combine(service.InstallRoot, "logs", "server.log");
        if (!File.Exists(log))
        {
            message.Foreground = Theme.Muted;
            message.Text = "no log yet — start the server first";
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
        message.Text = "resetting the starter account…";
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
                message.Text = result.Ok
                    ? $"starter account restored{(detail.Length > 0 ? $" — {detail}" : "")}"
                    : $"reset failed: {result.Message}";
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Stop the private database without deleting it — frees the data folder, keeps the account.</summary>
    private void StopDatabase()
    {
        InstallerService.StepResult stopped = service.StopServer(line => message.Text = line);
        (bool ok, string detail) = PostgresPortable.Stop();
        message.Foreground = ok ? Theme.Ok : Theme.Bad;
        message.Text = ok
            ? $"database stopped — {detail}{(stopped.Ok ? " (server stopped first)" : "")}"
            : $"could not stop the database: {detail}";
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
        message.Text = "removing the private PostgreSQL…";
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
                message.Text = result.Ok
                    ? $"private PostgreSQL removed{(detail.Length > 0 ? $" — {detail}" : "")} — run Setup / repair to reinstall"
                    : $"removal failed: {result.Message}";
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

        bool up = InstallerService.IsServerUp(7001);
        string state;

        if (service.Server is { HasExited: true } dead)
        {
            state = $"exited:{dead.ExitCode}";
            if (state != lastState)
            {
                headline.Foreground = Theme.Bad;
                headline.Text = $"Server exited (code {dead.ExitCode}) — Open log";
                serverLine.Text = "server: stopped";
                serverLine.Foreground = Theme.Bad;
            }
        }
        else if (up)
        {
            state = "up";
            if (state != lastState)
            {
                headline.Foreground = Theme.Ok;
                headline.Text = "Server is listening on 7001";
                serverLine.Text = started is null
                    ? "server: running"
                    : $"server: running — up {DateTime.Now - started.Value:0.0}s after Start server";
                serverLine.Foreground = Theme.Ok;

                // The headline and the status line say "listening"; the small line below still showed the
                // last action's message ("server starting") forever because nothing replaced it.
                if (message.Text.Contains("starting", StringComparison.OrdinalIgnoreCase))
                {
                    message.Foreground = Theme.Muted;
                    message.Text = "server ready — press Launch game";
                }
            }
        }
        else if (service.Server is { HasExited: false })
        {
            state = "starting";
            if (state != lastState)
            {
                headline.Foreground = Theme.Muted;
                headline.Text = "Server starting…";
                serverLine.Text = "server: starting (the first start also migrates the database)";
                serverLine.Foreground = Theme.Muted;
            }
        }
        else
        {
            state = "down";
            if (state != lastState)
            {
                headline.Foreground = Theme.Fg;
                headline.Text = "Server stopped";
                serverLine.Text = "server: not running";
                serverLine.Foreground = Theme.Muted;
            }
        }

        lastState = state;
    }
}
