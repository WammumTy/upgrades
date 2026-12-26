using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Perch;

/// <summary>
/// Portable copy: skins, settings and the log live next to Perch.exe.
/// Installed copy (setup leaves an installed.txt): they live in %APPDATA%\Perch, so updates never touch them.
/// </summary>
static class Paths
{
    /// <summary>The folder Perch.exe is in.</summary>
    public static string App { get; } = AppContext.BaseDirectory.TrimEnd('\\', '/');
    public static bool Installed { get; } = File.Exists(Path.Combine(App, "installed.txt"));
    public static string Root { get; } = ResolveRoot();

    static string ResolveRoot()
    {
        var env = Environment.GetEnvironmentVariable("PERCH_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return env;
        return Installed ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Perch") : App;
    }

    public static string Skins => Path.Combine(Root, "Skins");
    public static string Settings => Path.Combine(Root, "settings.json");
    public static string LogFile => Path.Combine(Root, "perch.log");
    public static string Theme => Path.Combine(Skins, "_theme.json");
}

static class Log
{
    static readonly object Gate = new();
    public static void Info(string msg) => Write("INFO", msg);
    public static void Error(string msg) => Write("ERROR", msg);
    public static void Error(Exception ex, string? context = null) => Write("ERROR", (context != null ? context + ": " : "") + ex);

    static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                var fi = new FileInfo(Paths.LogFile);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
                File.AppendAllText(Paths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}

/// <summary>A problem in a skin file. Its message is shown to the user on the error widget.</summary>
sealed class SkinException(string message) : Exception(message);

static class Json
{
    public static readonly JsonDocumentOptions DocOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static JsonNode? ParseFile(string path) => JsonNode.Parse(ReadShared(path), null, DocOptions);

    public static string ReadShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sr = new StreamReader(fs);
        return sr.ReadToEnd();
    }

    public static string AsString(JsonNode? n) =>
        n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString();
}

/// <summary>Replaces $name with variable values (theme + skin variables).</summary>
static class Vars
{
    static readonly Regex Rx = new(@"\$([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.Compiled);

    public static string Expand(string s, IReadOnlyDictionary<string, string> vars)
    {
        if (s.IndexOf('$') < 0 || vars.Count == 0) return s;
        for (int i = 0; i < 4 && s.IndexOf('$') >= 0; i++)
        {
            var next = Rx.Replace(s, m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
            if (next == s) break;
            s = next;
        }
        return s;
    }
}

/// <summary>Tiny arithmetic evaluator so layouts can say "x": "$width - 20".</summary>
static class Expr
{
    public static double Eval(string s)
    {
        int i = 0;
        double v = Add(s, ref i);
        Skip(s, ref i);
        if (i < s.Length) throw new FormatException();
        return v;
    }

    static void Skip(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    static double Add(string s, ref int i)
    {
        double v = Mul(s, ref i);
        while (true)
        {
            Skip(s, ref i);
            if (i < s.Length && (s[i] == '+' || s[i] == '-'))
            {
                char op = s[i++];
                double r = Mul(s, ref i);
                v = op == '+' ? v + r : v - r;
            }
            else return v;
        }
    }

    static double Mul(string s, ref int i)
    {
        double v = Unary(s, ref i);
        while (true)
        {
            Skip(s, ref i);
            if (i < s.Length && (s[i] == '*' || s[i] == '/'))
            {
                char op = s[i++];
                double r = Unary(s, ref i);
                v = op == '*' ? v * r : v / r;
            }
            else return v;
        }
    }

    static double Unary(string s, ref int i)
    {
        Skip(s, ref i);
        if (i >= s.Length) throw new FormatException();
        if (s[i] == '-') { i++; return -Unary(s, ref i); }
        if (s[i] == '+') { i++; return Unary(s, ref i); }
        if (s[i] == '(')
        {
            i++;
            double v = Add(s, ref i);
            Skip(s, ref i);
            if (i >= s.Length || s[i] != ')') throw new FormatException();
            i++;
            return v;
        }
        int start = i;
        while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '.')) i++;
        if (start == i) throw new FormatException();
        return double.Parse(s.AsSpan(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}

static class Palette
{
    public static bool TryParse(string s, out Color c)
    {
        c = Colors.Transparent;
        s = s.Trim();
        if (s.Length == 0) return false;
        if (s.Contains(','))
        {
            var parts = s.Split(',');
            if (parts.Length is < 3 or > 4) return false;
            var b = new byte[4];
            b[3] = 255;
            for (int i = 0; i < parts.Length; i++)
                if (!byte.TryParse(parts[i].Trim(), out b[i])) return false;
            c = Color.FromArgb(b[3], b[0], b[1], b[2]);
            return true;
        }
        try { c = (Color)ColorConverter.ConvertFromString(s); return true; }
        catch { return false; }
    }

    public static Color Parse(string s, string context) =>
        TryParse(s, out var c) ? c : throw new SkinException($"{context}: invalid color \"{s}\" (use #RRGGBB, #AARRGGBB or r,g,b[,a])");

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static Brush Fill(Color c1, Color? c2, double angle)
    {
        if (c2 is not Color end) return Brush(c1);
        var g = new LinearGradientBrush(c1, end, angle);
        g.Freeze();
        return g;
    }

    public static Color Alpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(c.A * a, 0, 255), c.R, c.G, c.B);
}

/// <summary>Typed access to a JSON object in a skin, with $variable expansion and helpful errors.</summary>
sealed class Props(JsonObject obj, IReadOnlyDictionary<string, string> vars, string where, string folder)
{
    public JsonObject Obj { get; } = obj;
    public string Where { get; } = where;
    public string Folder { get; } = folder;

    public Props For(JsonObject o, string where) => new(o, vars, where, Folder);

    public bool Has(string k) => Obj.TryGetPropertyValue(k, out var n) && n is not null;

    public string? Str(string k, string? def = null)
    {
        if (!Obj.TryGetPropertyValue(k, out var n) || n is null) return def;
        return Vars.Expand(Json.AsString(n), vars);
    }

    public double Num(string k, double def)
    {
        var s = Str(k);
        if (s == null) return def;
        try { return Expr.Eval(s); }
        catch (Exception) { throw new SkinException($"{Where}: \"{k}\" must be a number (got \"{s}\")"); }
    }

    public double? NumOpt(string k) => Has(k) ? Num(k, 0) : null;

    public bool Bool(string k, bool def)
    {
        var s = Str(k);
        if (s == null) return def;
        return s.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "on";
    }

    public Color? GetColor(string k)
    {
        var s = Str(k);
        if (string.IsNullOrWhiteSpace(s)) return null;
        return Palette.Parse(s, $"{Where}: \"{k}\"");
    }

    public Brush? GetBrush(string k) => GetColor(k) is Color c ? Palette.Brush(c) : null;

    /// <summary>Color from a theme variable, e.g. ThemeColor("accent", fallback).</summary>
    public Color ThemeColor(string name, Color fallback) =>
        vars.TryGetValue(name, out var s) && Palette.TryParse(s, out var c) ? c : fallback;

    public string Theme(string name, string fallback) => vars.TryGetValue(name, out var s) && s.Length > 0 ? s : fallback;

    public JsonArray? Arr(string k) => Obj.TryGetPropertyValue(k, out var n) ? n as JsonArray : null;

    public Props? Child(string k) =>
        Obj.TryGetPropertyValue(k, out var n) && n is JsonObject o ? new Props(o, vars, $"{Where}.{k}", Folder) : null;

    public List<string> StrList(string k)
    {
        var list = new List<string>();
        if (!Obj.TryGetPropertyValue(k, out var n) || n is null) return list;
        if (n is JsonArray a)
        {
            foreach (var item in a)
                if (item is not null) list.Add(Vars.Expand(Json.AsString(item), vars));
        }
        else list.Add(Vars.Expand(Json.AsString(n), vars));
        return list;
    }
}

static class Fmt
{
    static readonly string[] Units = ["B", "KB", "MB", "GB", "TB", "PB"];

    public static string Bytes(double b)
    {
        int i = 0;
        double v = Math.Max(0, b);
        while (v >= 1000 && i < Units.Length - 1) { v /= 1024; i++; }
        var f = i == 0 || v >= 100 ? "0" : v >= 10 ? "0.0" : "0.00";
        return v.ToString(f, CultureInfo.CurrentCulture) + " " + Units[i];
    }

    public static string Duration(TimeSpan t)
    {
        if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h {t.Minutes}m";
        if (t.TotalHours >= 1) return $"{t.Hours}h {t.Minutes}m";
        if (t.TotalMinutes >= 1) return $"{t.Minutes}m {t.Seconds}s";
        return $"{t.Seconds}s";
    }

    public static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    public static double? ToDouble(object? v) => v switch
    {
        double d => d,
        float f => f,
        int i => i,
        long l => l,
        bool b => b ? 1 : 0,
        string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) => r,
        _ => null,
    };
}

static class Native
{
    public const int GWL_EXSTYLE = -20;
    public const int GWLP_HWNDPARENT = -8;
    public const long WS_EX_TRANSPARENT = 0x20;
    public const long WS_EX_TOOLWINDOW = 0x80;
    public const long WS_EX_APPWINDOW = 0x40000;
    public const int WM_WINDOWPOSCHANGING = 0x0046, WM_SYSCOMMAND = 0x0112, SC_CLOSE = 0xF060;
    public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    public static readonly IntPtr HWND_BOTTOM = new(1);

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SPPI { public long Idle, Kernel, User, Reserved1, Reserved2; public int Reserved3; }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string? cls, string? name);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);
    [DllImport("kernel32.dll")] public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);
    [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(int cls, [Out] SPPI[] buffer, int length, out int returned);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    /// <summary>Where the main taskbar is, in screen pixels.</summary>
    public static System.Drawing.Rectangle? TaskbarRect() =>
        FindWindow("Shell_TrayWnd", null) is var h && h != IntPtr.Zero && GetWindowRect(h, out var r) ? System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;

    public static void SetExStyle(IntPtr hwnd, long add, long remove)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex = (ex | add) & ~remove;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    public static IntPtr GetOwner(IntPtr hwnd) => GetWindowLongPtr(hwnd, GWLP_HWNDPARENT);
    public static void SetOwner(IntPtr hwnd, IntPtr owner) => SetWindowLongPtr(hwnd, GWLP_HWNDPARENT, owner);

    public static SPPI[] ProcessorTimes()
    {
        var arr = new SPPI[Environment.ProcessorCount];
        int status = NtQuerySystemInformation(8, arr, Marshal.SizeOf<SPPI>() * arr.Length, out _);
        if (status != 0) throw new InvalidOperationException($"NtQuerySystemInformation failed (0x{status:X})");
        return arr;
    }
}
