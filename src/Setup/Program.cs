using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace PerchSetup;

/// <summary>
/// PerchSetup.exe [/silent] [/startup=yes|no] [/desktop=yes|no] [/dir="C:\...\Perch"]
/// Uninstall.exe  [/silent] [/deletedata]
/// </summary>
static class Program
{
    static string[] args = Array.Empty<string>();

    static bool Has(string name) => args.Any(a => a.Equals("/" + name, StringComparison.OrdinalIgnoreCase));

    static string? Value(string name) => args
        .Where(a => a.StartsWith("/" + name + "=", StringComparison.OrdinalIgnoreCase))
        .Select(a => a.Substring(name.Length + 2).Trim('"')).FirstOrDefault();

    static bool? YesNo(string name) => Value(name)?.ToLowerInvariant() switch { "yes" => true, "no" => false, _ => null };

    [STAThread]
    static int Main(string[] argv)
    {
        args = argv;
        bool silent = Has("silent");
        try
        {
            return Engine.HasPayload ? Install(silent) : Uninstall(silent);
        }
        catch (Exception ex)
        {
            if (!silent) MessageBox.Show(ex.Message, "Perch Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    static int Install(bool silent)
    {
        if (Engine.UnsupportedReason() is string why) throw new InvalidOperationException(why);
        var options = new InstallOptions
        {
            Dir = Engine.InstalledDir ?? Value("dir") ?? Engine.DefaultDir,
            Desktop = YesNo("desktop") ?? Engine.HasDesktopShortcut,
            Startup = YesNo("startup"),
        };
        if (!silent) return new Application().Run(new SetupWindow(options));
        options.Startup ??= Engine.StartupTarget != null; // nobody to ask: leave it as it is
        Engine.Install(options, _ => { });
        return 0;
    }

    static int Uninstall(bool silent)
    {
        var self = Assembly.GetExecutingAssembly().Location;
        if (Value("from") is not string dir)
        {
            // A running program can't delete itself, so continue from a copy in the temp folder.
            dir = Path.GetDirectoryName(self)!;
            if (!File.Exists(Path.Combine(dir, Engine.FileList))) throw new InvalidOperationException("Perch isn't installed in this folder.");
            var copy = Path.Combine(Path.GetTempPath(), $"PerchUninstall-{Guid.NewGuid():N}.exe");
            File.Copy(self, copy);
            using var p = Process.Start(new ProcessStartInfo(copy, $"\"/from={dir}\" {string.Join(" ", args)}")
            { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() })!;
            return 0;
        }
        try
        {
            if (!silent) return new Application().Run(new SetupWindow(dir));
            Engine.Uninstall(dir, Has("deletedata"));
            return 0;
        }
        finally
        {
            // Remove the temp copy once this process has ended.
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & del \"{self}\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath() })?.Dispose();
        }
    }
}
