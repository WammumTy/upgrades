using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace Perch;

/// <summary>Soft light around things, for "glow": "#color".</summary>
static class Glow
{
    static readonly Dictionary<(Color, double), Pen> Pens = new();
    static readonly (double wider, double alpha)[] Rings = [(2.5, .30), (6, .16), (11, .08), (17, .04)];

    static Pen PenOf(Color c, double alpha, double width)
    {
        var k = (Color.FromArgb((byte)(c.A * alpha), c.R, c.G, c.B), Math.Round(width, 1));
        if (Pens.TryGetValue(k, out var p)) return p;
        if (Pens.Count > 400) Pens.Clear();
        p = new Pen(Palette.Brush(k.Item1), k.Item2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return Pens[k] = p;
    }

    public static void Shape(DrawingContext dc, Geometry g, Color c, double thickness = 0, double k = 1) { foreach (var (w, a) in Rings) dc.DrawGeometry(null, PenOf(c, a, thickness + w * k), g); }
    public static void Box(DrawingContext dc, Rect r, double radius, Color c, double thickness = 0) { foreach (var (w, a) in Rings) dc.DrawRoundedRectangle(null, PenOf(c, a, thickness + w), r, radius, radius); }
    public static void Line(DrawingContext dc, Point a, Point b, double thickness, Color c) { foreach (var (w, al) in Rings) dc.DrawLine(PenOf(c, al, thickness + w), a, b); }
    public static void Dot(DrawingContext dc, Point p, double r, Color c) { foreach (var (w, a) in Rings) dc.DrawEllipse(null, PenOf(c, a, w), p, r, r); }
}

/// <summary>Letters made of dots, five wide and seven high, for "font": "dots".</summary>
static class DotFont
{
    static readonly Dictionary<char, (int width, int[] rows)> Glyphs = new();
    static readonly Dictionary<string, Geometry> Cache = new();

    static DotFont()
    {
        // One character, then its seven rows from top to bottom as 5-bit numbers.
        const string five = "0:14,17,17,17,17,17,14 1:4,12,4,4,4,4,14 2:14,17,1,2,4,8,31 3:14,17,1,6,1,17,14 4:2,6,10,18,31,2,2 5:31,16,30,1,1,17,14 6:14,16,16,30,17,17,14 7:31,1,2,4,8,8,8 8:14,17,17,14,17,17,14 9:14,17,17,15,1,1,14 " +
            "A:14,17,17,31,17,17,17 B:30,17,17,30,17,17,30 C:14,17,16,16,16,17,14 D:30,17,17,17,17,17,30 E:31,16,16,30,16,16,31 F:31,16,16,30,16,16,16 G:14,17,16,23,17,17,14 H:17,17,17,31,17,17,17 I:14,4,4,4,4,4,14 J:7,2,2,2,2,18,12 K:17,18,20,24,20,18,17 L:16,16,16,16,16,16,31 M:17,27,21,21,17,17,17 " +
            "N:17,17,25,21,19,17,17 O:14,17,17,17,17,17,14 P:30,17,17,30,16,16,16 Q:14,17,17,17,21,18,13 R:30,17,17,30,20,18,17 S:15,16,16,14,1,1,30 T:31,4,4,4,4,4,4 U:17,17,17,17,17,17,14 V:17,17,17,17,17,10,4 W:17,17,17,21,21,21,10 X:17,17,10,4,10,17,17 Y:17,17,10,4,4,4,4 Z:31,1,2,4,8,16,31 " +
            "%:24,25,2,4,8,19,3 +:0,4,4,31,4,4,0 /:1,1,2,4,8,16,16 ?:14,17,1,2,4,0,4 #:10,10,31,10,31,10,10 &:12,18,20,8,21,18,13";
        foreach (var part in five.Split(' ')) Glyphs[part[0]] = (5, part[2..].Split(',').Select(int.Parse).ToArray());
        foreach (var (c, w, rows) in new[] { (' ', 2, "0,0,0,0,0,0,0"), ('.', 1, "0,0,0,0,0,0,1"), (',', 2, "0,0,0,0,0,1,2"), (':', 1, "0,0,1,0,1,0,0"), ('-', 3, "0,0,0,7,0,0,0"), ('\u2013', 3, "0,0,0,7,0,0,0"),
                     ('!', 1, "1,1,1,1,1,0,1"), ('\'', 1, "1,1,0,0,0,0,0"), ('\u2019', 1, "1,1,0,0,0,0,0"), ('\u00B0', 3, "2,5,2,0,0,0,0"), ('(', 2, "1,2,2,2,2,2,1"), (')', 2, "2,1,1,1,1,1,2") })
            Glyphs[c] = (w, rows.Split(',').Select(int.Parse).ToArray());
    }

    /// <summary>Every character of the text can be drawn.</summary>
    public static bool Has(string s) => s.All(c => Glyphs.ContainsKey(char.ToUpperInvariant(c)));

    static (int width, int[] rows) Glyph(char c) => Glyphs.TryGetValue(char.ToUpperInvariant(c), out var g) ? g : Glyphs['?'];

    /// <summary>The distance between dots for a text size.</summary>
    public static double Pitch(double size) => size * 0.104;

    public static double Width(string s, double size) => Math.Max(0, s.Sum(c => Glyph(c).width + 1) - 1) * Pitch(size);

    /// <summary>The dots of a text at 0,0: the lit ones, or the unlit rest of each character's grid.</summary>
    public static Geometry Build(string s, double size, bool unlit = false)
    {
        var key = $"{s}|{size}|{unlit}";
        if (Cache.TryGetValue(key, out var hit)) return hit;
        double p = Pitch(size), r = p * 0.42, x = 0;
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
            foreach (var ch in s)
            {
                var (w, rows) = Glyph(ch);
                for (int row = 0; row < 7 && !(unlit && w < 5); row++)
                    for (int col = 0; col < w; col++)
                    {
                        if ((rows[row] >> (w - 1 - col) & 1) == (unlit ? 1 : 0)) continue;
                        double cx = x + (col + .5) * p, cy = (row + .5) * p;
                        c.BeginFigure(new Point(cx - r, cy), true, true);
                        c.ArcTo(new Point(cx + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                        c.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                    }
                x += (w + 1) * p;
            }
        g.Freeze();
        if (Cache.Count > 300) Cache.Clear();
        return Cache[key] = g;
    }
}

/// <summary>A card split across the middle that flips over when its text changes, like an old station clock.</summary>
sealed class FlipElement : Element
{
    readonly Rect r;
    readonly string text;
    readonly double size, radius;
    readonly Brush card, card2, ink, seam;
    readonly Pen? edge;
    readonly Typeface face;
    readonly bool dots;
    string shown = "", old = "";
    long started = -10_000;
    const double Ms = 460;

    public FlipElement(Props p) : base(p)
    {
        r = ReadRect(p);
        text = p.Str("text", "") ?? "";
        size = p.Num("size", r.Height * 0.8);
        radius = p.Num("radius", 12);
        var c = p.GetColor("cardColor") ?? p.ThemeColor("flip", Color.FromRgb(0x23, 0x25, 0x2B));
        card = Palette.Brush(c);
        card2 = Palette.Brush(p.GetColor("cardColor2") ?? Accent.Mix(c, Colors.Black, 0.16));
        ink = Palette.Brush(p.GetColor("color") ?? p.ThemeColor("flipText", Colors.White));
        seam = Palette.Brush(p.GetColor("seamColor") ?? Color.FromArgb(0xB0, 0, 0, 0));
        if (p.GetColor("stroke") is Color sc) { edge = new Pen(Palette.Brush(sc), p.Num("strokeWidth", 1)); edge.Freeze(); }
        var font = p.Str("font") ?? p.Theme("font", "Segoe UI");
        dots = font.Equals("dots", StringComparison.OrdinalIgnoreCase);
        face = new Typeface(new FontFamily(dots ? "Segoe UI" : font), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Condensed);
    }

    public override bool Animating => Environment.TickCount64 - started < Ms;

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = r;
        var now = Template.Format(text, rc.Skin);
        if (now != shown)
        {
            if (shown.Length > 0 && SystemParameters.ClientAreaAnimation) { old = shown; started = Environment.TickCount64; }
            shown = now;
        }
        double t = Math.Clamp((Environment.TickCount64 - started) / Ms, 0, 1), mid = r.Y + r.Height / 2;
        if (t >= 1) { Half(dc, rc, now, true, 1); Half(dc, rc, now, false, 1); }
        else
        {
            Half(dc, rc, now, true, 1);
            Half(dc, rc, old, false, 1);
            double e = t * t * (3 - 2 * t);
            if (e < .5) Half(dc, rc, old, true, 1 - 2 * e); // the old top falls…
            else Half(dc, rc, now, false, 2 * e - 1);       // …and lands as the new bottom
        }
        dc.DrawRectangle(seam, null, new Rect(r.X, mid - 1, r.Width, 2));
        if (edge != null) dc.DrawRoundedRectangle(null, edge, r, radius, radius);
    }

    void Half(DrawingContext dc, RenderContext rc, string s, bool top, double squeeze)
    {
        double mid = r.Y + r.Height / 2;
        dc.PushTransform(new ScaleTransform(1, Math.Max(0.01, squeeze), 0, mid));
        dc.PushClip(new RectangleGeometry(top ? new Rect(r.X, r.Y, r.Width, r.Height / 2) : new Rect(r.X, mid, r.Width, r.Height / 2)));
        dc.DrawRoundedRectangle(top ? card : card2, null, r, radius, radius);
        if (dots)
        {
            double w = DotFont.Width(s, size), h = DotFont.Pitch(size) * 7;
            dc.PushTransform(new TranslateTransform(r.X + (r.Width - w) / 2, mid - h / 2));
            dc.DrawGeometry(ink, null, DotFont.Build(s, size));
            dc.Pop();
        }
        else
        {
            var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, ink, rc.PixelsPerDip);
            var b = ft.BuildGeometry(new Point(0, 0)).Bounds; // centered on the digits themselves, so the seam cuts them in half
            if (!b.IsEmpty) dc.DrawText(ft, new Point(r.X + (r.Width - ft.Width) / 2, mid - b.Y - b.Height / 2));
        }
        dc.Pop();
        dc.Pop();
    }
}

/// <summary>Extras for a widget's background: "stripes", "pattern": "grid", "tape" and "glow".</summary>
sealed class PanelTrim
{
    readonly Brush[] stripes;
    readonly double stripeWidth, inset;
    readonly Brush? tape;
    readonly Pen? grid;
    readonly double cell;
    readonly Color? glow;

    PanelTrim(Props p)
    {
        stripes = p.StrList("stripes").Select(s => (Brush)Palette.Brush(Palette.Parse(s, p.Where + ": \"stripes\""))).ToArray();
        stripeWidth = p.Num("stripeWidth", 3.5);
        if (p.GetColor("grid") is Color g) { grid = new Pen(Palette.Brush(g), 1); grid.Freeze(); }
        cell = Math.Max(4, p.Num("gridSize", 12));
        tape = p.GetBrush("tape");
        glow = p.GetColor("glow");
        inset = p.Num("inset", glow == null ? 0 : 7);
    }

    public static PanelTrim? From(Props p) => p.Has("stripes") || p.Has("grid") || p.Has("tape") || p.Has("glow") || p.Has("inset") ? new PanelTrim(p) : null;

    /// <summary>Space left around the panel, for the glow.</summary>
    public double Inset => inset;

    public void Below(DrawingContext dc, Rect r, double radius)
    {
        if (glow is Color g) Glow.Box(dc, r, radius, g, 1.5);
    }

    public void Above(DrawingContext dc, Rect r, double radius)
    {
        if (grid == null && stripes.Length == 0 && tape == null) return;
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        if (grid != null)
        {
            for (double x = r.X + cell; x < r.Right; x += cell) dc.DrawLine(grid, new Point(Math.Round(x) + .5, r.Y), new Point(Math.Round(x) + .5, r.Bottom));
            for (double y = r.Y + cell; y < r.Bottom; y += cell) dc.DrawLine(grid, new Point(r.X, Math.Round(y) + .5), new Point(r.Right, Math.Round(y) + .5));
        }
        for (int i = 0; i < stripes.Length; i++) dc.DrawRectangle(stripes[i], null, new Rect(r.X + i * stripeWidth, r.Y, stripeWidth + .3, r.Height));
        if (tape != null)
        {
            dc.PushTransform(new RotateTransform(-3, r.X + r.Width / 2, r.Y));
            dc.DrawRectangle(tape, null, new Rect(r.X + r.Width / 2 - 34, r.Y - 6, 68, 14));
            dc.Pop();
        }
        dc.Pop();
    }
}
