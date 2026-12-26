using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;

namespace Perch;

/// <summary>
/// Carries settings from Perch 1.x over to 2.0 once: looks were renamed (Digital → Card, Capsule → Slim…), their heights changed,
/// and the Spotify widget became part of Now Playing.
/// </summary>
static class Upgrade
{
    static readonly Dictionary<string, string> Any = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Capsule"] = "Slim", ["Compact"] = "Slim", ["Dock"] = "Slim", ["Prompt"] = "Slim",
        ["Terminal"] = "Card", ["Window"] = "Card", ["Bars"] = "Card", ["Meters"] = "Card", ["Digital"] = "Card", ["Grid"] = "Card", ["Tiles"] = "Card", ["Dark"] = "Card",
        ["Rings"] = "Large", ["Graph"] = "Large", ["Stacked"] = "Large", ["List"] = "Large", ["Forecast"] = "Large", ["Big"] = "Large", ["Cover"] = "Large",
        ["Numerals"] = "GlassNumerals", ["GlassTemp"] = "GlassNumerals", ["Paper"] = "Sticky",
    };

    static string Rename(string widget, string file)
    {
        var n = Path.GetFileNameWithoutExtension(file);
        if (widget.Equals("Spotify", StringComparison.OrdinalIgnoreCase) && n == "Big") return "Card.json";
        if (widget.Equals("Notes", StringComparison.OrdinalIgnoreCase) && n == "Minimal") return "Card.json";
        return Any.TryGetValue(n, out var to) ? to + ".json" : file;
    }

    /// <summary>Call before the new looks are copied in: notes how everything looks now. Returns the rest of the job, or null if there is none.</summary>
    public static Action? Prepare()
    {
        if (!AppSettings.Exists) return null;
        var s = AppSettings.Load();
        if (s.Version >= AppSettings.CurrentVersion) return null;
        try
        {
            File.Copy(Paths.Settings, Path.Combine(Paths.Root, "settings-1.x.json"), overwrite: true);
            var themes = Themes.Load();
            var shown = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var places = new Dictionary<string, Rect>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, st) in s.Skins)
            {
                var folder = Path.Combine(Paths.Skins, name);
                var looks = shown[name] = new(st.Looks, StringComparer.OrdinalIgnoreCase);
                foreach (var f in Themes.FoldersIn(folder))
                    if (!looks.ContainsKey(f)) looks[f] = Path.GetFileName(Themes.Looks(folder, f)[0].RelPath);
                if (st.Loaded && Peek(name, st, s, themes) is { } o) places[name] = Place(o, st);
            }
            return () =>
            {
                try { Finish(s, themes, shown, places); }
                catch (Exception ex) { Log.Error(ex, "carrying settings over to 2.0"); }
            };
        }
        catch (Exception ex) { Log.Error(ex, "reading 1.x settings"); return null; }
    }

    static void Finish(AppSettings s, List<ThemeInfo> themes, Dictionary<string, Dictionary<string, string>> shown, Dictionary<string, Rect> places)
    {
        // An edited Spotify look survives the update, and then stays a widget of its own.
        if (s.Skins.TryGetValue("Spotify", out var spotify) && !Themes.IsSkinFolder(Path.Combine(Paths.Skins, "Spotify")))
        {
            s.Skins.Remove("Spotify");
            if (spotify.Loaded)
            {
                foreach (var (f, file) in shown["Spotify"].ToList()) shown["Spotify"][f] = Rename("Spotify", file);
                s.Skins["NowPlaying"] = spotify;
                shown["NowPlaying"] = shown["Spotify"];
                if (places.Remove("Spotify", out var at)) places["NowPlaying"] = at;
            }
        }

        var boxes = new List<Layout.Box>();
        foreach (var (name, st) in s.Skins)
        {
            var folder = Path.Combine(Paths.Skins, name);
            if (shown.TryGetValue(name, out var looks))
                foreach (var (f, old) in looks)
                {
                    bool Has(string file) => File.Exists(Path.Combine(folder, f, file));
                    var file = Has(old) ? old : Rename(name, old); // still there: it kept its name, or the user edited it
                    if (Has(file)) st.Looks[f] = file; else st.Looks.Remove(f);
                }
            if (places.TryGetValue(name, out var was) && Peek(name, st, s, themes) is { } o)
                boxes.Add(new Layout.Box(name, was, new Size(Num(o, "width", 300), Num(o, "height", 140))));
        }
        var screens = Layout.Screens();
        if (!Layout.Restack(boxes, s.SnapGap, screens)) Layout.Arrange(boxes, s.SnapGap, screens);
        foreach (var b in boxes) { s.Skins[b.Name].X = Math.Round(b.At.X); s.Skins[b.Name].Y = Math.Round(b.At.Y); }
        s.Version = AppSettings.CurrentVersion;
        s.Save();
        Log.Info("settings carried over from 1.x");
    }

    static JsonObject? Peek(string name, SkinState st, AppSettings s, List<ThemeInfo> themes)
    {
        try
        {
            var theme = themes.FirstOrDefault(t => t.Id.Equals(st.Theme ?? s.Theme, StringComparison.OrdinalIgnoreCase)) ?? themes.FirstOrDefault();
            var folder = Path.Combine(Paths.Skins, name);
            return LookResolver.Resolve(folder, theme, themes, st.Looks, st.Look) is { } r ? Json.ParseFile(Path.Combine(folder, r.RelPath)) as JsonObject : null;
        }
        catch (Exception) { return null; }
    }

    static Rect Place(JsonObject o, SkinState st)
    {
        var wa = SystemParameters.WorkArea;
        double x = Num(o, "x", 40), y = Num(o, "y", 40);
        return new Rect(st.X ?? (x >= 0 ? wa.Left + x : wa.Right + x), st.Y ?? (y >= 0 ? wa.Top + y : wa.Bottom + y), Num(o, "width", 300), Num(o, "height", 140));
    }

    static double Num(JsonObject o, string key, double or) => o[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : or;
}
