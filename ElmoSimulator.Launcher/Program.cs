using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;

namespace ElmoSimulator.Launcher;

/// <summary>
/// The one thing a user clicks. On a machine that has never been installed it opens the installer;
/// afterwards it opens the control panel. No UI of its own, no state of its own — it reads the same
/// appsettings.json the rest of the release uses, so there is exactly one definition of "installed".
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string root = AppContext.BaseDirectory;
        bool forceSetup = args.Any(argument => argument.Equals("--setup", StringComparison.OrdinalIgnoreCase));

        string setup = Path.Combine(root, "app", "Setup", "ElmoSimulator.Setup.exe");
        string client = Path.Combine(root, "app", "Client", "ElmoSimulator.Client.exe");

        bool installed = IsInstalled(root);
        string target = forceSetup || !installed ? setup : client;

        if (!File.Exists(target))
        {
            // A half-copied folder: say so instead of doing nothing.
            target = File.Exists(setup) ? setup : client;
            if (!File.Exists(target))
            {
                MessageBox.Show(
                    "ElmoSimulator is incomplete: app\\Setup and app\\Client are missing.\n\n" +
                    "Re-extract the release so the whole folder is present.",
                    "ElmoSimulator", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        Process.Start(new ProcessStartInfo(target)
        {
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(target)!,
        });
    }

    /// <summary>Installed means the install step wrote a connection string — the same rule the apps use.</summary>
    private static bool IsInstalled(string root)
    {
        try
        {
            string settings = Path.Combine(root, "Server", "appsettings.json");
            if (!File.Exists(settings)) return false;

            JsonNode? node = JsonNode.Parse(File.ReadAllText(settings));
            string? connection = node?["ConnectionStrings"]?["Postgres"]?.GetValue<string>();
            return !string.IsNullOrWhiteSpace(connection);
        }
        catch
        {
            return false;
        }
    }
}
