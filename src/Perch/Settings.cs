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
    public Dictionary<string, SkinState> Skins { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static bool Exists => File.Exists(Paths.Settings);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(Paths.Settings))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(Paths.Settings), Options);
                if (s != null)
                {
                    s.Skins = new Dictionary<string, SkinState>(s.Skins ?? new(), StringComparer.OrdinalIgnoreCase);
                    foreach (var st in s.Skins.Values)
                        st.Looks = new Dictionary<string, string>(st.Looks ?? new(), StringComparer.OrdinalIgnoreCase);
                    if (string.IsNullOrWhiteSpace(s.Theme)) s.Theme = Themes.DefaultId;
                    return s;
                }
            }
        }
        catch (Exception ex) { Log.Error(ex, "loading settings.json"); }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var tmp = Paths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
            File.Move(tmp, Paths.Settings, overwrite: true);
        }
        catch (Exception ex) { Log.Error(ex, "saving settings.json"); }
    }
}
