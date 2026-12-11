using System.IO;
using System.Text.Json;
using System.Windows;

namespace ElmoSimulator.Setup;

/// <summary>
/// Shell entry points. A GUI app whose windows cannot be clicked from a shell is untestable, so every
/// behaviour the release depends on has a headless switch that writes JSON:
///   --check &lt;folder|all&gt; [out.json]      discover / inspect installs + payload + ports
///   --resolve &lt;picked&gt; [out.json]         what the folder picker would resolve to
///   --prereq [out.json]                     PostgreSQL detection, service state, auto-connect, bundled zip
///   --install-postgres [out.json]           unpack the bundled PostgreSQL, initdb, start it
///   --reset-starter &lt;out.json&gt; [--database x]  starter snapshot against a database
/// </summary>
internal static class Headless
{
    public static bool Run(string[] args)
    {
        if (args.Length == 0) return false;

        switch (args[0])
        {
            case "--check":
                Check(args);
                return true;
            case "--resolve":
                Resolve(args);
                return true;
            case "--prereq":
                Prereq(args);
                return true;
            case "--install-postgres":
                InstallPostgres(args);
                return true;
            case "--register-uninstall":
                RegisterUninstall(args);
                return true;
            case "--uninstall":
                Uninstall(args);
                return true;
            case "--uninstall-postgres":
                UninstallPostgres(args);
                return true;
            case "--prune-postgres":
                PrunePostgres(args);
                return true;
            case "--reset-starter":
                ResetStarter(args);
                return true;
            case "--patch-gacha":
                PatchGacha(args);
                return true;
            case "--banners":
                Banners(args);
                return true;
            case "--write-script":
                WriteScript(args);
                return true;
        }

        // QA: pretend the machine has no PostgreSQL, then continue into the window.
        if (args.Contains("--portable", StringComparer.OrdinalIgnoreCase)) MainWindow.ForcePortable = true;
        return false;
    }

    private static string OutPath(string[] args, int index, string fallback) =>
        args.Length > index ? args[index] : fallback;

    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    private static void Check(string[] args)
    {
        if (args.Length < 2) return;

        var service = new InstallerService();
        IReadOnlyList<GameInstall> installs = args[1].Equals("all", StringComparison.OrdinalIgnoreCase)
            ? service.Discover()
            : InstallerService.Inspect(args[1]) is { } one ? new[] { one } : Array.Empty<GameInstall>();

        File.WriteAllText(OutPath(args, 2, "setup-check.json"), JsonSerializer.Serialize(new
        {
            installs = installs.Select(i => new
            {
                path = i.Path, source = i.Source, buildId = i.BuildId,
                version = i.Version, supported = i.Supported, detail = i.Detail,
            }),
            payloadRoot = service.PayloadRoot,
            payloadPresent = Directory.Exists(service.PayloadRoot),
            payloadMissing = service.MissingPayloadFile(),
            port7001Free = InstallerService.PortIsFree(7001),
            port443Free = InstallerService.PortIsFree(443),
        }, Pretty));
    }

    private static void Resolve(string[] args)
    {
        if (args.Length < 2) return;

        (GameInstall? install, string message) = InstallerService.ResolvePicked(args[1]);
        File.WriteAllText(OutPath(args, 2, "setup-resolve.json"), JsonSerializer.Serialize(new
        {
            picked = args[1],
            message,
            install = install is null ? null : (object)new
            {
                path = install.Path, source = install.Source, buildId = install.BuildId,
                version = install.Version, supported = install.Supported, detail = install.Detail,
            },
        }, Pretty));
    }

    private static void Prereq(string[] args)
    {
        var rows = new List<object>();
        foreach (InstallerService.PostgresInstall install in InstallerService.DetectPostgresInstalls())
        {
            string state = InstallerService.ServiceState(install.ServiceName);
            bool autoOk = false;
            string message = "";
            if (state == "running")
            {
                (InstallerService.PostgresProbe probe, _) = InstallerService.AutoConnect(install);
                autoOk = probe.Ok;
                message = probe.Ok ? probe.ServerVersion : probe.Message;
            }

            rows.Add(new
            {
                branding = install.Branding, version = install.Version, baseDir = install.BaseDirectory,
                service = install.ServiceName, state, superUser = install.SuperUser, port = install.Port,
                autoConnectOk = autoOk, message,
            });
        }

        File.WriteAllText(OutPath(args, 1, "setup-prereq.json"), JsonSerializer.Serialize(new
        {
            found = rows.Count,
            bundledZip = PostgresPortable.BundledZip,
            rows,
        }, Pretty));
    }

    private static void InstallPostgres(string[] args)
    {
        var stages = new List<object>();
        var progress = new Progress<PostgresPortable.Progress>(p =>
            stages.Add(new { phase = p.Phase, percent = Math.Round(p.Fraction * 100), detail = p.Detail }));

        PostgresPortable.InstallAsync(progress, CancellationToken.None).GetAwaiter().GetResult();
        int port = PostgresPortable.PickPort();
        InstallerService.SavePort(port);
        (bool running, string message) = PostgresPortable.EnsureRunning(port);

        File.WriteAllText(OutPath(args, 1, "setup-postgres.json"), JsonSerializer.Serialize(new
        {
            installed = PostgresPortable.IsInstalled,
            root = PostgresPortable.Root,
            port,
            running,
            message,
            stages,
        }, Pretty));
    }

    private static void RegisterUninstall(string[] args)
    {
        var service = new InstallerService();
        var log = new List<string>();
        InstallerService.StepResult result = service.RegisterUninstall(InstallerService.ReleaseVersion, log.Add);
        File.WriteAllText(OutPath(args, 1, "setup-register.json"),
            JsonSerializer.Serialize(new { ok = result.Ok, message = result.Message, log }, Pretty));
    }

    private static void Uninstall(string[] args)
    {
        if (!args.Contains("--yes", StringComparer.OrdinalIgnoreCase))
        {
            MessageBoxResult answer = System.Windows.MessageBox.Show(
                "Uninstall ElmoSimulator?\n\nThis stops the server, removes the private PostgreSQL, the per-user "
                + "certificate, the desktop shortcut and this folder.",
                "Uninstall ElmoSimulator", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes) return;
        }

        var service = new InstallerService();
        var log = new List<string>();
        InstallerService.StepResult result = service.Uninstall(log.Add);
        File.WriteAllText("setup-uninstall.json",
            JsonSerializer.Serialize(new { ok = result.Ok, message = result.Message, log }, Pretty));
    }

    private static void UninstallPostgres(string[] args)
    {
        var service = new InstallerService();
        var log = new List<string>();
        InstallerService.StepResult result = service.RemovePortablePostgres(log.Add);
        File.WriteAllText("setup-uninstall-postgres.json",
            JsonSerializer.Serialize(new { ok = result.Ok, message = result.Message, log }, Pretty));
    }

    private static void PrunePostgres(string[] args)
    {
        if (args.Length < 3) return;

        var log = new List<string>();
        (int entries, long bytes) = PostgresPortable.PruneArchive(args[1], args[2], log.Add);
        File.WriteAllText(OutPath(args, 3, "setup-prune.json"), JsonSerializer.Serialize(new
        {
            source = args[1],
            destination = args[2],
            entries,
            unpackedMb = bytes / 1048576,
            packedMb = File.Exists(args[2]) ? new FileInfo(args[2]).Length / 1048576 : 0,
            log,
        }, Pretty));
    }

    /// <summary>
    /// --patch-gacha &lt;table.bytes&gt; [--years N] [--now unix] [--dry-run] [out.json]
    ///
    /// Extends the client's gacha windows in place (P551). `--now` should be the clock the client is served
    /// (`ELMO_SERVER_TIME`), not the host clock: a window that ends before the pin is not live to the client.
    /// </summary>
    private static void PatchGacha(string[] args)
    {
        string table = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : "";
        int years = 2;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool dry = args.Contains("--dry-run", StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < args.Length - 1; i++)
        {
            if (args[i] == "--years" && int.TryParse(args[i + 1], out int y)) years = y;
            if (args[i] == "--now" && long.TryParse(args[i + 1], out long n)) now = n;
        }

        GachaWindowPatcher.Report report = GachaWindowPatcher.Patch(table, years, now, dry);
        string outPath = args.LastOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                         ?? "setup-gacha.json";

        File.WriteAllText(outPath, JsonSerializer.Serialize(new
        {
            ok = report.Ok,
            rows = report.Rows,
            modelled = report.Modelled,
            liveBefore = report.LiveBefore,
            liveAfter = report.LiveAfter,
            changed = report.Changed,
            backup = report.Backup,
            message = report.Message,
        }));
    }

    /// <summary>
    /// --write-script &lt;gameFolder&gt; [out.json] — regenerate `run-server.cmd` for this install root and print
    /// its ELMO_* lines, so the generated environment can be inspected without running the wizard.
    /// </summary>
    private static void WriteScript(string[] args)
    {
        string folder = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : "";
        GameInstall? game = InstallerService.Inspect(folder);
        if (game is null)
        {
            File.WriteAllText(args.LastOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                              ?? "setup-script.json", JsonSerializer.Serialize(new { ok = false, message = "not a game folder" }));
            return;
        }

        var service = new InstallerService();
        var lines = new List<string>();
        InstallerService.StepResult result = service.WriteRunScript(game, 7001, lines.Add);

        string path = Path.Combine(service.InstallRoot, "run-server.cmd");
        string[] env = File.Exists(path) ? File.ReadAllLines(path) : [];
        File.WriteAllText(args.LastOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                          ?? "setup-script.json", JsonSerializer.Serialize(new
        {
            ok = result.Ok,
            message = result.Message,
            path,
            env = env.Where(line => line.StartsWith("set ELMO_", StringComparison.Ordinal)).ToArray(),
        }));
    }

    /// <summary>--banners &lt;gameFolder&gt; [out.json] — the same call the panel's "Extend banner windows" makes.</summary>
    private static void Banners(string[] args)
    {
        string folder = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : "";
        var service = new InstallerService();
        var lines = new List<string>();
        InstallerService.StepResult result = service.RefreshBanners(folder, lines.Add);

        string outPath = args.LastOrDefault(a => a.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                         ?? "setup-banners.json";
        File.WriteAllText(outPath, JsonSerializer.Serialize(new
        {
            ok = result.Ok,
            message = result.Message,
            lines,
        }));
    }

    private static void ResetStarter(string[] args)
    {
        string? database = null;

        var service = new InstallerService();
        var lines = new List<string>();
        InstallerService.StepResult result = service.ResetStarter(lines.Add, database);

        File.WriteAllText(OutPath(args, 1, "setup-reset.json"), JsonSerializer.Serialize(new
        {
            ok = result.Ok,
            message = result.Message,
            database = database ?? "(from appsettings)",
            log = lines,
        }, Pretty));
    }
}
