using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perch;

/// <summary>
/// The one color every widget, menu and window uses. Everything colored is derived from it here, so nothing can drift apart:
/// $accent (strong), $accent2 (its soft shade, for the second of a pair), $onAccent (icons and text on top of it).
/// </summary>
static class Accent
{
    public const string Default = "#64D2FF", Wallpaper = "wallpaper", FromTheme = "theme";

    public static readonly (string Name, string Hex)[] Presets =
    [
        ("Ice", Default), ("Blue", "#4C8DFF"), ("Violet", "#9B8CFF"), ("Pink", "#FF7EB6"),
        ("Coral", "#FF7F6B"), ("Gold", "#F2B84B"), ("Mint", "#3DD9A4"), ("Gray", "#B4BCC8"),
    ];

    /// <summary>Terminal is drawn in a single color, so it keeps its own choice (green unless changed).</summary>
    public static bool IsMono(ThemeInfo? t) => t != null && (t.Id.Equals("Terminal", StringComparison.OrdinalIgnoreCase) || t.Vars.TryGetValue("monochrome", out var v) && Template.Truthy(v));

    /// <summary>A theme designed around a color, like Retro's orange: it starts with that one and remembers what is picked for it.</summary>
    public static bool HasOwn(ThemeInfo? t) => IsMono(t) || t != null && t.Vars.TryGetValue("ownColor", out var v) && v.Length > 0;

    /// <summary>What that color is called.</summary>
    public static string OwnName(ThemeInfo t) => t.Vars.TryGetValue("ownColor", out var v) && v.Length > 0 ? v : t.Name + " green";

    /// <summary>Dark text on something bright.</summary>
    public static bool IsLight(IReadOnlyDictionary<string, string> vars) =>
        vars.TryGetValue("glassMode", out var m) && m == "light" || vars.TryGetValue("light", out var v) && Template.Truthy(v);

    /// <summary>The color picked for a theme, before it is adjusted for light or dark glass.</summary>
    public static Color Resolve(string? choice, ThemeInfo? t, IReadOnlyDictionary<string, string> vars)
    {
        if (HasOwn(t) && (choice == null || choice == FromTheme)) return Theirs(vars);
        if (choice == Wallpaper) return FromPaper();
        if (choice == FromTheme) return Theirs(vars);
        return Palette.TryParse(choice ?? Default, out var c) ? Color.FromRgb(c.R, c.G, c.B) : (Color)ColorConverter.ConvertFromString(Default);
    }

    static Color Theirs(IReadOnlyDictionary<string, string> vars) =>
        vars.TryGetValue("accent", out var s) && Palette.TryParse(s, out var c) ? c : (Color)ColorConverter.ConvertFromString(Default);

    /// <summary>Overwrites the color variables of a theme with ones made from the chosen color.</summary>
    public static void Apply(Dictionary<string, string> vars, ThemeInfo? t, string? choice)
    {
        var picked = Resolve(choice, t, vars);
        bool light = IsLight(vars);
        double page = light && vars.TryGetValue("panel", out var ps) && Palette.TryParse(ps, out var pc) && pc.A > 200 ? Luminance(pc) : 1; // cream paper is a little darker than white
        if (IsMono(t))
        {
            var c = Readable(picked, light: false);
            int soft = 0x99; // quieter text, but never too faint to read
            while (soft < 240 && (Luminance(Mix(Colors.Black, c, soft / 255.0)) + 0.05) / 0.055 < 4.7) soft += 6;
            foreach (var (name, alpha) in new[] { ("text", 255), ("accent", 255), ("accent2", 150), ("dim", soft), ("faint", 0x26), ("fill", 0x1A), ("border", 0x44),
                         ("termText", 255), ("termDim", soft), ("termFaint", 0x26), ("termBorder", 0x44) })
                vars[name] = Hex(Color.FromArgb((byte)alpha, c.R, c.G, c.B));
            vars["onAccent"] = Hex(On(c));
            return;
        }
        var strong = Readable(picked, light, page);
        vars["accent"] = Hex(strong);
        vars["accent2"] = Hex(Mix(strong, Colors.White, light ? 0.42 : 0.55));
        vars["onAccent"] = Hex(On(strong));
        vars["spotify"] = vars["accent"]; // names used by 1.2 looks
        vars["onSpotify"] = vars["onAccent"];
    }

    /// <summary>Nudges a color until it stands out: darker for bright glass, lighter for dark glass and panels.</summary>
    public static Color Readable(Color c, bool light, double page = 1)
    {
        for (int i = 0; i < 40; i++)
        {
            double l = Luminance(c);
            if (light ? (page + 0.05) / (l + 0.05) >= 4.8 : (l + 0.05) / 0.06 >= 5) break;
            c = Mix(c, light ? Colors.Black : Colors.White, 0.06);
        }
        return c;
    }

    /// <summary>Dark or white, whichever reads better on top of a color.</summary>
    public static Color On(Color c) => Luminance(c) > 0.18 ? Color.FromRgb(0x0B, 0x0D, 0x12) : Colors.White;

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    static double Luminance(Color c)
    {
        static double Lin(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    public static string Hex(Color c) => c.A == 255 ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------------------------------------------------------------- hue

    public static Color FromHue(double hue, double sat = 0.72, double light = 0.66)
    {
        double c = (1 - Math.Abs(2 * light - 1)) * sat, h = ((hue % 360 + 360) % 360) / 60, x = c * (1 - Math.Abs(h % 2 - 1)), m = light - c / 2;
        var (r, g, b) = (int)h switch { 0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x) };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    public static double HueOf(Color c)
    {
        double r = c.R, g = c.G, b = c.B, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        if (d < 1) return 0;
        double h = max == r ? (g - b) / d : max == g ? 2 + (b - r) / d : 4 + (r - g) / d;
        return (h * 60 + 360) % 360;
    }

    static (int version, Color color)? paper;

    /// <summary>The wallpaper's most prominent hue, at a strength that suits widgets.</summary>
    static Color FromPaper()
    {
        int version = WallpaperBackdrop.Instance.Version;
        if (paper is { } p && p.version == version) return p.color;
        var color = (Color)ColorConverter.ConvertFromString(Default);
        try
        {
            if (WallpaperBackdrop.Instance.PrimaryImage() is BitmapSource img)
            {
                double k = 96.0 / Math.Max(img.PixelWidth, img.PixelHeight);
                var small = new FormatConvertedBitmap(new TransformedBitmap(img, new ScaleTransform(k, k)), PixelFormats.Bgra32, null, 0);
                int w = small.PixelWidth, h = small.PixelHeight;
                var px = new byte[w * h * 4];
                small.CopyPixels(px, w * 4, 0);
                color = Dominant(px);
            }
        }
        catch (Exception ex) { Log.Error(ex, "color from wallpaper"); }
        paper = (version, color);
        return color;
    }

    static Color Dominant(byte[] px)
    {
        // Weigh each hue by how vivid its pixels are, so a colorful subject beats a big gray sky.
        var bins = new double[36];
        double total = 0;
        for (int i = 0; i < px.Length; i += 4)
        {
            var c = Color.FromRgb(px[i + 2], px[i + 1], px[i]);
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            double weight = Math.Pow((max - min) / 255.0, 1.5);
            if (max < 40) weight *= 0.2;
            bins[(int)(HueOf(c) / 10) % 36] += weight;
            total += weight;
        }
        if (total / Math.Max(1, px.Length / 4) < 0.01) return Color.FromRgb(0xE8, 0xEC, 0xF2); // a gray wallpaper
        int best = 0;
        double top = 0, sum = 0, at = 0;
        for (int i = 0; i < 36; i++)
        {
            double v = bins[i] + 0.6 * (bins[(i + 1) % 36] + bins[(i + 35) % 36]);
            if (v > top) { top = v; best = i; }
        }
        for (int d = -1; d <= 1; d++) { double v = bins[(best + d + 36) % 36]; sum += v; at += v * d; }
        return FromHue((best + 0.5 + (sum > 0 ? at / sum : 0)) * 10);
    }
}
