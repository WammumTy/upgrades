using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Perch;

// Liquid-glass material.
//
// A glass widget shows the wallpaper behind it, re-rendered on the CPU the way a slab of glass would show it:
//  * lensing: inside a bezel along the edge the surface curves away (a squircle profile); each pixel there
//    samples the backdrop displaced toward the center by the refraction of Snell's law (n = 1.5),
//    so the wallpaper bends and magnifies at the rim, strongest right at the edge.
//  * a soft frost (blur + saturation) for the "regular" variant, or almost none for "clear";
//  * a specular rim light that depends on the edge normal vs. a light direction (lit side + weaker far side);
//  * adaptive dimming: the brighter the wallpaper behind, the more it is dimmed so white text stays legible.
// The result is cached and only recomputed when the widget moves, the wallpaper changes, or (for glass text) the text changes.

/// <summary>Planar float RGB image, values 0..1.</summary>
sealed class Planes(int w, int h)
{
    public readonly int W = w, H = h;
    public readonly float[] R = new float[w * h], G = new float[w * h], B = new float[w * h];
}

/// <summary>A stored picture covering one area of the backdrop (one monitor, or a gallery background).</summary>
sealed class PaperSurface
{
    public Int32Rect Rect;    // covered area in backdrop pixels
    public int SW, SH;        // stored bitmap size
    public double Store = 1;  // stored pixels per backdrop pixel
    public uint[] Px = [];    // BGRA, opaque
}

/// <summary>Something widgets can be drawn over: the desktop wallpaper, or a snapshot's gallery background.</summary>
abstract class BackdropSource
{
    public int Version { get; protected set; }
    protected List<PaperSurface> Surfaces { get; set; } = new();

    /// <summary>Copies a rectangle of the backdrop. Samples are clamped into the surface under the rectangle's center,
    /// so blur margins near a screen edge extend the edge instead of picking up black.</summary>
    public Planes? Capture(int x, int y, int w, int h)
    {
        if (w <= 0 || h <= 0) return null;
        var s = Pick(x + w / 2, y + h / 2);
        if (s == null) return null;
        var o = new Planes(w, h);
        double k = s.Store;
        for (int j = 0; j < h; j++)
        {
            double sy = Math.Clamp((y + j + 0.5 - s.Rect.Y) * k - 0.5, 0, s.SH - 1);
            int y0 = (int)sy, y1 = Math.Min(y0 + 1, s.SH - 1);
            float fy = (float)(sy - y0);
            for (int i = 0; i < w; i++)
            {
                double sx = Math.Clamp((x + i + 0.5 - s.Rect.X) * k - 0.5, 0, s.SW - 1);
                int x0 = (int)sx, x1 = Math.Min(x0 + 1, s.SW - 1);
                float fx = (float)(sx - x0);
                uint a = s.Px[y0 * s.SW + x0], b = s.Px[y0 * s.SW + x1], c = s.Px[y1 * s.SW + x0], d = s.Px[y1 * s.SW + x1];
                int idx = j * w + i;
                o.R[idx] = Lerp2(a >> 16, b >> 16, c >> 16, d >> 16, fx, fy);
                o.G[idx] = Lerp2(a >> 8, b >> 8, c >> 8, d >> 8, fx, fy);
                o.B[idx] = Lerp2(a, b, c, d, fx, fy);
            }
        }
        return o;
    }

    static float Lerp2(uint a, uint b, uint c, uint d, float fx, float fy)
    {
        float top = (a & 255) + ((b & 255) - (float)(a & 255)) * fx;
        float bot = (c & 255) + ((d & 255) - (float)(c & 255)) * fx;
        return (top + (bot - top) * fy) / 255f;
    }

    PaperSurface? Pick(int cx, int cy)
    {
        PaperSurface? best = null;
        double bestD = double.MaxValue;
        foreach (var s in Surfaces)
        {
            double dx = Math.Max(0, Math.Max(s.Rect.X - cx, cx - (s.Rect.X + s.Rect.Width)));
            double dy = Math.Max(0, Math.Max(s.Rect.Y - cy, cy - (s.Rect.Y + s.Rect.Height)));
            double d = dx * dx + dy * dy;
            if (d < bestD) { bestD = d; best = s; }
        }
        return best;
    }

    protected static uint[] Pixels(BitmapSource bmp, out int w, out int h)
    {
        if (bmp.Format != PixelFormats.Bgra32 && bmp.Format != PixelFormats.Pbgra32)
            bmp = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        w = bmp.PixelWidth;
        h = bmp.PixelHeight;
        var px = new uint[w * h];
        bmp.CopyPixels(px, w * 4, 0);
        return px;
    }
}

/// <summary>A fixed image as the backdrop (used by --snapshot galleries).</summary>
sealed class ImageBackdrop : BackdropSource
{
    public ImageBackdrop(BitmapSource bmp)
    {
        var px = Pixels(bmp, out int w, out int h);
        Surfaces = [new PaperSurface { Rect = new Int32Rect(0, 0, w, h), SW = w, SH = h, Px = px }];
        Version = 1;
    }
}

/// <summary>The real desktop wallpaper of every monitor, kept up to date when it changes.</summary>
sealed class WallpaperBackdrop : BackdropSource
{
    static WallpaperBackdrop? instance;
    public static WallpaperBackdrop Instance => instance ??= new WallpaperBackdrop();
    /// <summary>Raised (on the UI thread) after the wallpaper or monitor layout changed.</summary>
    public static event Action? Changed;

    string signature = "";
    readonly DispatcherTimer poll;

    WallpaperBackdrop()
    {
        Refresh(force: true);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General) Later();
        };
        SystemEvents.DisplaySettingsChanged += (_, _) => Later();
        // Slideshows and Spotlight don't always announce themselves; a cheap check catches them.
        poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        poll.Tick += (_, _) => { if (Refresh(force: false)) Changed?.Invoke(); };
        poll.Start();
    }

    void Later() => Application.Current?.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
    {
        if (Refresh(force: true)) Changed?.Invoke();
    });

    sealed record Monitor(Int32Rect Rect, string? Path, int Position, uint Background);

    /// <summary>Re-reads the wallpaper; returns true if it changed.</summary>
    bool Refresh(bool force)
    {
        List<Monitor> mons;
        try { mons = ReadMonitors(); }
        catch (Exception ex) { Log.Error(ex, "reading wallpaper"); mons = new(); }

        var sig = string.Join("|", mons.Select(m => $"{m.Rect.X},{m.Rect.Y},{m.Rect.Width},{m.Rect.Height},{m.Path},{m.Position},{m.Background},{Stamp(m.Path)}"));
        if (!force && sig == signature) return false;
        if (sig == signature && Surfaces.Count > 0) return false;
        signature = sig;

        var all = mons.Count > 0 ? mons : [new Monitor(new Int32Rect(0, 0, 1920, 1080), null, 4, 0x2D1F1A)];
        int ux = all.Min(m => m.Rect.X), uy = all.Min(m => m.Rect.Y);
        var union = new Int32Rect(ux, uy, all.Max(m => m.Rect.X + m.Rect.Width) - ux, all.Max(m => m.Rect.Y + m.Rect.Height) - uy);
        var list = new List<PaperSurface>();
        var cache = new Dictionary<string, BitmapSource?>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in all)
        {
            try { list.Add(RenderMonitor(m, union, cache)); }
            catch (Exception ex) { Log.Error(ex, "drawing wallpaper for " + m.Path); }
        }
        Surfaces = list;
        Version++;
        return true;
    }

    static string Stamp(string? path)
    {
        try { return path != null && File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks.ToString() : ""; }
        catch { return ""; }
    }

    static PaperSurface RenderMonitor(Monitor m, Int32Rect union, Dictionary<string, BitmapSource?> cache)
    {
        // Store at most ~1920 px on the long side: the glass blurs anyway, and it keeps memory small on 4K screens.
        double store = Math.Min(1, 1920.0 / Math.Max(1, Math.Max(m.Rect.Width, m.Rect.Height)));
        int sw = Math.Max(1, (int)Math.Round(m.Rect.Width * store)), sh = Math.Max(1, (int)Math.Round(m.Rect.Height * store));

        var bg = Color.FromRgb((byte)(m.Background & 255), (byte)((m.Background >> 8) & 255), (byte)((m.Background >> 16) & 255));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(bg), null, new Rect(0, 0, sw, sh));
            if (m.Path != null && Load(m.Path, cache) is BitmapSource img)
            {
                dc.PushTransform(new ScaleTransform(store, store));
                double iw = img.PixelWidth, ih = img.PixelHeight, mw = m.Rect.Width, mh = m.Rect.Height;
                switch (m.Position)
                {
                    case 0: // center
                        dc.DrawImage(img, new Rect((mw - iw) / 2, (mh - ih) / 2, iw, ih));
                        break;
                    case 1: // tile
                        var brush = new ImageBrush(img) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, iw, ih), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
                        dc.DrawRectangle(brush, null, new Rect(0, 0, mw, mh));
                        break;
                    case 2: // stretch
                        dc.DrawImage(img, new Rect(0, 0, mw, mh));
                        break;
                    case 3: // fit
                        { double k = Math.Min(mw / iw, mh / ih); dc.DrawImage(img, new Rect((mw - iw * k) / 2, (mh - ih * k) / 2, iw * k, ih * k)); }
                        break;
                    case 5: // span: one picture filled across the bounding box of all monitors
                        {
                            double k = Math.Max(union.Width / iw, union.Height / ih);
                            double ox = union.X + (union.Width - iw * k) / 2 - m.Rect.X, oy = union.Y + (union.Height - ih * k) / 2 - m.Rect.Y;
                            dc.DrawImage(img, new Rect(ox, oy, iw * k, ih * k));
                        }
                        break;
                    default: // fill
                        { double k = Math.Max(mw / iw, mh / ih); dc.DrawImage(img, new Rect((mw - iw * k) / 2, (mh - ih * k) / 2, iw * k, ih * k)); }
                        break;
                }
                dc.Pop();
            }
        }
        var rtb = new RenderTargetBitmap(sw, sh, 96, 96, PixelFormats.Pbgra32);
        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
        rtb.Render(dv);
        return new PaperSurface { Rect = m.Rect, SW = sw, SH = sh, Store = store, Px = Pixels(rtb, out _, out _) };
    }

    static BitmapSource? Load(string path, Dictionary<string, BitmapSource?> cache)
    {
        if (cache.TryGetValue(path, out var hit)) return hit;
        BitmapSource? bmp = null;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            bmp = dec.Frames[0];
            bmp.Freeze();
        }
        catch (Exception ex) { Log.Error($"could not read wallpaper \"{path}\": {ex.Message}"); }
        cache[path] = bmp;
        return bmp;
    }

    static List<Monitor> ReadMonitors()
    {
        var list = new List<Monitor>();
        try
        {
            var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
            try
            {
                uint bgc = dw.GetBackgroundColor();
                int pos = (int)dw.GetPosition();
                uint n = dw.GetMonitorDevicePathCount();
                for (uint i = 0; i < n; i++)
                {
                    try
                    {
                        var id = dw.GetMonitorDevicePathAt(i);
                        var r = dw.GetMonitorRECT(id);
                        if (r.Right <= r.Left || r.Bottom <= r.Top) continue;
                        string? path = null;
                        try { path = dw.GetWallpaper(id); } catch { }
                        list.Add(new Monitor(new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), Usable(path), pos, bgc));
                    }
                    catch { /* monitor not attached */ }
                }
            }
            finally { Marshal.ReleaseComObject(dw); }
        }
        catch (Exception ex) { Log.Error(ex, "IDesktopWallpaper"); }

        if (list.Count == 0)
        {
            // Fallback: one wallpaper stretched per the registry style, primary screen only.
            var sb = new System.Text.StringBuilder(520);
            SystemParametersInfo(0x0073 /* SPI_GETDESKWALLPAPER */, (uint)sb.Capacity, sb, 0);
            var b = System.Windows.Forms.Screen.PrimaryScreen?.Bounds ?? new System.Drawing.Rectangle(0, 0, 1920, 1080);
            list.Add(new Monitor(new Int32Rect(b.X, b.Y, b.Width, b.Height), Usable(sb.ToString()), 4, 0));
        }

        // Windows Spotlight / slideshow sometimes report no file: the shell keeps the current picture here.
        var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        for (int i = 0; i < list.Count; i++)
            if (list[i].Path == null && File.Exists(transcoded)) list[i] = list[i] with { Path = transcoded };
        return list;
    }

    /// <summary>The wallpaper of the main monitor as an image (used as the --snapshot gallery background).</summary>
    public BitmapSource? PrimaryImage()
    {
        var s = Surfaces.FirstOrDefault(m => m.Rect.X <= 0 && m.Rect.Y <= 0 && m.Rect.X + m.Rect.Width > 0 && m.Rect.Y + m.Rect.Height > 0) ?? Surfaces.FirstOrDefault();
        if (s == null) return null;
        var bmp = BitmapSource.Create(s.SW, s.SH, 96, 96, PixelFormats.Pbgra32, null, s.Px, s.SW * 4);
        bmp.Freeze();
        return bmp;
    }

    static string? Usable(string? p) => !string.IsNullOrWhiteSpace(p) && File.Exists(p) ? p : null;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfo(uint action, uint param, System.Text.StringBuilder vparam, uint winIni);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint monitorIndex);
        uint GetMonitorDevicePathCount();
        RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
        void SetBackgroundColor(uint color);
        uint GetBackgroundColor();
        void SetPosition(uint position);
        uint GetPosition();
    }
}

/// <summary>Where one widget sits on a backdrop: its top-left in backdrop pixels and its pixels per DIP.</summary>
sealed class Backdrop(BackdropSource source, int x, int y, double scale)
{
    public BackdropSource Source { get; } = source;
    public int X { get; } = x;
    public int Y { get; } = y;
    public double Scale { get; } = scale;
    public int SourceVersion { get; } = source.Version;
}

/// <summary>How a piece of glass looks. Values come from the element, else the theme's glass* variables.</summary>
sealed class GlassStyle
{
    public bool Clear, Light;
    public double Edge, Blur, Saturation, Lift, Dim, Adaptive, Refraction, Bezel, Highlight, LightAngle, Dispersion, TintAmount, Paper, Opacity;
    public Color Tint = Colors.White;

    public static GlassStyle From(Props p, bool text, double size)
    {
        bool clear = Str(p, "variant", "glassVariant", "regular").Equals("clear", StringComparison.OrdinalIgnoreCase);
        bool light = Str(p, "mode", "glassMode", "dark").Equals("light", StringComparison.OrdinalIgnoreCase);
        var g = new GlassStyle { Clear = clear, Light = light };
        if (text)
        {
            // Glass lettering, like a lock-screen clock: frosted white, crisp rim, short bezel.
            g.Blur = Num(p, "blur", "glassTextBlur", clear ? 2 : 6);
            g.Saturation = Num(p, "saturation", "glassSaturation", 1.4);
            g.Lift = Num(p, "lift", "glassTextLift", clear ? 0.10 : 0.30);
            g.Dim = Num(p, "dim", "glassTextDim", 0);
            g.Adaptive = Num(p, "adaptive", "glassAdaptive", 0.3);
            g.Bezel = Num(p, "bezel", "glassTextBezel", Math.Max(2, size * 0.07));
            g.Refraction = Num(p, "refraction", "glassTextRefraction", Math.Max(2, size * 0.09));
            g.Highlight = Num(p, "highlight", "glassHighlight", 1);
        }
        else
        {
            g.Blur = Num(p, "blur", "glassBlur", clear ? 2.5 : 14);
            g.Saturation = Num(p, "saturation", "glassSaturation", clear ? 1.15 : 1.6);
            g.Lift = Num(p, "lift", "glassLift", light ? (clear ? 0.30 : 0.52) : (clear ? 0.02 : 0.08));
            g.Dim = Num(p, "dim", "glassDim", light ? 0 : (clear ? 0.22 : 0.04));
            g.Adaptive = Num(p, "adaptive", "glassAdaptive", 1);
            g.Bezel = Num(p, "bezel", "glassBezel", 22);
            g.Refraction = Num(p, "refraction", "glassRefraction", 16);
            g.Highlight = Num(p, "highlight", "glassHighlight", 1);
        }
        g.LightAngle = Num(p, "lightAngle", "glassLightAngle", -125);
        g.Dispersion = Num(p, "dispersion", "glassDispersion", 0.08);
        g.Edge = Num(p, "edge", "glassEdge", light ? 0.16 : 0.06);
        g.Opacity = Math.Clamp(Num(p, "opacity", "glassOpacity", 1), 0, 1);
        var tint = p.GetColor("tint") ?? (p.Theme(text ? "glassTextTint" : "glassTint", "") is { Length: > 0 } t && Palette.TryParse(t, out var tc) ? tc : (Color?)null);
        if (tint is Color c) { g.Tint = Color.FromRgb(c.R, c.G, c.B); g.TintAmount = Num(p, "tintAmount", "glassTintAmount", c.A / 255.0 * 0.5); g.Paper = Math.Clamp(p.Num("paper", 0), 0, 1); }
        return g;
    }

    static string Str(Props p, string key, string themeKey, string def) => p.Str(key) ?? p.Theme(themeKey, def);

    static double Num(Props p, string key, string themeKey, double def)
    {
        if (p.Has(key)) return p.Num(key, def);
        var s = p.Theme(themeKey, "");
        if (s.Length == 0) return def;
        try { return Expr.Eval(s); } catch { return def; }
    }
}

/// <summary>The image processing behind both glass shapes.</summary>
static class GlassMath
{
    const double N = 1.5; // refractive index of glass

    /// <summary>Displacement (0..1, normalized) by position across the bezel, t = 0 at the edge → 1 where the flat top starts.
    /// The surface is a squircle y = (1 - (1-t)^4)^(1/4); a vertical ray refracts by Snell's law at the local slope.</summary>
    static readonly float[] Table = BuildTable();

    static float[] BuildTable()
    {
        const int n = 256;
        var t = new float[n + 1];
        double max = 0;
        var raw = new double[n + 1];
        for (int i = 0; i <= n; i++)
        {
            double x = Math.Clamp(i / (double)n, 0.002, 1);
            double u = 1 - x;
            double slope = Math.Pow(u, 3) * Math.Pow(Math.Max(1e-9, 1 - Math.Pow(u, 4)), -0.75);
            // Blend in a circular profile so the lens reaches further in than a pure squircle would.
            double circ = u / Math.Sqrt(Math.Max(1e-9, 1 - u * u));
            slope = 0.55 * slope + 0.45 * circ;
            double th = Math.Atan(slope), th2 = Math.Asin(Math.Sin(th) / N);
            raw[i] = Math.Tan(th - th2);
            max = Math.Max(max, raw[i]);
        }
        for (int i = 0; i <= n; i++) t[i] = (float)(raw[i] / max);
        return t;
    }

    public static float Lens(double t) => t >= 1 ? 0 : Table[(int)(Math.Clamp(t, 0, 1) * 256)];

    /// <summary>Gaussian-like blur from three box blurs, in place.</summary>
    public static void Blur(Planes p, double sigma)
    {
        if (sigma < 0.4) return;
        foreach (var r in BoxRadii(sigma))
            foreach (var ch in new[] { p.R, p.G, p.B })
            {
                BoxH(ch, p.W, p.H, r);
                BoxV(ch, p.W, p.H, r);
            }
    }

    static IEnumerable<int> BoxRadii(double sigma)
    {
        // Sizes for three passes approximating a Gaussian of the given sigma.
        double wIdeal = Math.Sqrt(12 * sigma * sigma / 3 + 1);
        int wl = (int)Math.Floor(wIdeal); if (wl % 2 == 0) wl--;
        int wu = wl + 2;
        double mIdeal = (12 * sigma * sigma - 3 * wl * wl - 12 * wl - 9) / (-4.0 * wl - 4);
        int m = (int)Math.Round(mIdeal);
        for (int i = 0; i < 3; i++) yield return ((i < m ? wl : wu) - 1) / 2;
    }

    static void BoxH(float[] a, int w, int h, int r)
    {
        if (r < 1) return;
        var line = new float[w];
        float inv = 1f / (2 * r + 1);
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            float acc = a[o] * (r + 1);
            for (int i = 1; i <= r; i++) acc += a[o + Math.Min(i, w - 1)];
            for (int x = 0; x < w; x++)
            {
                line[x] = acc * inv;
                acc += a[o + Math.Min(x + r + 1, w - 1)] - a[o + Math.Max(x - r, 0)];
            }
            Array.Copy(line, 0, a, o, w);
        }
    }

    static void BoxV(float[] a, int w, int h, int r)
    {
        if (r < 1) return;
        var col = new float[h];
        float inv = 1f / (2 * r + 1);
        for (int x = 0; x < w; x++)
        {
            float acc = a[x] * (r + 1);
            for (int i = 1; i <= r; i++) acc += a[Math.Min(i, h - 1) * w + x];
            for (int y = 0; y < h; y++)
            {
                col[y] = acc * inv;
                acc += a[Math.Min(y + r + 1, h - 1) * w + x] - a[Math.Max(y - r, 0) * w + x];
            }
            for (int y = 0; y < h; y++) a[y * w + x] = col[y];
        }
    }

    public static void Saturate(Planes p, double s)
    {
        if (Math.Abs(s - 1) < 0.01) return;
        float k = (float)s;
        for (int i = 0; i < p.R.Length; i++)
        {
            float l = 0.2126f * p.R[i] + 0.7152f * p.G[i] + 0.0722f * p.B[i];
            p.R[i] = Math.Clamp(l + (p.R[i] - l) * k, 0, 1);
            p.G[i] = Math.Clamp(l + (p.G[i] - l) * k, 0, 1);
            p.B[i] = Math.Clamp(l + (p.B[i] - l) * k, 0, 1);
        }
    }

    public static float Sample(float[] ch, int w, int h, double x, double y)
    {
        x = Math.Clamp(x, 0, w - 1.001);
        y = Math.Clamp(y, 0, h - 1.001);
        int x0 = (int)x, y0 = (int)y;
        float fx = (float)(x - x0), fy = (float)(y - y0);
        int i = y0 * w + x0;
        float top = ch[i] + (ch[i + 1] - ch[i]) * fx;
        float bot = ch[i + w] + (ch[i + w + 1] - ch[i + w]) * fx;
        return top + (bot - top) * fy;
    }

    /// <summary>
    /// Composes glass for a shape described per pixel by: coverage (0..1), distance inside the edge (px)
    /// and the outward edge normal. <paramref name="src"/> is the processed backdrop with a margin of <paramref name="m"/> px.
    /// Writes premultiplied BGRA into <paramref name="dst"/>.
    /// </summary>
    public static void Compose(GlassStyle g, Planes src, int m, int w, int h, float[] cover, float[] dist, float[] nx, float[] ny,
        double scale, uint[] dst)
    {
        double bezel = Math.Max(1, g.Bezel * scale), refr = g.Refraction * scale;
        double la = g.LightAngle * Math.PI / 180, lx = Math.Cos(la), ly = Math.Sin(la);

        // Mean brightness of what's behind decides the adaptive dimming (Apple: tint and dynamic range shift to stay legible).
        double sum = 0; int cnt = 0;
        for (int j = 0; j < h; j += 3)
            for (int i = 0; i < w; i += 3)
            {
                if (cover[j * w + i] < 0.5f) continue;
                int k = (j + m) * src.W + i + m;
                sum += 0.2126 * src.R[k] + 0.7152 * src.G[k] + 0.0722 * src.B[k];
                cnt++;
            }
        double lum = cnt > 0 ? sum / cnt : 0.3;
        double liftD = g.Lift, dim;
        if (g.Light)
        {
            // light glass sits behind dark text: brighten more over dark wallpapers instead of dimming
            liftD = Math.Clamp(g.Lift + g.Adaptive * Math.Max(0, 0.55 - lum) * 0.75, 0, 0.9);
            dim = g.Dim;
        }
        else
        {
            lum = lum + (1 - lum) * g.Lift;
            dim = Math.Clamp(g.Dim + g.Adaptive * Math.Max(0, lum - 0.42) * 1.05, 0, 0.6);
        }
        float keep = (float)(1 - dim), lift = (float)liftD, tintA = (float)g.TintAmount, paper = (float)g.Paper;
        float edge = (float)g.Edge;
        float tr = g.Tint.R / 255f, tg = g.Tint.G / 255f, tb = g.Tint.B / 255f;
        double disp = g.Dispersion;
        float hl = (float)g.Highlight, opacity = (float)g.Opacity;

        for (int j = 0; j < h; j++)
        {
            for (int i = 0; i < w; i++)
            {
                int idx = j * w + i;
                float a = cover[idx] * opacity;
                if (a <= 0.002f) { dst[idx] = 0; continue; }
                double d = dist[idx], t = d / bezel;
                double lens = Lens(t) * refr;
                double sx = i + m + 0.0, sy = j + m + 0.0;
                float r, gr, b;
                if (lens > 0.01)
                {
                    // Sample inward (convex glass converges rays); a hint of dispersion splits the channels.
                    double dx = -nx[idx] * lens, dy = -ny[idx] * lens;
                    r = Sample(src.R, src.W, src.H, sx + dx * (1 + disp), sy + dy * (1 + disp));
                    gr = Sample(src.G, src.W, src.H, sx + dx, sy + dy);
                    b = Sample(src.B, src.W, src.H, sx + dx * (1 - disp), sy + dy * (1 - disp));
                }
                else
                {
                    int k = (j + m) * src.W + i + m;
                    r = src.R[k]; gr = src.G[k]; b = src.B[k];
                }

                // frost: wash toward white, colored tint, adaptive dim
                r += (1 - r) * lift; gr += (1 - gr) * lift; b += (1 - b) * lift;
                if (tintA > 0)
                {
                    // Tinted glass follows the brightness behind it; "paper" holds its own color, so text on it stays readable.
                    float l = Lum(r, gr, b) * 1.6f, s = l + (1 - l) * paper;
                    r += (tr * s - r) * tintA; gr += (tg * s - gr) * tintA; b += (tb * s - b) * tintA;
                }
                r *= keep; gr *= keep; b *= keep;

                // specular rim: bright on the side facing the light, a softer reflection on the opposite side,
                // and a faint even outline so the edge reads on any wallpaper.
                double dp = d / scale; // in DIPs
                double near = Math.Exp(-dp / 0.9), wide = Math.Exp(-dp / Math.Max(1, g.Bezel * 0.32));
                double k1 = nx[idx] * lx + ny[idx] * ly;
                double lit = Math.Pow(Math.Max(0, k1), 1.6), far = Math.Pow(Math.Max(0, -k1), 1.6);
                float spec = (float)(hl * ((0.62 * near + 0.30 * wide) * lit + (0.38 * near + 0.12 * wide) * far + 0.20 * near));
                if (spec > 0)
                {
                    spec = Math.Min(spec, 0.92f);
                    r += (1 - r) * spec; gr += (1 - gr) * spec; b += (1 - b) * spec;
                }
                // a hairline of shade at the very edge defines the silhouette on bright backgrounds
                if (edge > 0 && dp < 1.5) { float e = edge * (float)Math.Exp(-dp / 0.6) * (1 - spec); r *= 1 - e; gr *= 1 - e; b *= 1 - e; }
                // slight shading inside the bezel on the side away from the light gives the slab thickness
                if (t < 1) { float shade = (float)(0.10 * (1 - t) * (1 - t) * far); r *= 1 - shade; gr *= 1 - shade; b *= 1 - shade; }


                dst[idx] = Pack(r, gr, b, a);
            }
        }
    }

    static float Lum(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

    public static uint Pack(float r, float g, float b, float a)
    {
        a = Math.Clamp(a, 0, 1);
        uint A = (uint)(a * 255 + 0.5f);
        uint R = (uint)(Math.Clamp(r, 0, 1) * a * 255 + 0.5f), G = (uint)(Math.Clamp(g, 0, 1) * a * 255 + 0.5f), B = (uint)(Math.Clamp(b, 0, 1) * a * 255 + 0.5f);
        return (A << 24) | (R << 16) | (G << 8) | B;
    }

    public static BitmapSource ToBitmap(uint[] px, int w, int h, double scale)
    {
        var bmp = BitmapSource.Create(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Backdrop for a pixel rectangle, with a margin, already frosted (blur + saturation).</summary>
    public static Planes? Backdrop(Backdrop bd, int x, int y, int w, int h, int m, GlassStyle g)
    {
        var p = bd.Source.Capture(bd.X + x - m, bd.Y + y - m, w + 2 * m, h + 2 * m);
        if (p == null) return null;
        Blur(p, g.Blur * bd.Scale / 2.0);
        Saturate(p, g.Saturation);
        return p;
    }

    public static int Margin(GlassStyle g, double scale) => (int)Math.Ceiling((g.Refraction * (1 + g.Dispersion) + g.Blur) * scale) + 2;
}

/// <summary>A rounded rectangle of glass (a widget's background).</summary>
sealed class GlassPanel(GlassStyle style, double radius)
{
    public GlassStyle Style { get; } = style;
    public double Radius { get; } = radius;

    Backdrop? cachedFor;
    double cachedW, cachedH;
    BitmapSource? image;
    // geometry depends only on size and scale
    int gw, gh; double gScale;
    float[] cover = [], dist = [], nx = [], ny = [];

    /// <summary>The finished glass in pixels (premultiplied), kept for glass elements drawn on top of it.</summary>
    public uint[]? Pixels { get; private set; }
    public int PixelW => gw;
    public int PixelH => gh;

    public void Render(DrawingContext dc, double w, double h, Backdrop? bd)
    {
        if (bd == null) { Fallback(dc, w, h); return; }
        if (image == null || !ReferenceEquals(cachedFor, bd) || cachedW != w || cachedH != h)
        {
            try { image = Build(w, h, bd); }
            catch (Exception ex) { Log.Error(ex, "glass"); image = null; }
            cachedFor = bd; cachedW = w; cachedH = h;
        }
        if (image != null) dc.DrawImage(image, new Rect(0, 0, w, h));
        else Fallback(dc, w, h);
    }

    BitmapSource? Build(double w, double h, Backdrop bd)
    {
        double s = bd.Scale;
        int pw = Math.Max(1, (int)Math.Round(w * s)), ph = Math.Max(1, (int)Math.Round(h * s));
        if (pw != gw || ph != gh || s != gScale) Geometry(pw, ph, s);
        int m = GlassMath.Margin(Style, s);
        var src = GlassMath.Backdrop(bd, 0, 0, pw, ph, m, Style);
        if (src == null) return null;
        var px = new uint[pw * ph];
        GlassMath.Compose(Style, src, m, pw, ph, cover, dist, nx, ny, s, px);
        Pixels = px;
        return GlassMath.ToBitmap(px, pw, ph, s);
    }

    void Geometry(int pw, int ph, double s)
    {
        gw = pw; gh = ph; gScale = s;
        int n = pw * ph;
        cover = new float[n]; dist = new float[n]; nx = new float[n]; ny = new float[n];
        double hx = pw / 2.0, hy = ph / 2.0, r = Math.Min(Radius * s, Math.Min(hx, hy));
        for (int j = 0; j < ph; j++)
            for (int i = 0; i < pw; i++)
            {
                // signed distance to a rounded box, with the outward normal
                double px = i + 0.5 - hx, py = j + 0.5 - hy;
                double qx = Math.Abs(px) - (hx - r), qy = Math.Abs(py) - (hy - r);
                double sd, ux, uy;
                if (qx > 0 && qy > 0)
                {
                    double len = Math.Sqrt(qx * qx + qy * qy);
                    sd = len - r; ux = qx / len; uy = qy / len;
                }
                else if (qx > qy) { sd = qx - r; ux = 1; uy = 0; }
                else { sd = qy - r; ux = 0; uy = 1; }
                int k = j * pw + i;
                dist[k] = (float)Math.Max(0, -sd);
                cover[k] = (float)Math.Clamp(0.5 - sd, 0, 1);
                nx[k] = (float)(px < 0 ? -ux : ux);
                ny[k] = (float)(py < 0 ? -uy : uy);
            }
    }

    void Fallback(DrawingContext dc, double w, double h)
    {
        // No backdrop available: a plain frosted panel with a lit rim.
        var fill = new LinearGradientBrush(Color.FromArgb(0x48, 255, 255, 255), Color.FromArgb(0x1C, 255, 255, 255), 90);
        var rim = new LinearGradientBrush(
            new GradientStopCollection { new(Color.FromArgb(0xB0, 255, 255, 255), 0), new(Color.FromArgb(0x20, 255, 255, 255), 0.5), new(Color.FromArgb(0x60, 255, 255, 255), 1) },
            new Point(0, 0), new Point(1, 1));
        dc.DrawRoundedRectangle(fill, new Pen(rim, 1.2), new Rect(0.6, 0.6, w - 1.2, h - 1.2), Radius, Radius);
    }
}

/// <summary>Any shape made of glass, given as a geometry (used for glass text).</summary>
sealed class GlassShape(GlassStyle style)
{
    public GlassStyle Style { get; } = style;
    object? cacheKey;
    BitmapSource? image;
    Rect imageRect;

    /// <param name="key">Anything that changes when the shape changes (e.g. the text).</param>
    /// <param name="under">Glass panel already drawn behind this shape, if any; the shape refracts it too.</param>
    public void Render(DrawingContext dc, Geometry geo, object key, Backdrop? bd, GlassPanel? under, Brush fallback)
    {
        if (bd == null) { dc.DrawGeometry(fallback, null, geo); return; }
        var k = (key, bd);
        if (image == null || !Equals(cacheKey, k))
        {
            try { (image, imageRect) = Build(geo, bd, under); }
            catch (Exception ex) { Log.Error(ex, "glass text"); image = null; }
            cacheKey = k;
        }
        if (image != null) dc.DrawImage(image, imageRect);
        else dc.DrawGeometry(fallback, null, geo);
    }

    (BitmapSource?, Rect) Build(Geometry geo, Backdrop bd, GlassPanel? under)
    {
        double s = bd.Scale;
        var b = geo.Bounds;
        if (b.IsEmpty) return (null, Rect.Empty);
        // room for the soft shadow below the letters
        double pad = 3 + Style.Bezel * 0.3;
        var area = new Rect(Math.Floor(b.X - pad), Math.Floor(b.Y - pad), Math.Ceiling(b.Width + 2 * pad) + 1, Math.Ceiling(b.Height + 2 * pad + 2) + 1);
        int pw = Math.Max(1, (int)Math.Round(area.Width * s)), ph = Math.Max(1, (int)Math.Round(area.Height * s));
        int ox = (int)Math.Round(area.X * s), oy = (int)Math.Round(area.Y * s);

        // 1) coverage mask of the shape
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(s, s));
            dc.PushTransform(new TranslateTransform(-area.X, -area.Y));
            dc.DrawGeometry(Brushes.White, null, geo);
        }
        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var mpx = new uint[pw * ph];
        rtb.CopyPixels(mpx, pw * 4, 0);
        int n = pw * ph;
        var cover = new float[n];
        for (int i = 0; i < n; i++) cover[i] = (mpx[i] >> 24) / 255f;

        // 2) distance inside the edge (chamfer transform), smoothed, and its gradient as the edge normal
        var dist = Chamfer(cover, pw, ph);
        var tmp = new Planes(pw, ph);
        Array.Copy(dist, tmp.R, n);
        GlassMath.Blur(tmp, 0.8 * s);
        var nx = new float[n]; var ny = new float[n];
        for (int j = 0; j < ph; j++)
            for (int i = 0; i < pw; i++)
            {
                int k = j * pw + i;
                float gx = tmp.R[j * pw + Math.Min(i + 1, pw - 1)] - tmp.R[j * pw + Math.Max(i - 1, 0)];
                float gy = tmp.R[Math.Min(j + 1, ph - 1) * pw + i] - tmp.R[Math.Max(j - 1, 0) * pw + i];
                float len = MathF.Sqrt(gx * gx + gy * gy);
                // distance grows inward, so the outward normal points down the gradient
                if (len > 1e-4f) { nx[k] = -gx / len; ny[k] = -gy / len; }
                // partially covered edge pixels sit at the very rim
                if (cover[k] < 1) dist[k] = cover[k] * 0.5f;
            }

        // 3) what's behind: the wallpaper, with any glass panel under it composited on top
        int m = GlassMath.Margin(Style, s);
        var src = bd.Source.Capture(bd.X + ox - m, bd.Y + oy - m, pw + 2 * m, ph + 2 * m);
        if (src == null) return (null, Rect.Empty);
        if (under?.Pixels is uint[] up)
        {
            for (int j = 0; j < src.H; j++)
                for (int i = 0; i < src.W; i++)
                {
                    int ux = ox - m + i, uy = oy - m + j;
                    if (ux < 0 || uy < 0 || ux >= under.PixelW || uy >= under.PixelH) continue;
                    uint p = up[uy * under.PixelW + ux];
                    float a = (p >> 24) / 255f;
                    if (a <= 0) continue;
                    int k = j * src.W + i;
                    src.R[k] = src.R[k] * (1 - a) + ((p >> 16) & 255) / 255f;
                    src.G[k] = src.G[k] * (1 - a) + ((p >> 8) & 255) / 255f;
                    src.B[k] = src.B[k] * (1 - a) + (p & 255) / 255f;
                }
        }
        GlassMath.Blur(src, Style.Blur * s / 2.0);
        GlassMath.Saturate(src, Style.Saturation);

        var px = new uint[n];
        GlassMath.Compose(Style, src, m, pw, ph, cover, dist, nx, ny, s, px);

        // 4) a soft shadow under the letters so they lift off bright wallpapers
        var sh = new Planes(pw, ph);
        int dy = (int)Math.Round(1.5 * s);
        for (int j = 0; j < ph; j++)
            for (int i = 0; i < pw; i++)
                sh.R[j * pw + i] = j - dy >= 0 ? cover[(j - dy) * pw + i] : 0;
        GlassMath.Blur(sh, 2.2 * s);
        for (int k = 0; k < n; k++)
        {
            float sa = sh.R[k] * 0.30f, ga = (px[k] >> 24) / 255f;
            if (sa <= 0.003f) continue;
            float outA = ga + sa * (1 - ga);
            uint A = (uint)(outA * 255 + 0.5f);
            px[k] = (A << 24) | (px[k] & 0x00FFFFFF); // shadow is black: color channels (premultiplied) unchanged
        }
        return (GlassMath.ToBitmap(px, pw, ph, s), new Rect(ox / s, oy / s, pw / s, ph / s));
    }

    /// <summary>Approximate Euclidean distance (px) from each inside pixel to the nearest outside pixel.</summary>
    static float[] Chamfer(float[] cover, int w, int h)
    {
        const float a = 1f, b = 1.4142f, inf = 1e6f;
        var d = new float[w * h];
        for (int i = 0; i < d.Length; i++) d[i] = cover[i] >= 0.5f ? inf : 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x;
                if (d[k] == 0) continue;
                float v = d[k];
                if (x > 0) v = Math.Min(v, d[k - 1] + a);
                if (y > 0)
                {
                    v = Math.Min(v, d[k - w] + a);
                    if (x > 0) v = Math.Min(v, d[k - w - 1] + b);
                    if (x < w - 1) v = Math.Min(v, d[k - w + 1] + b);
                }
                else v = Math.Min(v, 1);
                if (x == 0) v = Math.Min(v, 1);
                d[k] = v;
            }
        for (int y = h - 1; y >= 0; y--)
            for (int x = w - 1; x >= 0; x--)
            {
                int k = y * w + x;
                if (d[k] == 0) continue;
                float v = d[k];
                if (x < w - 1) v = Math.Min(v, d[k + 1] + a); else v = Math.Min(v, 1);
                if (y < h - 1)
                {
                    v = Math.Min(v, d[k + w] + a);
                    if (x < w - 1) v = Math.Min(v, d[k + w + 1] + b);
                    if (x > 0) v = Math.Min(v, d[k + w - 1] + b);
                }
                else v = Math.Min(v, 1);
                d[k] = v;
            }
        for (int i = 0; i < d.Length; i++) if (d[i] > 0) d[i] -= 0.5f;
        return d;
    }
}
