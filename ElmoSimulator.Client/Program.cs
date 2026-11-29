using System.Windows;

namespace ElmoSimulator.Client;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        app.Run(new ClientWindow());
    }
}
