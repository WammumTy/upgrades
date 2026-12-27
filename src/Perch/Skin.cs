using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;

namespace Perch;

/// <summary>A loaded skin.json: its measures (data) and elements (visuals).</summary>
sealed class Skin
{
    public string Name { get; }
    public string Folder { get; }
    public string Title { get; private set; } = "";
    public double Width { get; private set; } = 200;
    public double Height { get; private set; } = 100;
    public int UpdateMs { get; private set; } = 1000;
    public bool AutoLoad { get; private set; }
    public double? DefaultX { get; private set; }
    public double? DefaultY { get; private set; }
    public bool IsError { get; private set; }
    public Dictionary<string, Measure> Measures { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<Element> Elements { get; } = new();

    Brush? bgFill;
    Pen? bgPen;
    double bgRadius;
    PanelTrim? trim;
    static readonly Brush HitBrush = Palette.Brush(Color.FromArgb(1, 0, 0, 0));

    Skin(string name, string folder, string file) { Name = name; Folder = folder; File = file; }

    /// <summary>The JSON file this skin was loaded from (a look, possibly inside a theme folder).</summary>
    public string File { get; }

    /// <summary>The look's display name ("look" in the file, else the file name).</summary>
    public string Look { get; private set; } = "";

    /// <summary>The theme whose variables this skin was built with (null for none).</summary>
    public ThemeInfo? Theme { get; private set; }

    /// <summary>The glass background, if the look uses "material": "glass".</summary>
    public GlassPanel? GlassBackground { get; private set; }

    /// <summary>True if anything in this skin is made of glass and needs to see what's behind the widget.</summary>
    public bool UsesGlass { get; private set; }

    /// <summary>Where this widget sits on the wallpaper (set by its window, or by --snapshot).</summary>
    public Backdrop? Backdrop { get; set; }

    internal void NoteGlass() => UsesGlass = true;

    /// <summary>Shows weather but no location has been picked yet.</summary>
    public bool NeedsLocation => Measures.Values.Any(m => m is WeatherMeasure { NeedsLocation: true });
    /// <summary>Shows a Discord server but none has been picked yet, or it shares nothing.</summary>
    /// <summary>What a click does while the widget still has to be set up (a date, a folder…), or null.</summary>
    public string? SetupAction => Measures.Values.Select(m => m.SetupAction).FirstOrDefault(a => a != null);
    public bool Animating => Elements.Any(e => e.Animating);
    public bool NeedsServer => Measures.Values.Any(m => m is DiscordMeasure { NeedsServer: true });

    /// <summary>Loads one look. <paramref name="relPath"/> is relative to the skin folder, e.g. "LiquidGlass\Analog.json".</summary>
    public static Skin Load(string folder, IReadOnlyDictionary<string, string> vars, string relPath, ThemeInfo? theme = null)
    {
        var name = Path.GetFileName(folder);
        var file = Path.Combine(folder, relPath);
        var fileName = Path.GetFileName(file);
        if (!System.IO.File.Exists(file)) throw new SkinException($"{relPath} not found in {folder}");
        if (Json.ParseFile(file) is not JsonObject root) throw new SkinException($"{fileName} must contain a JSON object {{ ... }}");
        var skin = new Skin(name, folder, file) { Theme = theme };
        skin.Build(root, vars);
        return skin;
    }
    /// <summary>A red widget explaining why a skin failed to load, so mistakes are easy to fix.</summary>
    public static Skin Error(string name, string folder, string message, IReadOnlyDictionary<string, string> theme, string? file = null)
    {
        var root = new JsonObject
        {
            ["title"] = name,
            ["width"] = 340,
            ["height"] = 132,
            ["background"] = new JsonObject { ["color"] = "#EE3A1C1F", ["radius"] = 12, ["border"] = "#99FF7B7B" },
            ["elements"] = new JsonArray(
                new JsonObject { ["type"] = "text", ["x"] = 16, ["y"] = 12, ["w"] = 308, ["text"] = $"\u26A0  {name} could not load", ["size"] = 14, ["weight"] = "semibold", ["color"] = "#FFFFC2C2" },
                new JsonObject { ["type"] = "text", ["x"] = 16, ["y"] = 38, ["w"] = 308, ["h"] = 62, ["wrap"] = true, ["text"] = message, ["size"] = 12, ["color"] = "#F2FFFFFF" },
                new JsonObject { ["type"] = "text", ["x"] = 16, ["y"] = 106, ["text"] = $"Fix {Path.GetFileName(file ?? "skin.json")} and save \u2013 it reloads automatically.", ["size"] = 11, ["color"] = "#99FFFFFF" }),
        };
        var skin = new Skin(name, folder, file ?? Path.Combine(folder, "skin.json")) { IsError = true };
        skin.Build(root, theme);
        return skin;
    }

    public static bool PeekAutoLoad(string file)
    {
        try
        {
            return Json.ParseFile(file) is JsonObject o &&
                   o["autoLoad"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        }
        catch { return false; }
    }
    void Build(JsonObject root, IReadOnlyDictionary<string, string> theme)
    {
        var vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in theme) vars[kv.Key] = kv.Value;
        // _variables.json in the skin folder is shared by all of the skin's looks (e.g. the weather location);
        // one inside a theme folder is shared by that theme's looks.
        var lookDir = Path.GetDirectoryName(File) ?? Folder;
        foreach (var dir in lookDir.Equals(Folder, StringComparison.OrdinalIgnoreCase) ? new[] { Folder } : new[] { Folder, lookDir })
        {
            var shared = Path.Combine(dir, "_variables.json");
            if (!System.IO.File.Exists(shared)) continue;
            if (Json.ParseFile(shared) is not JsonObject so) throw new SkinException("_variables.json must contain a JSON object { ... }");
            foreach (var kv in so) vars[kv.Key] = Json.AsString(kv.Value);
        }
        if (root["variables"] is JsonObject vo)
            foreach (var kv in vo) vars[kv.Key] = Json.AsString(kv.Value);

        var p = new Props(root, vars, "skin.json", Folder);
        Width = Math.Clamp(p.Num("width", 200), 10, 4000);
        Height = Math.Clamp(p.Num("height", 100), 10, 4000);
        vars["width"] = Width.ToString(CultureInfo.InvariantCulture);
        vars["height"] = Height.ToString(CultureInfo.InvariantCulture);

        Title = p.Str("title", Name) ?? Name;
        Look = p.Str("look") ?? (Path.GetFileName(File).Equals("skin.json", StringComparison.OrdinalIgnoreCase) ? "Default" : Path.GetFileNameWithoutExtension(File));
        UpdateMs = (int)Math.Clamp(p.Num("updateMs", 1000), 50, 60000);
        AutoLoad = p.Bool("autoLoad", false);
        DefaultX = p.NumOpt("x");
        DefaultY = p.NumOpt("y");

        if (p.Child("background") is Props bg)
        {
            bgRadius = bg.Num("radius", 12);
            trim = PanelTrim.From(bg);
            if ((bg.Str("material") ?? "").Equals("glass", StringComparison.OrdinalIgnoreCase))
            {
                GlassBackground = new GlassPanel(GlassStyle.From(bg, false, 0), bgRadius);
                UsesGlass = true;
            }
            else if (bg.GetColor("color") is Color c) bgFill = Palette.Fill(c, bg.GetColor("color2"), bg.Num("gradientAngle", 90));
            if ((bg.GetColor("border") ?? bg.GetColor("stroke")) is Color bc)
            {
                bgPen = new Pen(Palette.Brush(bc), bg.Num("borderWidth", 1));
                bgPen.Freeze();
            }
        }

        if (root["measures"] is JsonObject mo)
        {
            foreach (var kv in mo)
            {
                if (kv.Value is not JsonObject o) throw new SkinException($"measure \"{kv.Key}\" must be an object like {{ \"type\": \"cpu\" }}");
                var mp = p.For(o, $"measure \"{kv.Key}\"");
                var m = Perch.Measure.Create(kv.Key, mp);
                m.Setup(kv.Key, mp, this);
                m.Signature = Vars.Expand(o.ToJsonString(), vars);
                Measures[kv.Key] = m;
            }
        }

        if (root["elements"] is JsonArray ea)
        {
            for (int i = 0; i < ea.Count; i++)
            {
                if (ea[i] is not JsonObject o) throw new SkinException($"element #{i + 1} must be an object");
                var type = Json.AsString(o["type"]);
                var el = Element.Create(p.For(o, $"element #{i + 1} ({type})"));
                if (el.IsGlass) UsesGlass = true;
                foreach (var r in el.MeasureRefs)
                    if (!Measures.ContainsKey(r))
                        throw new SkinException($"element #{i + 1} ({type}) uses measure \"{r}\" which isn't defined in \"measures\"");
                Elements.Add(el);
            }
        }
    }

    public Measure? Measure(string name) => Measures.TryGetValue(name, out var m) ? m : null;

    /// <summary>Takes over the measures of the look this one replaces, so graphs keep their history and nothing is fetched twice.</summary>
    public void TakeData(Skin from)
    {
        foreach (var (name, m) in Measures.ToList())
        {
            if (!from.Measures.TryGetValue(name, out var old) || old.Signature != m.Signature || old.Error != null) continue;
            from.Measures.Remove(name);
            m.Dispose();
            old.MoveTo(this);
            Measures[name] = old;
        }
    }

    /// <summary>Returns true if there may be something new to draw.</summary>
    public bool Update(bool force)
    {
        long now = Environment.TickCount64;
        bool news = force || UpdateMs >= 200; // only the fast widgets are worth skipping
        foreach (var m in Measures.Values) news |= m.Tick(now, force);
        return news;
    }

    public void Render(DrawingContext dc, RenderContext rc, Element? hovered)
    {
        // Nearly invisible fill so the whole widget can be grabbed, not just its drawn pixels.
        dc.DrawRectangle(HitBrush, null, new Rect(0, 0, Width, Height));
        GlassBackground?.Render(dc, Width, Height, Backdrop);
        if (bgFill != null || bgPen != null)
        {
            double half = (bgPen?.Thickness ?? 0) / 2 + (trim?.Inset ?? 0);
            var r = new Rect(half, half, Width - 2 * half, Height - 2 * half);
            trim?.Below(dc, r, bgRadius);
            dc.DrawRoundedRectangle(bgFill, bgPen, r, bgRadius, bgRadius);
            trim?.Above(dc, r, bgRadius);
        }
        foreach (var el in Elements)
        {
            try
            {
                if (!el.IsVisible(this)) { el.Bounds = Rect.Empty; continue; }
                el.Render(dc, rc, ReferenceEquals(el, hovered));
            }
            catch (Exception ex)
            {
                if (!el.Failed) { el.Failed = true; Log.Error(ex, $"{Name}: drawing element"); }
            }
        }
    }

    public Element? HitTest(Point p)
    {
        for (int i = Elements.Count - 1; i >= 0; i--)
        {
            var e = Elements[i];
            if ((e.OnClick != null || e.Tooltip != null) && !e.Bounds.IsEmpty && e.Bounds.Contains(p)) return e;
        }
        return null;
    }

    public void Dispose()
    {
        foreach (var m in Measures.Values)
        {
            try { m.Dispose(); } catch { }
        }
    }
}
