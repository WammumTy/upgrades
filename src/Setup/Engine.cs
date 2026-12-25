using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using Microsoft.Win32;

namespace PerchSetup;

sealed class InstallOptions
{
    public string Dir = "";
    public bool Desktop;
    /// <summary>Run Perch at sign-in? Null until the user has answered.</summary>
    public bool? Startup;
}

/// <summary>Installs and removes Perch for the current user. No administrator rights needed.</summary>
static class Engine
{
    /// <summary>Lists what setup put in the install folder. Perch also uses it to know it's installed rather than portable.</summary>
    public const string FileList = "installed.txt";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Perch";

    static Stream? OpenPayload() => Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");
    public static bool HasPayload { get; } = Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains("payload.zip");
    public static string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

    static string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
    public static string DefaultDir => Path.Combine(Folder(Environment.SpecialFolder.LocalApplicationData), "Programs", "Perch");
    public static string DataDir => Path.Combine(Folder(Environment.SpecialFolder.ApplicationData), "Perch");
    static string StartMenuLink => Path.Combine(Folder(Environment.SpecialFolder.Programs), "Perch.lnk");
    static string DesktopLink => Path.Combine(Folder(Environment.SpecialFolder.DesktopDirectory), "Perch.lnk");
    public static bool HasDesktopShortcut => InstalledDir != null && File.Exists(DesktopLink);

    /// <summary>Where Perch is installed now, or null.</summary>
    public static string? InstalledDir
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return k?.GetValue("InstallLocation") is string d && File.Exists(Path.Combine(d, FileList)) ? d : null;
        }
    }

    /// <summary>The command that starts Perch at sign-in, or null when it doesn't.</summary>
    public static string? StartupTarget
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Perch") as string; }
    }

    public static string? UnsupportedReason()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        int.TryParse(k?.GetValue("CurrentBuildNumber") as string, out int build);
        return build < 19041 ? "Perch needs Windows 11, or Windows 10 version 2004 or newer." : null;
    }

    /// <summary>Why Perch can't go in this folder, or null if it can. Never mixes Perch with someone's other files.</summary>
    public static string? FolderProblem(string dir)
    {
        if (!Path.IsPathRooted(dir)) return "Choose a full folder path.";
        if (File.Exists(Path.Combine(dir, FileList))) return null;
        return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()
            ? $"{dir} already has other files in it. Choose a different folder." : null;
    }

    public static void Install(InstallOptions o, Action<double> progress)
    {
        var dir = Path.GetFullPath(o.Dir);
        if (FolderProblem(dir) is string problem) throw new InvalidOperationException(problem);
        ClosePerch(dir, onlyInstalled: false);

        Directory.CreateDirectory(dir);
        var listFile = Path.Combine(dir, FileList);
        var old = File.Exists(listFile) ? File.ReadAllLines(listFile) : Array.Empty<string>();

        using (var zip = new ZipArchive(OpenPayload()!, ZipArchiveMode.Read))
        {
            var entries = zip.Entries.Where(e => e.Name.Length > 0).ToList();
            var files = entries.Select(e => e.FullName.Replace('/', '\\')).ToList();
            // Written first and including the old names, so an interrupted install can still be uninstalled.
            File.WriteAllLines(listFile, files.Union(old, StringComparer.OrdinalIgnoreCase));

            double total = Math.Max(1, entries.Sum(e => (double)e.Length)), done = 0;
            var buffer = new byte[1 << 20];
            for (int i = 0; i < entries.Count; i++)
            {
                var target = Inside(dir, files[i]);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using var from = entries[i].Open();
                using var to = File.Create(target);
                for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                {
                    to.Write(buffer, 0, n);
                    progress((done += n) / total);
                }
            }
            DeleteFiles(dir, old.Except(files, StringComparer.OrdinalIgnoreCase)); // left over from an older version
            File.WriteAllLines(listFile, files);
            Register(dir, (int)(total / 1024));
        }

        var exe = Path.Combine(dir, "Perch.exe");
        ShellLink.Create(StartMenuLink, exe);
        if (o.Desktop) ShellLink.Create(DesktopLink, exe);
        else if (PointsInto(DesktopLink, dir)) File.Delete(DesktopLink);
        SetStartup(o.Startup == true, exe);
    }

    static void Register(string dir, int sizeKb)
    {
        using var k = Registry.CurrentUser.CreateSubKey(UninstallKey);
        var uninstall = $"\"{Path.Combine(dir, "Uninstall.exe")}\"";
        k.SetValue("DisplayName", "Perch");
        k.SetValue("DisplayVersion", Version);
        k.SetValue("Publisher", "Perch");
        k.SetValue("DisplayIcon", Path.Combine(dir, "Perch.exe"));
        k.SetValue("InstallLocation", dir);
        k.SetValue("UninstallString", uninstall);
        k.SetValue("QuietUninstallString", uninstall + " /silent");
        k.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
        k.SetValue("NoModify", 1, RegistryValueKind.DWord);
        k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void SetStartup(bool on, string exe)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on)
        {
            run.SetValue("Perch", $"\"{exe}\"");
            // If it was switched off in Task Manager before, Windows would silently ignore this "yes".
            using var approved = Registry.CurrentUser.OpenSubKey(RunApprovedKey, writable: true);
            approved?.DeleteValue("Perch", false);
        }
        else run.DeleteValue("Perch", false);
    }

    public static void Uninstall(string dir, bool deleteData)
    {
        var listFile = Path.Combine(dir, FileList);
        if (!File.Exists(listFile)) throw new InvalidOperationException("Perch isn't installed in this folder.");
        ClosePerch(dir, onlyInstalled: true);

        // Only what setup installed: anything else in the folder isn't ours to delete.
        DeleteFiles(dir, File.ReadAllLines(listFile).Concat(new[] { FileList }));
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);

        foreach (var link in new[] { StartMenuLink, DesktopLink })
            if (PointsInto(link, dir)) File.Delete(link);
        if (StartupTarget?.IndexOf(dir + "\\", StringComparison.OrdinalIgnoreCase) >= 0) SetStartup(false, "");
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        if (deleteData && Directory.Exists(DataDir)) Directory.Delete(DataDir, true);
    }

    static string Inside(string dir, string rel)
    {
        var full = Path.GetFullPath(Path.Combine(dir, rel));
        if (!full.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Bad file name: {rel}");
        return full;
    }

    static void DeleteFiles(string dir, IEnumerable<string> names)
    {
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rel in names.Where(n => n.Trim().Length > 0))
        {
            var file = Inside(dir, rel);
            for (int attempt = 0; File.Exists(file); attempt++)
            {
                try { File.Delete(file); }
                catch (Exception ex) when (attempt < 10 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(300); } // still closing, or being scanned
            }
            for (var d = Path.GetDirectoryName(file)!; d.Length > dir.Length; d = Path.GetDirectoryName(d)!) folders.Add(d);
        }
        foreach (var d in folders.OrderByDescending(f => f.Length))
            if (Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
    }

    /// <summary>
    /// Asks a running Perch to save and exit. Installing closes any copy (only one can run at a time);
    /// uninstalling only cares about the installed one. A stuck installed copy is ended so its files can be replaced.
    /// </summary>
    static void ClosePerch(string dir, bool onlyInstalled)
    {
        var all = Process.GetProcessesByName("Perch");
        try
        {
            var installed = all.Where(p => PathOf(p)?.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) == true).ToList();
            var targets = onlyInstalled ? installed : all.ToList();
            if (targets.Count == 0) return;
            if (EventWaitHandle.TryOpenExisting(@"Local\Perch.Widgets.Exit", out var signal))
                using (signal) signal.Set();
            var clock = Stopwatch.StartNew();
            foreach (var p in targets) p.WaitForExit((int)Math.Max(0, 8000 - clock.ElapsedMilliseconds));
            foreach (var p in installed.Where(p => !p.HasExited)) { p.Kill(); p.WaitForExit(5000); }
        }
        finally { foreach (var p in all) p.Dispose(); }
    }

    static string? PathOf(Process p)
    {
        try { return p.MainModule.FileName; }
        catch { return null; } // another user's, or already gone
    }

    static bool PointsInto(string link, string dir) =>
        File.Exists(link) && ShellLink.Target(link).StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Reads and writes .lnk shortcuts.</summary>
static class ShellLink
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class CShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr findData, uint flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int max, out int icon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
        void Resolve(IntPtr hwnd, uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    public static void Create(string link, string exe)
    {
        var l = (IShellLinkW)new CShellLink();
        l.SetPath(exe);
        l.SetWorkingDirectory(Path.GetDirectoryName(exe)!);
        l.SetDescription("Desktop widgets");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        ((IPersistFile)l).Save(link, true);
    }

    public static string Target(string link)
    {
        var l = (IShellLinkW)new CShellLink();
        ((IPersistFile)l).Load(link, 0);
        var sb = new System.Text.StringBuilder(1024);
        l.GetPath(sb, sb.Capacity, IntPtr.Zero, 4 /* raw path */);
        return Environment.ExpandEnvironmentVariables(sb.ToString());
    }
}
