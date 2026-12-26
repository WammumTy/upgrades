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
            // --snapshot out.png [Widget|all] [Theme|all] [clear] [plain] [#color]
            bool clear = args.Skip(2).Any(a => a.Equals("clear", StringComparison.OrdinalIgnoreCase));
            var accent = args.Skip(2).FirstOrDefault(a => a.StartsWith("#") || a.Equals(Accent.Wallpaper, StringComparison.OrdinalIgnoreCase));
            var rest = args.Skip(2).Where(a => a != accent && !a.Equals("clear", StringComparison.OrdinalIgnoreCase) && !a.Equals("plain", StringComparison.OrdinalIgnoreCase)).ToArray();
            Snapshot.Plain = args.Skip(2).Any(a => a.Equals("plain", StringComparison.OrdinalIgnoreCase));
            return Snapshot.Run(System.IO.Path.GetFullPath(args[1]), rest.ElementAtOrDefault(0), rest.ElementAtOrDefault(1), clear, accent?.ToLowerInvariant());
        }

        // Setup and the uninstaller signal this to close Perch cleanly before replacing or removing its files.
        // A separate PERCH_HOME is a separate Perch, so trying things out doesn't disturb the real one.
        var home = Environment.GetEnvironmentVariable("PERCH_HOME");
        var id = string.IsNullOrEmpty(home) ? "" : "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(home.ToLowerInvariant())), 0, 6);
        using var exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Perch.Widgets.Exit" + id);
        using var openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Perch.Widgets.Open" + id);
        using var mutex = new Mutex(true, @"Local\Perch.Widgets.SingleInstance" + id, out bool first);
        if (!first)
        {
            Native.AllowSetForegroundWindow(-1);
            openSignal.Set(); // already running: bring up its window instead
            return 0;
        }

        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        System.Windows.Forms.ToolStripManager.Renderer = new MenuRenderer();

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var host = new PerchHost(app);

        app.DispatcherUnhandledException += (_, e) => { Log.Error(e.Exception, "unhandled"); e.Handled = true; };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error(e.ExceptionObject?.ToString() ?? "unknown error");
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception, "task"); e.SetObserved(); };

        app.Startup += (_, _) =>
        {
            var carryOver = Upgrade.Prepare();
            Defaults.Sync();
            carryOver?.Invoke();
            host.Start();
            ThreadPool.RegisterWaitForSingleObject(openSignal, (_, _) => app.Dispatcher.BeginInvoke(() => host.OpenPerch()), null, Timeout.Infinite, false);
            ThreadPool.RegisterWaitForSingleObject(exitSignal, (_, _) => app.Dispatcher.BeginInvoke(host.Exit), null, Timeout.Infinite, true);
        };
        app.SessionEnding += (_, _) => host.EndSession();
        app.Exit += (_, _) => host.Shutdown();
        return app.Run();
    }
}
