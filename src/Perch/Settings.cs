using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Perch;

public sealed class SkinState
{
    public bool Loaded { get; set; }
    /// <summary>For skins without themes: which look file in the skin folder to use (null = skin.json).</summary>
    public string? Look { get; set; }
    /// <summary>Theme for just this widget (null = follow the global theme).</summary>
    public string? Theme { get; set; }
    /// <summary>Chosen sub-look per theme folder, e.g. "LiquidGlass" → "Analog.json".</summary>
    public Dictionary<string, string> Looks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public double? X { get; set; }
    public double? Y { get; set; }
    /// <summary>"desktop" (behind windows), "normal" or "topmost".</summary>
    public string Layer { get; set; } = "desktop";
    public bool Locked { get; set; }
    public double Opacity { get; set; } = 1;
    public bool ClickThrough { get; set; }
}

public sealed class AppSettings
{
    public bool Snap { get; set; } = true;
    public double SnapGap { get; set; } = 12;
    public string Editor { get; set; } = "notepad.exe";
    /// <summary>The theme every widget uses unless it has its own.</summary>
    public string Theme { get; set; } = Themes.DefaultId;
    /// <summary>Use Apple-style "clear" glass (more transparent, dimmed) instead of the frosted "regular" glass.</summary>
    public bool ClearGlass { get; set; }
    /// <summary>The one color for every widget: "#RRGGBB", "wallpaper", or "theme" for whatever the theme file says.</summary>
    public string Accent { get; set; } = Perch.Accent.Default;
    /// <summary>The same for the Terminal theme ("theme" = its green).</summary>
    public string TerminalAccent { get; set; } = Perch.Accent.FromTheme;
    /// <summary>The same for the other themes that come with a color of their own, by theme.</summary>
    public Dictionary<string, string> ThemeColors { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public FocusState Focus { get; set; } = new();

    internal string ColorOf(ThemeInfo? t) => Perch.Accent.IsMono(t) ? TerminalAccent : Perch.Accent.HasOwn(t) ? ThemeColors.GetValueOrDefault(t!.Id, Perch.Accent.FromTheme) : Accent;
    internal void SetColor(ThemeInfo? t, string choice)
    {
        if (Perch.Accent.IsMono(t)) TerminalAccent = choice;
        else if (Perch.Accent.HasOwn(t)) ThemeColors[t!.Id] = choice;
        else Accent = choice;
    }

    /// <summary>Settings from before this number are carried over once (see Upgrade.cs).</summary>
    public int Version { get; set; }
    public const int CurrentVersion = 2;
    /// <summary>"Hide all" is on.</summary>
    public bool Hidden { get; set; }
    /// <summary>The page the popup was on, and the widget whose options were open.</summary>
    public string? Page { get; set; }
    public string? OpenWidget { get; set; }
    public Dictionary<string, SkinState> Skins { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>The previous good save, used if settings.json can't be read.</summary>
    static string Backup => Paths.Settings + ".bak";
    string? written;

    public static bool Exists => File.Exists(Paths.Settings) || File.Exists(Backup);

    public static AppSettings Load() => Read(Paths.Settings, good: true) ?? Read(Backup) ?? new AppSettings();

    static AppSettings? Read(string file, bool good = false)
    {
        try
        {
            if (File.Exists(file))
            {
                var text = File.ReadAllText(file);
                var s = JsonSerializer.Deserialize<AppSettings>(text, Options);
                if (s != null)
                {
                    s.ThemeColors = new Dictionary<string, string>(s.ThemeColors ?? new(), StringComparer.OrdinalIgnoreCase);
                    s.Focus ??= new();
                    s.Skins = new Dictionary<string, SkinState>(s.Skins ?? new(), StringComparer.OrdinalIgnoreCase);
                    foreach (var st in s.Skins.Values)
                        st.Looks = new Dictionary<string, string>(st.Looks ?? new(), StringComparer.OrdinalIgnoreCase);
                    if (string.IsNullOrWhiteSpace(s.Theme)) s.Theme = Themes.DefaultId;
                    if (good) s.written = text;
                    return s;
                }
            }
        }
        catch (Exception ex) { Log.Error(ex, "loading " + Path.GetFileName(file)); }
        return null;
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, Options);
            if (json == written && File.Exists(Paths.Settings)) return;
            var tmp = Paths.Settings + ".tmp";
            using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write))
            {
                f.Write(System.Text.Encoding.UTF8.GetBytes(json));
                f.Flush(flushToDisk: true); // safe even if the power goes out right after
            }
            if (written != null && File.Exists(Paths.Settings)) File.Copy(Paths.Settings, Backup, overwrite: true); // it was read or written fine
            File.Move(tmp, Paths.Settings, overwrite: true);
            written = json;
        }
        catch (Exception ex) { Log.Error(ex, "saving settings.json"); }
    }
}
