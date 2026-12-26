using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Perch;

/// <summary>Which app or website is playing, and how to bring it up when its cover is clicked.</summary>
static class MediaApps
{
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr p);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int max);
    delegate bool EnumProc(IntPtr h, IntPtr p);

    static readonly string[] Sites = ["YouTube Music", "YouTube", "Netflix", "Twitch", "Disney+", "Prime Video", "Hulu", "HBO Max", "Max", "Crunchyroll", "Plex", "SoundCloud", "Vimeo"];
    static readonly Dictionary<string, string> Known = new();
    static string? missed;
    static long retry;

    public static bool IsSpotify(string? id) => id?.Contains("spotify", StringComparison.OrdinalIgnoreCase) == true;

    public static bool IsVideoSite(string? app) => app != null && app is not ("YouTube Music" or "SoundCloud") && Sites.Contains(app);

    static readonly Lazy<bool> spotify = new(() =>
    {
        try
        {
            if (Registry.ClassesRoot.OpenSubKey("spotify") is { } k) { k.Dispose(); return true; }
            using var store = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            return store?.GetSubKeyNames().Any(n => n.StartsWith("SpotifyAB.", StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch (Exception) { return false; }
    });

    /// <summary>Is the Spotify app installed? Decides whether the idle widget offers to open it.</summary>
    public static bool HasSpotify => spotify.Value;

    /// <summary>The program behind a media session id, for browsers and classic apps.</summary>
    static string? ProcessOf(string id)
    {
        var s = id.ToLowerInvariant();
        if (s.StartsWith("chrome")) return "chrome";
        if (s.StartsWith("msedge")) return "msedge";
        if (s.StartsWith("308046b0af4a39cb") || s.StartsWith("firefox")) return "firefox";
        if (s.StartsWith("brave")) return "brave";
        if (s.StartsWith("opera")) return "opera";
        if (s.StartsWith("vivaldi")) return "vivaldi";
        return s.EndsWith(".exe") ? s[(s.LastIndexOf('\\') + 1)..^4] : null;
    }

    static List<(IntPtr h, string title)> WindowsOf(string process)
    {
        var list = new List<(IntPtr, string)>();
        var procs = Process.GetProcessesByName(process);
        var ids = procs.Select(p => (uint)p.Id).ToHashSet();
        foreach (var p in procs) p.Dispose();
        if (ids.Count == 0) return list;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            GetWindowThreadProcessId(h, out var pid);
            if (!ids.Contains(pid)) return true;
            var sb = new StringBuilder(512);
            if (GetWindowText(h, sb, sb.Capacity) > 0) list.Add((h, sb.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>
    /// "YouTube", "Netflix"… for something playing in a browser. Browsers only tell Windows their own name, so this looks for
    /// the site in the title of the browser window showing it. Null if it can't tell (e.g. it plays in a background tab).
    /// </summary>
    public static string? Site(string? id, string title)
    {
        if (id == null || ProcessOf(id) is not ("chrome" or "msedge" or "firefox" or "brave" or "opera" or "vivaldi") || title.Length < 2) return null;
        var key = id + "\n" + title;
        if (Known.TryGetValue(key, out var site)) return site;
        if (key == missed && Environment.TickCount64 < retry) return null; // not found just now: look again in a few seconds
        (missed, retry) = (key, Environment.TickCount64 + 4000);
        foreach (var (_, t) in WindowsOf(ProcessOf(id)!))
        {
            var hit = Sites.FirstOrDefault(s => t.Contains(s, StringComparison.OrdinalIgnoreCase) && (s.Length > 3 || t.Contains($"| {s}") || t.Contains($"- {s}")));
            if (hit == null || !(t.Contains(title, StringComparison.OrdinalIgnoreCase) || title.Contains(hit, StringComparison.OrdinalIgnoreCase) || t.StartsWith(hit, StringComparison.OrdinalIgnoreCase))) continue;
            if (Known.Count > 200) Known.Clear();
            return Known[key] = hit;
        }
        return null;
    }

    /// <summary>Brings the playing app to the front. With nothing playing, opens Spotify.</summary>
    public static void Open(string? id)
    {
        try
        {
            if (id == null || IsSpotify(id)) { Start("spotify:"); return; }
            if (ProcessOf(id) is string p)
            {
                var all = WindowsOf(p);
                if (all.Count == 0) return;
                var h = all.OrderByDescending(w => Sites.Any(s => w.title.Contains(s, StringComparison.OrdinalIgnoreCase))).First().h;
                if (IsIconic(h)) ShowWindow(h, 9);
                SetForegroundWindow(h);
            }
            else if (id.Contains('!')) Start(@"shell:AppsFolder\" + id);
        }
        catch (Exception ex) { Log.Error($"opening {id}: {ex.Message}"); }
    }

    static void Start(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
}
