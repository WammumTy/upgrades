using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Perch;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0].Equals("--snapshot", StringComparison.OrdinalIgnoreCase))
        {
            // --snapshot out.png [Skin|all] [Theme|all] [clear]
            bool clear = args.Skip(2).Any(a => a.Equals("clear", StringComparison.OrdinalIgnoreCase));
            var rest = args.Skip(2).Where(a => !a.Equals("clear", StringComparison.OrdinalIgnoreCase)).ToArray();
            return Snapshot.Run(System.IO.Path.GetFullPath(args[1]), rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1), clear);
        }

        // Setup and the uninstaller signal this to close Perch cleanly before replacing or removing its files.
        using var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Perch.Widgets.Exit");
        using var mutex = new Mutex(true, @"Local\Perch.Widgets.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Perch is already running.\n\nLook for its icon in the system tray (you may need to click the ^ arrow next to the clock).",
                "Perch", MessageBoxButton.OK, MessageBoxImage.Information);
            return 0;
        }

        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        System.Windows.Forms.ToolStripManager.Renderer = new DarkRenderer();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new PerchHost(app);

        app.DispatcherUnhandledException += (_, e) => { Log.Error(e.Exception, "unhandled"); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error(e.ExceptionObject?.ToString() ?? "unknown error");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception, "task"); e.SetObserved(); };

        app.Startup += (_, _) =>
        {
            Defaults.Sync();
            host.Start();
            ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) => app.Dispatcher.BeginInvoke(host.Exit), null, Timeout.Infinite, true);
        };
        app.Exit += (_, _) => host.Shutdown();
        return app.Run();
    }
}
