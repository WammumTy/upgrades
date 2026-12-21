using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace Perch;

/// <summary>
/// A theme from Skins\_themes\Name.json: a uniform style (colors, materials, fonts) plus, in every skin folder,
/// a subfolder of the same name holding that theme's sub-looks (Skins\Clock\LiquidGlass\Analog.json, ...).
/// A theme can "extend" another to reuse its looks with different variables (e.g. Liquid Glass Clear).
/// </summary>
sealed class ThemeInfo
{
    public string Id { get; init; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public double Order { get; set; } = 100;
    public string? Extends { get; set; }
    public string File { get; init; } = "";
    /// <summary>Skin subfolders to look in for this theme's looks, most specific first.</summary>
    public List<string> LookFolders { get; } = new();
    /// <summary>This theme's variables, including the ones inherited from the theme it extends.</summary>
    public Dictionary<string, string> Vars { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal string? OwnLooks;
    internal JsonObject? OwnVars;
}

sealed record LookInfo(string RelPath, string Label, double Order);

static class Themes
{
    public const string DefaultId = "LiquidGlassDark";
    public static string Dir => Path.Combine(Paths.Skins, "_themes");

    /// <summary>Reads every theme file. Broken files are reported in <paramref name="errors"/> and skipped.</summary>
    public static List<ThemeInfo> Load(List<string>? errors = null)
    {
        var byId = new Dictionary<string, ThemeInfo>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(Dir))
        {
            foreach (var file in Directory.GetFiles(Dir, "*.json"))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (id.StartsWith('_')) continue;
                try
                {
                    if (Json.ParseFile(file) is not JsonObject o) throw new SkinException("must contain a JSON object { ... }");
                    var t = new ThemeInfo
                    {
                        Id = id,
                        File = file,
                        Name = Str(o, "name") ?? id,
                        Description = Str(o, "description") ?? "",
                        Extends = Str(o, "extends"),
                        OwnLooks = Str(o, "looks"),
                        OwnVars = o["variables"] as JsonObject,
                    };
                    if (o["order"] is JsonValue ov && ov.TryGetValue<double>(out var order)) t.Order = order;
                    byId[id] = t;
                }
                catch (Exception ex)
                {
                    errors?.Add($"{Path.GetFileName(file)}: {ex.Message}");
                    Log.Error(ex, "theme " + file);
                }
            }
        }

        foreach (var t in byId.Values)
        {
            // Walk the "extends" chain from the most basic theme up, so derived themes override their base.
            var chain = new List<ThemeInfo>();
            for (var cur = t; cur != null && !chain.Contains(cur); cur = cur.Extends != null && byId.TryGetValue(cur.Extends, out var b) ? b : null)
                chain.Add(cur);
            foreach (var c in Enumerable.Reverse(chain))
                if (c.OwnVars != null)
                    foreach (var kv in c.OwnVars) t.Vars[kv.Key] = Json.AsString(kv.Value);
            foreach (var c in chain)
            {
                var folder = c.OwnLooks ?? c.Id;
                if (!t.LookFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) t.LookFolders.Add(folder);
            }
        }

        return byId.Values.OrderBy(t => t.Order).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string? Str(JsonObject o, string key) =>
        o[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Trim().Length > 0 ? s.Trim() : null;

    /// <summary>
    /// The looks a skin offers in one folder: <paramref name="sub"/> = a theme folder ("LiquidGlass"),
    /// or null for looks sitting directly in the skin folder (skins that don't use themes).
    /// Ordered by each file's "order", then skin.json, then name.
    /// </summary>
    public static List<LookInfo> Looks(string skinFolder, string? sub)
    {
        var dir = sub == null ? skinFolder : Path.Combine(skinFolder, sub);
        var list = new List<LookInfo>();
        if (!Directory.Exists(dir)) return list;
        foreach (var path in Directory.GetFiles(dir, "*.json"))
        {
            var f = Path.GetFileName(path);
            if (f.StartsWith('_')) continue;
            bool isDefault = f.Equals("skin.json", StringComparison.OrdinalIgnoreCase);
            string label = isDefault ? "Default" : Path.GetFileNameWithoutExtension(f);
            double order = isDefault ? 0 : 50;
            try
            {
                if (Json.ParseFile(path) is JsonObject o)
                {
                    if (Str(o, "look") is string l) label = l;
                    if (o["order"] is JsonValue ov && ov.TryGetValue<double>(out var n)) order = n;
                }
            }
            catch { /* a broken file is still listed so it can be selected and fixed */ }
            list.Add(new LookInfo(sub == null ? f : Path.Combine(sub, f), label, order));
        }
        return list.OrderBy(l => l.Order).ThenBy(l => l.Label, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Theme subfolders present in a skin folder.</summary>
    public static IEnumerable<string> FoldersIn(string skinFolder) =>
        Directory.Exists(skinFolder)
            ? Directory.GetDirectories(skinFolder).Select(Path.GetFileName).OfType<string>()
                .Where(d => !d.StartsWith('_') && !d.StartsWith('.') && Directory.GetFiles(Path.Combine(skinFolder, d), "*.json").Any(f => !Path.GetFileName(f).StartsWith('_')))
            : Enumerable.Empty<string>();

    /// <summary>A skin folder is one with skin.json/looks of its own, or at least one theme subfolder of looks.</summary>
    public static bool IsSkinFolder(string folder) =>
        Looks(folder, null).Count > 0 || FoldersIn(folder).Any();
}

/// <summary>Which file a widget shows, and with which theme's variables.</summary>
sealed record ResolvedLook(ThemeInfo? Theme, string? Folder, string RelPath, List<LookInfo> Siblings);

static class LookResolver
{
    /// <summary>
    /// Picks the look for a skin: the chosen theme's folder if the skin has one, else the skin's own looks,
    /// else the first theme the skin does support. Within the folder, the remembered sub-look or the first one.
    /// </summary>
    public static ResolvedLook? Resolve(string skinFolder, ThemeInfo? theme, IReadOnlyList<ThemeInfo> all,
        IReadOnlyDictionary<string, string>? chosen, string? flatChoice)
    {
        if (theme != null && TryTheme(skinFolder, theme, chosen) is ResolvedLook r) return r;

        var flat = Themes.Looks(skinFolder, null);
        if (flat.Count > 0)
        {
            var pick = flat.FirstOrDefault(l => flatChoice != null && l.RelPath.Equals(flatChoice, StringComparison.OrdinalIgnoreCase)) ?? flat[0];
            return new ResolvedLook(theme, null, pick.RelPath, flat);
        }

        foreach (var t in all)
            if (TryTheme(skinFolder, t, chosen) is ResolvedLook r2) return r2;

        // Theme folders that no theme file claims (e.g. a theme you deleted): still usable.
        foreach (var f in Themes.FoldersIn(skinFolder))
        {
            var looks = Themes.Looks(skinFolder, f);
            if (looks.Count > 0) return new ResolvedLook(null, f, Pick(looks, f, chosen).RelPath, looks);
        }
        return null;
    }

    static ResolvedLook? TryTheme(string skinFolder, ThemeInfo t, IReadOnlyDictionary<string, string>? chosen)
    {
        foreach (var f in t.LookFolders)
        {
            var looks = Themes.Looks(skinFolder, f);
            if (looks.Count > 0) return new ResolvedLook(t, f, Pick(looks, f, chosen).RelPath, looks);
        }
        return null;
    }

    static LookInfo Pick(List<LookInfo> looks, string folder, IReadOnlyDictionary<string, string>? chosen)
    {
        if (chosen != null && chosen.TryGetValue(folder, out var file))
        {
            var hit = looks.FirstOrDefault(l => Path.GetFileName(l.RelPath).Equals(file, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
        }
        return looks[0];
    }
}
