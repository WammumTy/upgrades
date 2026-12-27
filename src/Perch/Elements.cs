using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Perch;

/// <summary>Fills "{measure.field:format}" placeholders in text.</summary>
static class Template
{
    static readonly Regex Rx = new(@"\{([A-Za-z_][A-Za-z0-9_]*)(?:\.([A-Za-z_][A-Za-z0-9_]*))?(?::([^{}]*))?\}", RegexOptions.Compiled);

    public static string Format(string template, Skin skin)
    {
        if (template.IndexOf('{') < 0) return template;
        return Rx.Replace(template, m =>
        {
            var measure = skin.Measure(m.Groups[1].Value);
            if (measure == null) return m.Value;
            var value = measure.Get(m.Groups[2].Success ? m.Groups[2].Value : null);
            return FormatValue(value, m.Groups[3].Success ? m.Groups[3].Value : null);
        });
    }

    public static string FormatValue(object? v, string? fmt)
    {
        if (v == null) return "";
        if (fmt != null)
        {
            switch (fmt.Trim().ToLowerInvariant())
            {
                case "bytes": if (Fmt.ToDouble(v) is double b) return Fmt.Bytes(b); break;
                case "rate": if (Fmt.ToDouble(v) is double r) return Fmt.Bytes(r) + "/s"; break;
                case "duration": if (Fmt.ToDouble(v) is double s) return Fmt.Duration(TimeSpan.FromSeconds(s)); break;
                case "upper": return (v.ToString() ?? "").ToUpper(CultureInfo.CurrentCulture);
                case "lower": return (v.ToString() ?? "").ToLower(CultureInfo.CurrentCulture);
            }
            if (v is IFormattable f && v is not string)
            {
                if (v is double dd && Math.Abs(dd) < 0.5 && !fmt.Contains('.')) v = 0.0; // avoid "-0"
                try { return ((IFormattable)v).ToString(fmt, CultureInfo.CurrentCulture); }
                catch (FormatException) { return "?"; }
            }
        }
        return v switch
        {
            double d => (Math.Abs(d) < 0.5 ? 0 : d).ToString("0", CultureInfo.CurrentCulture),
            bool bo => bo ? "yes" : "no",
            DateTime dt => dt.ToString("t", CultureInfo.CurrentCulture),
            _ => v.ToString() ?? "",
        };
    }

    public static bool Truthy(string s)
    {
        s = s.Trim();
        return !(s.Length == 0 || s == "0" || s.Equals("no", StringComparison.OrdinalIgnoreCase) || s.Equals("false", StringComparison.OrdinalIgnoreCase));
    }
}

sealed class RenderContext(Skin skin, double pixelsPerDip)
{
    public Skin Skin { get; } = skin;
    public double PixelsPerDip { get; } = pixelsPerDip;
}

/// <summary>Where a bar/ring gets its 0..1 fill from.</summary>
sealed class ValueSource
{
    public string? Measure;
    public string? Field;
    public double? Min, Max;
    public double Fixed;

    public static ValueSource From(Props p) => new()
    {
        Measure = p.Str("measure"),
        Field = p.Str("field"),
        Min = p.NumOpt("min"),
        Max = p.NumOpt("max"),
        Fixed = p.Num("value", 0),
    };

    public double Fraction(Skin s)
    {
        double v, lo, hi;
        if (Measure == null) { v = Fixed; lo = Min ?? 0; hi = Max ?? 100; }
        else
        {
            var m = s.Measure(Measure);
            if (m == null) return 0;
            v = Field == null ? m.Value : Fmt.ToDouble(m.Get(Field)) ?? 0;
            lo = Min ?? m.Min;
            hi = Max ?? m.EffectiveMax;
        }
        return hi <= lo ? 0 : Math.Clamp((v - lo) / (hi - lo), 0, 1);
    }
}

abstract class Element
{
    public Rect Bounds { get; set; } = Rect.Empty;
    public string? OnClick { get; }
    public string? Tooltip { get; }
    public bool Failed { get; set; }
    protected Brush? HoverBrush { get; }
    protected ValueSource? Src { get; set; }
    readonly string? showIf, hideIf;

    protected Element(Props p)
    {
        OnClick = p.Str("onClick") ?? p.Str("action");
        Tooltip = p.Str("tooltip");
        HoverBrush = p.GetBrush("hoverColor");
        showIf = p.Str("showIf");
        hideIf = p.Str("hideIf");
    }

    public static Element Create(Props p)
    {
        var type = (p.Str("type") ?? "").Trim().ToLowerInvariant();
        return type switch
        {
            "text" or "label" => new TextElement(p),
            "rect" or "rectangle" or "box" or "button" => new RectElement(p),
            "bar" or "progress" => new BarElement(p),
            "ring" or "arc" or "gauge" => new RingElement(p),
            "graph" or "chart" => new GraphElement(p),
            "image" or "img" => new ImageElement(p),
            "line" => new LineElement(p),
            "circle" or "dot" => new CircleElement(p),
            "hand" or "needle" => new HandElement(p),
            "ticks" or "dial" => new TicksElement(p),
            "spectrum" or "visualizer" => new SpectrumElement(p),
            "month" => new MonthElement(p),
            "year" => new YearElement(p),
            "flip" => new FlipElement(p),
            "" => throw new SkinException($"{p.Where}: missing \"type\""),
            _ => throw new SkinException($"{p.Where}: unknown type \"{type}\". Available: text, rect, circle, bar, ring, graph, hand, ticks, image, line, spectrum, month, year, flip"),
        };
    }

    public bool IsVisible(Skin s) =>
        (showIf == null || Template.Truthy(Template.Format(showIf, s))) &&
        (hideIf == null || !Template.Truthy(Template.Format(hideIf, s)));

    /// <summary>True for elements drawn as glass, which need to see the wallpaper behind the widget.</summary>
    public virtual bool IsGlass => false;

    /// <summary>In the middle of a movement: draw again right away.</summary>
    public virtual bool Animating => false;

    public virtual IEnumerable<string> MeasureRefs
    {
        get { if (Src?.Measure is string m) yield return m; }
    }

    public abstract void Render(DrawingContext dc, RenderContext rc, bool hovered);

    protected static Rect ReadRect(Props p) => new(
        p.Num("x", 0), p.Num("y", 0),
        Math.Max(0, p.NumOpt("w") ?? p.Num("width", 0)),
        Math.Max(0, p.NumOpt("h") ?? p.Num("height", 0)));
}

sealed class TextElement : Element
{
    readonly string text;
    readonly double x, y, size;
    readonly double? w, h, lineHeight;
    readonly Typeface face;
    readonly Brush brush;
    readonly Brush? shadow;
    readonly string align;
    readonly bool wrap;
    readonly string? transform;
    readonly GlassShape? glass;
    readonly bool dots, strike;
    readonly Brush? fill, off;
    readonly Color? glow;
    (string text, double x, double dpi, Geometry geo)? shape;

    public override bool IsGlass => glass != null;

    public TextElement(Props p) : base(p)
    {
        text = p.Str("text", "") ?? "";
        x = p.Num("x", 0);
        y = p.Num("y", 0);
        w = p.NumOpt("w") ?? p.NumOpt("width");
        h = p.NumOpt("h") ?? p.NumOpt("height");
        size = Math.Max(1, p.Num("size", 14));
        brush = Palette.Brush(p.GetColor("color") ?? p.ThemeColor("text", Colors.White));
        // "font": "dots" draws the letters as a grid of dots; "offColor" shows the unlit ones too.
        var font = p.Str("font") ?? p.Theme("font", "Segoe UI");
        dots = font.Trim().Equals("dots", StringComparison.OrdinalIgnoreCase);
        off = p.GetBrush("offColor");
        // "fillColor" pours a color into the letters from the bottom up, as far as "measure" says.
        fill = p.GetBrush("fillColor");
        if (fill != null) Src = ValueSource.From(p);
        glow = p.GetColor("glow");
        var family = new FontFamily(dots ? "Segoe UI" : font);
        var weight = ParseWeight(p.Str("weight") ?? (p.Bool("bold", false) ? "bold" : "normal"));
        face = new Typeface(family, p.Bool("italic", false) ? FontStyles.Italic : FontStyles.Normal, weight, FontStretches.Normal);
        align = (p.Str("align", "left") ?? "left").Trim().ToLowerInvariant();
        wrap = p.Bool("wrap", false);
        strike = p.Bool("strike", false);
        transform = p.Str("transform")?.Trim().ToLowerInvariant();
        lineHeight = p.NumOpt("lineHeight");
        var sh = p.Str("shadow");
        if (sh != null && Template.Truthy(sh))
            shadow = Palette.Brush(sh.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) || sh.Trim() == "1"
                ? Color.FromArgb(0x99, 0, 0, 0)
                : Palette.Parse(sh, $"{p.Where}: \"shadow\""));
        // "material": "glass" turns the letters into glass (like a lock-screen clock).
        if ((p.Str("material") ?? "").Equals("glass", StringComparison.OrdinalIgnoreCase))
            glass = new GlassShape(GlassStyle.From(p, true, size));
    }

    static FontWeight ParseWeight(string s) => s.Trim().ToLowerInvariant() switch
    {
        "thin" => FontWeights.Thin,
        "extralight" or "ultralight" => FontWeights.ExtraLight,
        "light" => FontWeights.Light,
        "semilight" => FontWeight.FromOpenTypeWeight(350),
        "normal" or "regular" => FontWeights.Normal,
        "medium" => FontWeights.Medium,
        "semibold" or "demibold" => FontWeights.SemiBold,
        "bold" => FontWeights.Bold,
        "extrabold" or "ultrabold" => FontWeights.ExtraBold,
        "black" or "heavy" => FontWeights.Black,
        var n when int.TryParse(n, out var v) => FontWeight.FromOpenTypeWeight(Math.Clamp(v, 1, 999)),
        _ => FontWeights.Normal,
    };

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        var s = Template.Format(text, rc.Skin);
        if (transform == "upper") s = s.ToUpper(CultureInfo.CurrentCulture);
        else if (transform == "lower") s = s.ToLower(CultureInfo.CurrentCulture);
        if (s.Length == 0) { Bounds = Rect.Empty; return; }

        var fg = hovered && HoverBrush != null ? HoverBrush : brush;
        if (dots && DotFont.Has(s)) { RenderDots(dc, rc, s, fg); return; }
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, size, fg, rc.PixelsPerDip);
        if (lineHeight is double lh) ft.LineHeight = lh;
        if (strike) ft.SetTextDecorations(TextDecorations.Strikethrough);
        double ox = x;
        if (w is double ww)
        {
            ft.MaxTextWidth = Math.Max(1, ww);
            ft.TextAlignment = align switch { "center" => TextAlignment.Center, "right" => TextAlignment.Right, _ => TextAlignment.Left };
            ft.Trimming = TextTrimming.CharacterEllipsis;
            if (!wrap) ft.MaxLineCount = 1;
            if (h is double hh) ft.MaxTextHeight = Math.Max(size * 1.2, hh);
        }
        else
        {
            double tw = ft.WidthIncludingTrailingWhitespace;
            if (align == "center") ox = x - tw / 2;
            else if (align == "right") ox = x - tw;
        }
        Bounds = new Rect(ox, y, w ?? ft.WidthIncludingTrailingWhitespace, h ?? ft.Height);

        if (glass != null)
        {
            var geo = ft.BuildGeometry(new Point(ox, y));
            glass.Render(dc, geo, (s, ox, y, rc.PixelsPerDip), rc.Skin.Backdrop, rc.Skin.GlassBackground, fg);
            return;
        }

        if (glow is Color gc) Glow.Shape(dc, Outline(ft, s, ox, rc.PixelsPerDip), gc, k: Math.Clamp(size / 40, .5, 1.2));
        if (shadow != null)
        {
            ft.SetForegroundBrush(shadow);
            dc.DrawText(ft, new Point(ox + 1, y + 1.5));
            ft.SetForegroundBrush(fg);
        }
        dc.DrawText(ft, new Point(ox, y));
        if (fill != null)
        {
            ft.SetForegroundBrush(fill);
            Pour(dc, rc, Outline(ft, s, ox, rc.PixelsPerDip).Bounds, () => dc.DrawText(ft, new Point(ox, y)));
        }
    }

    Geometry Outline(FormattedText ft, string s, double ox, double dpi)
    {
        if (shape is { } h && h.text == s && h.x == ox && h.dpi == dpi) return h.geo;
        var g = ft.BuildGeometry(new Point(ox, y));
        g.Freeze();
        shape = (s, ox, dpi, g);
        return g;
    }

    void Pour(DrawingContext dc, RenderContext rc, Rect letters, Action draw)
    {
        double f = Src!.Fraction(rc.Skin);
        if (f <= 0 || letters.IsEmpty) return;
        dc.PushClip(new RectangleGeometry(new Rect(letters.X - 2, letters.Bottom - letters.Height * f, letters.Width + 4, letters.Height * f + 2)));
        draw();
        dc.Pop();
    }

    void RenderDots(DrawingContext dc, RenderContext rc, string s, Brush fg)
    {
        double tw = DotFont.Width(s, size), th = DotFont.Pitch(size) * 7;
        double ox = w is double ww ? align switch { "center" => x + (ww - tw) / 2, "right" => x + ww - tw, _ => x } : align switch { "center" => x - tw / 2, "right" => x - tw, _ => x };
        double top = y + size * 0.37; // where the capitals of an ordinary font would start
        Bounds = new Rect(ox, y, tw, h ?? size * 1.33);
        dc.PushTransform(new TranslateTransform(ox, top));
        var g = DotFont.Build(s, size);
        if (shadow != null) { dc.PushTransform(new TranslateTransform(1, 1.5)); dc.DrawGeometry(shadow, null, g); dc.Pop(); }
        if (off != null) dc.DrawGeometry(off, null, DotFont.Build(s, size, unlit: true));
        if (glow is Color gc) Glow.Shape(dc, g, gc, k: .5);
        dc.DrawGeometry(fg, null, g);
        if (fill != null) Pour(dc, rc, new Rect(0, 0, tw, th), () => dc.DrawGeometry(fill, null, g));
        dc.Pop();
    }
}

sealed class RectElement : Element
{
    readonly Rect r;
    readonly double radius;
    readonly Brush? fill;
    readonly Pen? pen;

    public RectElement(Props p) : base(p)
    {
        r = ReadRect(p);
        radius = p.Num("radius", 0);
        if (p.GetColor("color") is Color c) fill = Palette.Fill(c, p.GetColor("color2"), p.Num("gradientAngle", 90));
        if ((p.GetColor("stroke") ?? p.GetColor("border")) is Color sc)
        {
            pen = new Pen(Palette.Brush(sc), p.Num("strokeWidth", 1));
            pen.Freeze();
        }
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = r;
        var f = hovered && HoverBrush != null ? HoverBrush : fill;
        if (f == null && pen == null) return;
        dc.DrawRoundedRectangle(f, pen, r, radius, radius);
    }
}

sealed class BarElement : Element
{
    readonly Rect r;
    readonly double radius, gap;
    readonly Brush? bg;
    readonly Brush fillBrush, warnBrush;
    readonly Brush[] segmentBrushes = [];
    readonly double? warnAt;
    readonly bool vertical;
    readonly int segments;
    readonly Pen? outline;
    readonly Color? glow;

    public BarElement(Props p) : base(p)
    {
        r = ReadRect(p);
        radius = p.Num("radius", Math.Min(r.Width, r.Height) / 2);
        bg = p.GetBrush("bg") ?? p.GetBrush("background") ?? Palette.Brush(p.ThemeColor("faint", Color.FromArgb(0x22, 255, 255, 255)));
        vertical = p.Bool("vertical", false) || (p.Str("orientation") ?? "").Equals("vertical", StringComparison.OrdinalIgnoreCase);
        var c = p.GetColor("color") ?? p.ThemeColor("accent", Color.FromRgb(0x5B, 0xC0, 0xF8));
        var c2 = p.GetColor("color2");
        fillBrush = Palette.Fill(c, c2, vertical ? 270 : 0);
        warnAt = p.NumOpt("warnAt");
        warnBrush = Palette.Brush(p.GetColor("warnColor") ?? p.ThemeColor("warn", Colors.OrangeRed));
        segments = (int)Math.Clamp(p.Num("segments", 0), 0, 200);
        gap = p.Num("gap", 2);
        if (p.GetColor("stroke") is Color sc) { outline = new Pen(Palette.Brush(sc), p.Num("strokeWidth", 1)); outline.Freeze(); }
        glow = p.GetColor("glow");
        if (segments > 1)
        {
            // Each segment gets its own color along the color -> color2 blend.
            segmentBrushes = new Brush[segments];
            for (int i = 0; i < segments; i++)
                segmentBrushes[i] = Palette.Brush(c2 is Color e ? Lerp(c, e, segments == 1 ? 0 : i / (double)(segments - 1)) : c);
        }
        Src = ValueSource.From(p);
    }

    static Color Lerp(Color a, Color b, double t) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        // Thin bars get a taller click area (e.g. for "media:seek").
        Bounds = OnClick == null ? r : Rect.Inflate(r, vertical ? 6 : 0, vertical ? 0 : 6);
        double f = Src!.Fraction(rc.Skin);
        if (segments > 1) { RenderSegments(dc, f); return; }
        if (bg != null || outline != null) dc.DrawRoundedRectangle(bg, outline, r, radius, radius);
        if (f <= 0.002) return;
        var b = warnAt is double wa && f * 100 >= wa ? warnBrush : fillBrush;
        var fr = vertical
            ? new Rect(r.X, r.Bottom - r.Height * f, r.Width, r.Height * f)
            : new Rect(r.X, r.Y, r.Width * f, r.Height);
        double rr = Math.Min(radius, Math.Min(fr.Width, fr.Height) / 2);
        if (glow is Color g) Glow.Box(dc, fr, rr, g);
        dc.DrawRoundedRectangle(b, null, fr, rr, rr);
    }

    void RenderSegments(DrawingContext dc, double f)
    {
        double len = vertical ? r.Height : r.Width;
        double seg = Math.Max(1, (len - gap * (segments - 1)) / segments);
        bool warn = warnAt is double wa && f * 100 >= wa;
        for (int i = 0; i < segments; i++)
        {
            Rect sr = vertical
                ? new Rect(r.X, r.Bottom - (i + 1) * seg - i * gap, r.Width, seg)
                : new Rect(r.X + i * (seg + gap), r.Y, seg, r.Height);
            bool lit = f * segments >= i + 0.5;
            var brush = lit ? (warn ? warnBrush : segmentBrushes[i]) : bg;
            if (brush == null) continue;
            double rr = Math.Min(radius, Math.Min(sr.Width, sr.Height) / 2);
            dc.DrawRoundedRectangle(brush, null, sr, rr, rr);
        }
    }
}

sealed class CircleElement : Element
{
    readonly Point c;
    readonly double radius;
    readonly Brush? fill;
    readonly Pen? pen;

    public CircleElement(Props p) : base(p)
    {
        c = new Point(p.Num("x", 0), p.Num("y", 0));
        radius = Math.Max(0, p.Num("radius", 10));
        if (p.GetColor("color") is Color col) fill = Palette.Fill(col, p.GetColor("color2"), p.Num("gradientAngle", 90));
        if ((p.GetColor("stroke") ?? p.GetColor("border")) is Color sc)
        {
            pen = new Pen(Palette.Brush(sc), p.Num("strokeWidth", 1));
            pen.Freeze();
        }
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = new Rect(c.X - radius, c.Y - radius, radius * 2, radius * 2);
        var f = hovered && HoverBrush != null ? HoverBrush : fill;
        if (f == null && pen == null) return;
        dc.DrawEllipse(f, pen, c, radius, radius);
    }
}

/// <summary>A rotating line from a center point: clock hands, gauge needles.</summary>
sealed class HandElement : Element
{
    readonly Point c;
    readonly double length, tail, start, sweep, cap;
    readonly Pen pen;
    readonly Pen? shadowPen;
    readonly Brush capBrush;

    public HandElement(Props p) : base(p)
    {
        c = new Point(p.Num("x", 0), p.Num("y", 0));
        length = p.Num("length", 40);
        tail = p.Num("tail", 0);
        start = p.Num("start", -90);
        sweep = p.Num("sweep", 360);
        cap = p.Num("cap", 0);
        double thickness = p.Num("thickness", 2);
        var color = p.GetColor("color") ?? p.ThemeColor("text", Colors.White);
        pen = new Pen(Palette.Brush(color), thickness);
        if (p.Bool("round", true)) { pen.StartLineCap = PenLineCap.Round; pen.EndLineCap = PenLineCap.Round; }
        pen.Freeze();
        capBrush = Palette.Brush(p.GetColor("capColor") ?? color);
        if (p.Bool("shadow", false))
        {
            shadowPen = new Pen(Palette.Brush(Color.FromArgb(0x66, 0, 0, 0)), thickness + 1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            shadowPen.Freeze();
        }
        Src = ValueSource.From(p);
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = new Rect(c.X - length, c.Y - length, length * 2, length * 2);
        double a = (start + sweep * Src!.Fraction(rc.Skin)) * Math.PI / 180;
        var dir = new Vector(Math.Cos(a), Math.Sin(a));
        Point from = c - dir * tail, to = c + dir * length;
        if (shadowPen != null) dc.DrawLine(shadowPen, from + new Vector(1, 2), to + new Vector(1, 2));
        dc.DrawLine(pen, from, to);
        if (cap > 0) dc.DrawEllipse(capBrush, null, c, cap, cap);
    }
}

/// <summary>Marks around a circle: clock dials, or (with a measure) a segmented gauge that lights up.</summary>
sealed class TicksElement : Element
{
    readonly Point c;
    readonly double radius, start, sweep, length, majorLength;
    readonly int count, majorEvery;
    readonly bool dots;
    readonly Pen pen, majorPen, activePen;
    readonly Brush brush, majorBrush, activeBrush;

    public TicksElement(Props p) : base(p)
    {
        c = new Point(p.Num("x", 0), p.Num("y", 0));
        radius = p.Num("radius", 50);
        count = (int)Math.Clamp(p.Num("count", 60), 1, 720);
        start = p.Num("start", -90);
        sweep = Math.Clamp(p.Num("sweep", 360), 1, 360);
        length = p.Num("length", 4);
        majorEvery = (int)Math.Max(0, p.Num("majorEvery", 0));
        majorLength = p.Num("majorLength", length * 2);
        dots = p.Bool("dots", false);
        var color = p.GetColor("color") ?? p.ThemeColor("dim", Colors.Gray);
        var majorColor = p.GetColor("majorColor") ?? p.ThemeColor("text", Colors.White);
        var activeColor = p.GetColor("activeColor") ?? p.ThemeColor("accent", Colors.DeepSkyBlue);
        double th = p.Num("thickness", 1), majorTh = p.Num("majorThickness", th * 2);
        bool round = p.Bool("round", true);
        pen = MakePen(color, th, round);
        majorPen = MakePen(majorColor, majorTh, round);
        activePen = MakePen(activeColor, majorEvery > 0 ? majorTh : th, round);
        brush = Palette.Brush(color);
        majorBrush = Palette.Brush(majorColor);
        activeBrush = Palette.Brush(activeColor);
        if (p.Has("measure")) Src = ValueSource.From(p);
    }

    static Pen MakePen(Color c, double th, bool round)
    {
        var pen = new Pen(Palette.Brush(c), th);
        if (round) { pen.StartLineCap = PenLineCap.Round; pen.EndLineCap = PenLineCap.Round; }
        pen.Freeze();
        return pen;
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = new Rect(c.X - radius, c.Y - radius, radius * 2, radius * 2);
        double lit = Src != null ? Src.Fraction(rc.Skin) * count : -1;
        double step = sweep >= 360 ? sweep / count : sweep / Math.Max(1, count - 1);
        for (int i = 0; i < count; i++)
        {
            double a = (start + step * i) * Math.PI / 180;
            var dir = new Vector(Math.Cos(a), Math.Sin(a));
            bool major = majorEvery > 0 && i % majorEvery == 0;
            bool active = lit >= i + 0.5;
            double len = major ? majorLength : length;
            if (dots)
            {
                var b = active ? activeBrush : major ? majorBrush : brush;
                double size = (active ? activePen : major ? majorPen : pen).Thickness / 2;
                dc.DrawEllipse(b, null, c + dir * (radius - len / 2), size, size);
            }
            else
            {
                dc.DrawLine(active ? activePen : major ? majorPen : pen, c + dir * (radius - len), c + dir * radius);
            }
        }
    }
}

sealed class RingElement : Element
{
    readonly double cx, cy, radius, thickness, start, sweep;
    readonly Pen bgPen, fgPen, warnPen;
    readonly double? warnAt;
    readonly Color? glow;

    public RingElement(Props p) : base(p)
    {
        glow = p.GetColor("glow");
        cx = p.Num("x", 0);
        cy = p.Num("y", 0);
        radius = Math.Max(1, p.Num("radius", 40));
        thickness = Math.Max(0.5, p.Num("thickness", 6));
        start = p.Num("start", -90);
        sweep = Math.Clamp(p.Num("sweep", 360), 1, 360);
        bool round = p.Bool("round", true);
        // "dash": "0.2 1.6" draws the ring as dashes/dots (lengths are multiples of the thickness).
        var dashText = p.Str("dash");
        if (!string.IsNullOrWhiteSpace(dashText))
        {
            try
            {
                var parts = dashText.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                dash = new DashStyle(parts, 0);
                dash.Freeze();
            }
            catch { throw new SkinException($"{p.Where}: \"dash\" must be numbers like \"1 2\""); }
        }
        var c = p.GetColor("color") ?? p.ThemeColor("accent", Color.FromRgb(0x5B, 0xC0, 0xF8));
        bgPen = MakePen(Palette.Brush(p.GetColor("bg") ?? p.GetColor("background") ?? p.ThemeColor("faint", Color.FromArgb(0x22, 255, 255, 255))), dash != null && round);
        fgPen = MakePen(Palette.Fill(c, p.GetColor("color2"), 45), round);
        warnPen = MakePen(Palette.Brush(p.GetColor("warnColor") ?? p.ThemeColor("warn", Colors.OrangeRed)), round);
        warnAt = p.NumOpt("warnAt");
        Src = ValueSource.From(p);
    }

    readonly DashStyle? dash;

    Pen MakePen(Brush b, bool round)
    {
        var pen = new Pen(b, thickness);
        if (round) { pen.StartLineCap = PenLineCap.Round; pen.EndLineCap = PenLineCap.Round; pen.DashCap = PenLineCap.Round; }
        if (dash != null) pen.DashStyle = dash;
        pen.Freeze();
        return pen;
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        double outer = radius + thickness / 2;
        Bounds = new Rect(cx - outer, cy - outer, outer * 2, outer * 2);
        Arc(dc, bgPen, sweep);
        double f = Src!.Fraction(rc.Skin);
        if (f > 0.002 && glow is Color g)
        {
            if (sweep * f >= 359.9) Glow.Shape(dc, new EllipseGeometry(new Point(cx, cy), radius, radius), g, thickness);
            else Glow.Shape(dc, ArcShape(sweep * f), g, thickness);
        }
        if (f > 0.002) Arc(dc, warnAt is double wa && f * 100 >= wa ? warnPen : fgPen, sweep * f);
    }

    void Arc(DrawingContext dc, Pen pen, double angle)
    {
        if (angle >= 359.9) { dc.DrawEllipse(null, pen, new Point(cx, cy), radius, radius); return; }
        dc.DrawGeometry(null, pen, ArcShape(angle));
    }

    StreamGeometry ArcShape(double angle)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(start), false, false);
            ctx.ArcTo(At(start + angle), new Size(radius, radius), 0, angle > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }

    Point At(double deg)
    {
        double a = deg * Math.PI / 180;
        return new Point(cx + radius * Math.Cos(a), cy + radius * Math.Sin(a));
    }
}

sealed class GraphElement : Element
{
    readonly Rect r;
    readonly List<string> measures;
    readonly List<Pen> pens = new();
    readonly List<Brush> fills = new();
    readonly bool fill;
    readonly int points, grid;
    readonly bool? autoscale;
    readonly double? min, max;
    readonly double radius, thickness;
    readonly Brush? bg;
    readonly Pen gridPen;

    public GraphElement(Props p) : base(p)
    {
        r = ReadRect(p);
        if (r.Width < 2 || r.Height < 2) throw new SkinException($"{p.Where}: graph needs \"w\" and \"h\"");
        measures = p.StrList("measures");
        if (measures.Count == 0 && p.Str("measure") is string m) measures.Add(m);
        if (measures.Count == 0) throw new SkinException($"{p.Where}: graph needs \"measure\" or \"measures\"");

        var colors = p.StrList("colors").Select(s => Palette.Parse(s, $"{p.Where}: \"colors\"")).ToList();
        if (colors.Count == 0 && p.GetColor("color") is Color c) colors.Add(c);
        if (colors.Count == 0) colors.Add(p.ThemeColor("accent", Color.FromRgb(0x5B, 0xC0, 0xF8)));
        while (colors.Count < measures.Count) colors.Add(p.ThemeColor("accent2", Color.FromRgb(0xA7, 0x8B, 0xFA)));

        thickness = p.Num("thickness", 1.5);
        fill = p.Bool("fill", true);
        foreach (var col in colors)
        {
            var pen = new Pen(Palette.Brush(col), thickness) { LineJoin = PenLineJoin.Round };
            pen.Freeze();
            pens.Add(pen);
            fills.Add(Palette.Fill(Palette.Alpha(col, 0.40), Palette.Alpha(col, 0.02), 90));
        }
        points = (int)Math.Clamp(p.Num("points", Math.Round(r.Width / 3)), 2, 600);
        autoscale = p.Has("autoscale") ? p.Bool("autoscale", true) : null;
        min = p.NumOpt("min");
        max = p.NumOpt("max");
        radius = p.Num("radius", 0);
        grid = (int)Math.Max(0, p.Num("grid", 0));
        bg = p.GetBrush("bg") ?? p.GetBrush("background");
        gridPen = new Pen(Palette.Brush(p.GetColor("gridColor") ?? Color.FromArgb(0x18, 255, 255, 255)), 1);
        gridPen.Freeze();
        dotPitch = p.Num("dots", 0);
        glow = p.Has("glow");
    }

    readonly double dotPitch;
    readonly bool glow;

    public override IEnumerable<string> MeasureRefs => measures;

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = r;
        if (bg != null) dc.DrawRoundedRectangle(bg, null, r, radius, radius);
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        try
        {
            for (int g = 1; g <= grid; g++)
            {
                double gy = Math.Round(r.Y + r.Height * g / (grid + 1)) + 0.5;
                dc.DrawLine(gridPen, new Point(r.X, gy), new Point(r.Right, gy));
            }

            var ms = measures.Select(rc.Skin.Measure).OfType<Measure>().ToList();
            if (ms.Count == 0) return;
            bool auto = autoscale ?? ms.Any(m => m.AutoMax);
            double lo = min ?? (auto ? 0 : ms[0].Min);
            double hi;
            if (max is double mx) hi = mx;
            else if (auto)
            {
                hi = ms.Max(m => m.History.Max(points)) * 1.15;
                hi = Math.Max(hi, ms.Max(m => m.AutoFloor));
            }
            else hi = ms[0].Max;
            if (hi <= lo) hi = lo + 1;

            if (dotPitch >= 3) { Dots(dc, ms, lo, hi); return; }
            double step = r.Width / (points - 1);
            double top = r.Y + thickness, bottom = r.Bottom - thickness / 2, span = bottom - top;
            for (int i = 0; i < ms.Count; i++)
            {
                var hist = ms[i].History;
                int n = Math.Min(points, hist.Count);
                if (n < 2) continue;
                var pts = new Point[n];
                for (int k = 0; k < n; k++)
                {
                    double f = Math.Clamp((hist[hist.Count - n + k] - lo) / (hi - lo), 0, 1);
                    pts[k] = new Point(r.Right - (n - 1 - k) * step, bottom - f * span);
                }
                if (fill)
                {
                    var area = new StreamGeometry();
                    using (var ctx = area.Open())
                    {
                        ctx.BeginFigure(new Point(pts[0].X, r.Bottom), true, true);
                        ctx.PolyLineTo(pts, false, false);
                        ctx.LineTo(new Point(pts[^1].X, r.Bottom), false, false);
                    }
                    area.Freeze();
                    dc.DrawGeometry(fills[Math.Min(i, fills.Count - 1)], null, area);
                }
                var line = new StreamGeometry();
                using (var ctx = line.Open())
                {
                    ctx.BeginFigure(pts[0], false, false);
                    ctx.PolyLineTo(pts.Skip(1).ToList(), true, true);
                }
                line.Freeze();
                if (glow) Glow.Shape(dc, line, ((SolidColorBrush)pens[Math.Min(i, pens.Count - 1)].Brush).Color, thickness, .6);
                dc.DrawGeometry(null, pens[Math.Min(i, pens.Count - 1)], line);
            }
        }
        finally { dc.Pop(); }
    }

    /// <summary>"dots": 6 draws the history as columns of lights, that many units apart.</summary>
    void Dots(DrawingContext dc, List<Measure> ms, double lo, double hi)
    {
        int cols = (int)((r.Width - 8) / dotPitch), rows = (int)((r.Height - 8) / dotPitch);
        double left = r.X + (r.Width - cols * dotPitch) / 2, bottom = r.Bottom - (r.Height - rows * dotPitch) / 2, size = dotPitch * .34;
        var off = Palette.Brush(Color.FromArgb(0x16, 0x80, 0x80, 0x80));
        for (int c = 0; c < cols; c++)
        {
            var lit = ms.Select(m => { int k = m.History.Count - cols + c; return k < 0 ? 0 : (int)Math.Round(Math.Clamp((m.History[k] - lo) / (hi - lo), 0, 1) * rows); }).ToArray();
            for (int y = 0; y < rows; y++)
            {
                var b = off;
                for (int i = 0; i < lit.Length; i++) if (y < Math.Max(1, lit[i]) && ms[i].History.Count >= cols - c) { b = (SolidColorBrush)pens[Math.Min(i, pens.Count - 1)].Brush; if (lit[i] <= lit.Where((_, j) => j != i && y < lit[j]).DefaultIfEmpty(99).Min()) break; }
                dc.DrawEllipse(b, null, new Point(left + (c + .5) * dotPitch, bottom - (y + .5) * dotPitch), size, size);
            }
        }
    }
}

sealed class ImageElement : Element
{
    readonly Rect r;
    readonly ImageSource? img;
    readonly string? measure;
    readonly double opacity, radius;
    readonly bool cover;
    ImageSource? shown, before;
    long changed = -10_000;
    const double FadeMs = 700;

    public override bool Animating => before != null && Environment.TickCount64 - changed < FadeMs;

    public override IEnumerable<string> MeasureRefs => measure == null ? [] : [measure];

    public ImageElement(Props p) : base(p)
    {
        opacity = Math.Clamp(p.Num("opacity", 1), 0, 1);
        radius = Math.Max(0, p.Num("radius", 0));
        measure = p.Str("measure");
        cover = (p.Str("fit") ?? "").Equals("cover", StringComparison.OrdinalIgnoreCase);
        if (measure != null) { r = ReadRect(p); return; } // cover art or a photo
        var path = p.Str("path") ?? p.Str("src") ?? throw new SkinException($"{p.Where}: image needs \"path\"");
        path = Environment.ExpandEnvironmentVariables(path);
        var full = Path.IsPathRooted(path) ? path : Path.Combine(p.Folder, path);
        if (!File.Exists(full)) throw new SkinException($"{p.Where}: image not found: {path}");
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        bi.UriSource = new Uri(full);
        bi.EndInit();
        bi.Freeze();
        img = bi;
        double w = p.NumOpt("w") ?? p.NumOpt("width") ?? bi.Width;
        double h = p.NumOpt("h") ?? p.NumOpt("height") ?? bi.Height * (w / Math.Max(1, bi.Width));
        r = new Rect(p.Num("x", 0), p.Num("y", 0), w, h);
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = r;
        var pic = measure == null ? img : (rc.Skin.Measure(measure) as IPicture)?.Picture;
        if (pic == null) return;
        if (cover) { Filled(dc, pic); return; }
        var to = r;
        if (measure != null)
        {
            // Covers are shown whole, centered in the box, never stretched or cropped.
            double k = Math.Min(r.Width / Math.Max(1, pic.Width), r.Height / Math.Max(1, pic.Height));
            to = new Rect(r.X + (r.Width - pic.Width * k) / 2, r.Y + (r.Height - pic.Height * k) / 2, pic.Width * k, pic.Height * k);
        }
        bool fade = opacity < 1 && !(hovered && OnClick != null);
        if (fade) dc.PushOpacity(opacity);
        if (radius > 0) dc.PushClip(new RectangleGeometry(to, radius, radius));
        dc.DrawImage(pic, to);
        if (radius > 0) dc.Pop();
        if (fade) dc.Pop();
    }

    /// <summary>"fit": "cover" fills the box, cutting off what sticks out, and fades from one picture to the next.</summary>
    void Filled(DrawingContext dc, ImageSource pic)
    {
        if (!ReferenceEquals(pic, shown))
        {
            before = SystemParameters.ClientAreaAnimation ? shown : null;
            shown = pic;
            changed = Environment.TickCount64;
        }
        double t = before == null ? 1 : Math.Clamp((Environment.TickCount64 - changed) / FadeMs, 0, 1);
        void Put(ImageSource p)
        {
            double k = Math.Max(r.Width / Math.Max(1, p.Width), r.Height / Math.Max(1, p.Height));
            dc.DrawImage(p, new Rect(r.X + (r.Width - p.Width * k) / 2, r.Y + (r.Height - p.Height * k) * .4, p.Width * k, p.Height * k)); // a little above the middle: that is where faces are
        }
        dc.PushClip(new RectangleGeometry(r, radius, radius));
        if (t < 1) Put(before!);
        if (t < 1) dc.PushOpacity(t);
        Put(pic);
        if (t < 1) dc.Pop(); else before = null;
        dc.Pop();
    }
}

sealed class LineElement : Element
{
    readonly Point a, b;
    readonly Pen pen;

    public LineElement(Props p) : base(p)
    {
        a = new Point(p.Num("x1", p.Num("x", 0)), p.Num("y1", p.Num("y", 0)));
        b = new Point(p.Num("x2", a.X), p.Num("y2", a.Y));
        pen = new Pen(Palette.Brush(p.GetColor("color") ?? p.ThemeColor("faint", Color.FromArgb(0x22, 255, 255, 255))), p.Num("thickness", 1));
        pen.Freeze();
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = new Rect(a, b);
        dc.DrawLine(pen, a, b);
    }
}
