using System.Windows;
using ElmoSimulator.Setup;

namespace ElmoSimulator.Setup;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Headless switches (see --check/--prereq/--install-postgres/--resolve/--reset-starter below).
        if (Headless.Run(args)) return;

        // One executable, two windows: the installer until the install owns a connection string,
        // the panel afterwards. --setup opens the wizard anyway, which is what "repair" means.
        var service = new InstallerService();
        bool forceSetup = args.Any(a => a.Equals("--setup", StringComparison.OrdinalIgnoreCase));
        int page = 0;
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--page" && int.TryParse(args[i + 1], out int parsed)) page = parsed;

        // OnLastWindowClose, not OnMainWindowClose: the wizard and the panel hand over to each other in
        // process, and closing the first one used to shut the whole application down mid-handover.
        var app = new Application { ShutdownMode = ShutdownMode.OnLastWindowClose };
        app.Run(service.IsInstalled && !forceSetup ? new PanelWindow() : new MainWindow(page));
    }
}
