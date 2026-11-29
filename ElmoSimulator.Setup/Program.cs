using System.IO;
using System.Text.Json;
using System.Windows;

namespace ElmoSimulator.Setup;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Headless mode for CI / the release smoke test:
        //   ElmoSimulator.Setup.exe --check <folder|all> [out.json]
        if (args.Length >= 2 && args[0] == "--check")
        {
            var service = new InstallerService();
            var installs = args[1].Equals("all", StringComparison.OrdinalIgnoreCase)
                ? service.Discover()
                : InstallerService.Inspect(args[1]) is { } one ? new[] { one } : Array.Empty<GameInstall>();

            var payload = new
            {
                installs = installs.Select(i => new
                {
                    path = i.Path, source = i.Source, buildId = i.BuildId,
                    version = i.Version, supported = i.Supported, detail = i.Detail,
                }),
                payloadRoot = service.PayloadRoot,
                payloadPresent = Directory.Exists(service.PayloadRoot),
                port7001Free = InstallerService.PortIsFree(7001),
                port443Free = InstallerService.PortIsFree(443),
            };

            string outPath = args.Length >= 3 ? args[2] : "setup-check.json";
            File.WriteAllText(outPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        // Headless resolver smoke test:
        //   ElmoSimulator.Setup.exe --resolve <picked folder|exe> [out.json]
        if (args.Length >= 2 && args[0] == "--resolve")
        {
            (GameInstall? install, string message) = InstallerService.ResolvePicked(args[1]);
            var payload = new
            {
                picked = args[1],
                message,
                install = install is null ? null : (object)new
                {
                    path = install.Path, source = install.Source, buildId = install.BuildId,
                    version = install.Version, supported = install.Supported, detail = install.Detail,
                },
            };

            string resolvePath = args.Length >= 3 ? args[2] : "setup-resolve.json";
            File.WriteAllText(resolvePath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        // Headless prerequisite scan:
        //   ElmoSimulator.Setup.exe --prereq [out.json]
        if (args.Length >= 1 && args[0] == "--prereq")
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

            string prereqPath = args.Length >= 2 ? args[1] : "setup-prereq.json";
            File.WriteAllText(prereqPath, JsonSerializer.Serialize(
                new { found = rows.Count, bundledZip = PostgresPortable.BundledZip, rows }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        // Headless portable PostgreSQL install (download + extract + initdb + start):
        //   ElmoSimulator.Setup.exe --install-postgres [out.json]
        if (args.Length >= 1 && args[0] == "--install-postgres")
        {
            var stages = new List<object>();
            var progress = new Progress<PostgresPortable.Progress>(p =>
                stages.Add(new { phase = p.Phase, percent = Math.Round(p.Fraction * 100), detail = p.Detail }));

            PostgresPortable.InstallAsync(progress, CancellationToken.None).GetAwaiter().GetResult();
            int port = PostgresPortable.PickPort();
            InstallerService.SavePort(port);
            (bool running, string message) = PostgresPortable.EnsureRunning(port);

            string installPath = args.Length >= 2 ? args[1] : "setup-postgres.json";
            File.WriteAllText(installPath, JsonSerializer.Serialize(new
            {
                installed = PostgresPortable.IsInstalled,
                root = PostgresPortable.Root,
                port,
                running,
                message,
                stages,
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        // Headless starter reset (QA against a scratch copy of the database):
        //   ElmoSimulator.Setup.exe --reset-starter <out.json> [--database <name>]
        if (args.Length >= 1 && args[0] == "--reset-starter")
        {
            string? database = null;
            for (int i = 2; i < args.Length - 1; i++)
                if (args[i] == "--database") database = args[i + 1];

            var service = new InstallerService();
            var lines = new List<string>();
            InstallerService.StepResult result = service.ResetStarter(m => lines.Add(m), database);

            string resetPath = args.Length >= 2 ? args[1] : "setup-reset.json";
            File.WriteAllText(resetPath, JsonSerializer.Serialize(new
            {
                ok = result.Ok,
                message = result.Message,
                database = database ?? "(from appsettings)",
                log = lines,
            }, new JsonSerializerOptions { WriteIndented = true }));
            return;
        }

        // QA: open the wizard as if the machine had no PostgreSQL.
        if (args.Contains("--portable", StringComparer.OrdinalIgnoreCase)) MainWindow.ForcePortable = true;

        // QA switch: open on a given step (0 Welcome … 4 Play).
        int page = 0;
        if (args.Length >= 2 && args[0] == "--page" && int.TryParse(args[1], out int parsed)) page = parsed;

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Run(new MainWindow(page));
    }
}
