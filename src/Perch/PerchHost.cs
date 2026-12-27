using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Perch;

/// <summary>Owns the skin windows, the tray icon, settings and the skins-folder watcher.</summary>
sealed class PerchHost(Application app)
{
    readonly Dictionary<string, SkinWindow> windows = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> pendingPaths = new(StringComparer.OrdinalIgnoreCase);
    Dictionary<string, string> baseVars = new(StringComparer.OrdinalIgnoreCase);
    List<ThemeInfo> themes = new();
    WF.NotifyIcon? tray;
    WF.ContextMenuStrip? trayMenu, skinMenu;
    FileSystemWatcher? watcher;
    DispatcherTimer? fsTimer, saveTimer;
    bool exiting;

    public AppSettings Settings { get; private set; } = new();

    static readonly Dictionary<string, string> DefaultTheme = new(StringComparer.OrdinalIgnoreCase)
    {
        ["accent"] = "#64D2FF",
        ["accent2"] = "#B9EBFF",
        ["warn"] = "#FF6B6B",
        ["text"] = "#F4F6FA",
        ["dim"] = "#A6D5DCE6",
        ["faint"] = "#22FFFFFF",
        ["hover"] = "#3DFFFFFF",
        ["panel"] = "#C8121418",
        ["border"] = "#1FFFFFFF",
        ["font"] = "Segoe UI Variable Display, Segoe UI",
        ["icons"] = "Segoe Fluent Icons, Segoe MDL2 Assets",
        ["glass"] = "#38FFFFFF",
        ["glass2"] = "#14FFFFFF",
        ["glassBorder"] = "#59FFFFFF",
        ["term"] = "#F20A0F0B",
        ["termBorder"] = "#4439FF14",
        ["termText"] = "#39FF14",
        ["termDim"] = "#9939FF14",
        ["termFaint"] = "#2639FF14",
        ["mono"] = "Cascadia Mono, Consolas",
    };

    // ---------------------------------------------------------------- lifecycle

    public void Start()
    {
        Directory.CreateDirectory(Paths.Skins);
        bool firstRun = !AppSettings.Exists;
        Settings = AppSettings.Load();
        Settings.Version = AppSettings.CurrentVersion;
        FocusTimer.Attach(Settings.Focus, SaveSoon, (title, text) => Notify(title, text));
        LoadTheme();
        CreateTray();
        WallpaperBackdrop.Changed += () =>
        {
            foreach (var w in windows.Values) w.UpdateBackdrop();
            if (AccentChoice == Accent.Wallpaper) ReloadAll();
        };

        foreach (var name in SkinFolders())
        {
            if (!Settings.Skins.TryGetValue(name, out var st))
            {
                st = new SkinState();
                var r = Resolve(name, st);
                st.Loaded = r != null && Skin.PeekAutoLoad(Path.Combine(Paths.Skins, name, r.RelPath));
                Settings.Skins[name] = st;
            }
            if (st.Loaded) LoadSkin(name);
        }

        SystemEvents.DisplaySettingsChanged += (_, _) => app.Dispatcher.BeginInvoke(ScreensChanged);
        StartWatcher();
        SaveSoon();
        Log.Info($"Perch started with {windows.Count} widget(s) from {Paths.Skins}");

        if (firstRun) OpenPerch();
        else if (windows.Count == 0) Notify("Perch is running", "No widgets are on. Click this icon to pick some.");
        else if (Hidden) Notify("Your widgets are hidden", "Click this icon and choose Show all to bring them back.");
    }

    public void Shutdown()
    {
        if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
        watcher?.Dispose();
        Settings.Save();
    }

    /// <summary>Windows is shutting down or signing out: save now, and don't take the closing windows for widgets being turned off.</summary>
    public void EndSession()
    {
        exiting = true;
        Settings.Save();
    }

    DispatcherTimer? screensTimer;

    /// <summary>A monitor came, went or changed: put every widget back where it was saved, if that place exists again.</summary>
    void ScreensChanged()
    {
        if (screensTimer == null)
        {
            screensTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) }; // Windows moves windows around itself first
            screensTimer.Tick += (_, _) => { screensTimer.Stop(); if (!exiting) foreach (var w in windows.Values) w.Place(); };
        }
        screensTimer.Stop();
        screensTimer.Start();
    }

    public void Exit()
    {
        exiting = true;
        perchWindow?.Close();
        Settings.Save();
        foreach (var w in windows.Values.ToList()) w.CloseQuietly();
        windows.Clear();
        app.Shutdown();
    }

    // ---------------------------------------------------------------- skins

    public static List<string> SkinFolders()
    {
        if (!Directory.Exists(Paths.Skins)) return new();
        return Directory.GetDirectories(Paths.Skins)
            .Select(Path.GetFileName)
            .OfType<string>()
            .Where(n => !n.StartsWith('_') && !n.StartsWith('.') && Themes.IsSkinFolder(Path.Combine(Paths.Skins, n)))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public SkinState StateFor(string name)
    {
        if (!Settings.Skins.TryGetValue(name, out var st)) Settings.Skins[name] = st = new SkinState();
        return st;
    }

    /// <summary>Built-in defaults overlaid with Skins\_theme.json: the variables every theme starts from.</summary>
    public static Dictionary<string, string> BaseVariables()
    {
        var d = new Dictionary<string, string>(DefaultTheme, StringComparer.OrdinalIgnoreCase);
        if (File.Exists(Paths.Theme) && Json.ParseFile(Paths.Theme) is JsonObject o)
            foreach (var kv in o) d[kv.Key] = Json.AsString(kv.Value);
        return d;
    }

    /// <summary>The variables a skin is built with under a theme.</summary>
    public static Dictionary<string, string> VariablesFor(IReadOnlyDictionary<string, string> baseVars, ThemeInfo? t, AppSettings settings)
    {
        var d = new Dictionary<string, string>(baseVars, StringComparer.OrdinalIgnoreCase);
        if (t != null) foreach (var kv in t.Vars) d[kv.Key] = kv.Value;
        if (settings.ClearGlass) d["glassVariant"] = "clear";
        Accent.Apply(d, t, settings.ColorOf(t));
        return d;
    }

    void LoadTheme()
    {
        try { baseVars = BaseVariables(); }
        catch (Exception ex)
        {
            baseVars = new Dictionary<string, string>(DefaultTheme, StringComparer.OrdinalIgnoreCase);
            Log.Error(ex, "_theme.json");
            Notify("Theme file has an error", ex.Message, warning: true);
        }
        var errors = new List<string>();
        themes = Themes.Load(errors);
        if (errors.Count > 0) Notify("A theme file has an error", string.Join("\n", errors), warning: true);
        Ui.Apply(VariablesFor(baseVars, CurrentTheme, Settings));
        if (tray != null) { var old = tray.Icon; tray.Icon = Menus.CreateTrayIcon(); old?.Dispose(); }
    }

    ThemeInfo? FindTheme(string? id) =>
        id == null ? null : themes.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    /// <summary>The theme a widget follows: its own choice, else the global one, else the first theme.</summary>
    ThemeInfo? ThemeOf(SkinState st) => FindTheme(st.Theme) ?? FindTheme(Settings.Theme) ?? themes.FirstOrDefault();

    ResolvedLook? Resolve(string name, SkinState st) =>
        LookResolver.Resolve(Path.Combine(Paths.Skins, name), ThemeOf(st), themes, st.Looks, st.Look);
    public void LoadSkin(string name, bool fresh = false)
    {
        var folder = Path.Combine(Paths.Skins, name);
        var state = StateFor(name);
        state.Loaded = true;

        var look = Resolve(name, state);
        var vars = VariablesFor(baseVars, look?.Theme ?? ThemeOf(state), Settings);

        Skin skin;
        try
        {
            if (look == null) throw new SkinException($"No looks found in {folder}");
            skin = Skin.Load(folder, vars, look.RelPath, look.Theme);
        }
        catch (Exception ex)
        {
            Log.Error(ex, $"loading skin {name} ({look?.RelPath})");
            var msg = ex is SkinException or JsonException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
            skin = Skin.Error(name, folder, msg, vars, look != null ? Path.Combine(folder, look.RelPath) : null);
        }

        if (windows.TryGetValue(name, out var old)) old.Swap(skin, keepData: !fresh); // in place: no flicker, graphs keep their history
        else
        {
            var w = new SkinWindow(this, skin, state);
            windows[name] = w;
            if (!Hidden) w.Show();
        }
        SaveSoon();
    }

    public void UnloadSkin(string name)
    {
        if (windows.Remove(name, out var w)) w.CloseQuietly();
        StateFor(name).Loaded = false;
        SaveSoon();
        Changed?.Invoke();
    }

    public void SetLook(string name, ResolvedLook current, LookInfo pick)
    {
        var st = StateFor(name);
        if (current.Folder != null)
        {
            var file = Path.GetFileName(pick.RelPath);
            st.Looks[current.Folder] = file;
            UseIn(name, st, file); // the same size in the other themes too
        }
        else st.Look = pick.RelPath.Equals("skin.json", StringComparison.OrdinalIgnoreCase) ? null : pick.RelPath;
        if (windows.ContainsKey(name)) Relayout(() => LoadSkin(name));
        SaveSoon();
        Changed?.Invoke();
    }

    static void UseIn(string name, SkinState st, string file)
    {
        var folder = Path.Combine(Paths.Skins, name);
        foreach (var f in Themes.FoldersIn(folder))
            if (File.Exists(Path.Combine(folder, f, file))) st.Looks[f] = file;
    }

    /// <summary>Menu items for every sub-look of the widget's current theme, the shown one checked.</summary>
    IEnumerable<WF.ToolStripItem> LookItems(string name)
    {
        var r = Resolve(name, StateFor(name));
        if (r == null) yield break;
        bool loaded = windows.ContainsKey(name);
        foreach (var l in r.Siblings)
        {
            var pick = l;
            yield return Menus.Item(l.Label, () => SetLook(name, r, pick), loaded && l.RelPath.Equals(r.RelPath, StringComparison.OrdinalIgnoreCase));
        }
    }

    void SetGlobalTheme(string id)
    {
        Settings.Theme = id;
        foreach (var st in Settings.Skins.Values) st.Theme = null; // a global pick makes every widget match
        SaveSoon();
        ReloadAll();
    }

    void ToggleSkin(string name)
    {
        if (windows.ContainsKey(name)) { UnloadSkin(name); return; }
        if (Hidden) SetHidden(false);
        LoadSkin(name);
        Changed?.Invoke();
    }

    void ReloadAll() => Reload(false);

    void Reload(bool fresh)
    {
        LoadTheme();
        Relayout(() => { foreach (var name in windows.Keys.ToList()) LoadSkin(name, fresh); });
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- what the Perch window uses

    PerchWindow? perchWindow;

    /// <summary>Something the Perch window shows has changed.</summary>
    public event Action? Changed;

    public bool Hidden { get => Settings.Hidden; private set => Settings.Hidden = value; }
    public int OnCount => windows.Count;
    public IReadOnlyList<ThemeInfo> ThemeList => themes;
    public ThemeInfo? CurrentTheme => FindTheme(Settings.Theme) ?? themes.FirstOrDefault();
    public string AccentChoice => Settings.ColorOf(CurrentTheme);
    public Color AccentColor => Accent.Resolve(AccentChoice, CurrentTheme, CurrentTheme?.Vars ?? baseVars);

    public void OpenPerch(string? widget = null, SD.Point? near = null)
    {
        if (perchWindow is not { Leaving: false })
        {
            var w = perchWindow = new PerchWindow(this, near);
            w.Closed += (_, _) =>
            {
                popupGone = Environment.TickCount64;
                if (perchWindow == w) perchWindow = null;
            };
            if (widget != null) w.Go("Widgets", widget);
            w.Show();
        }
        else if (widget != null) perchWindow.Go("Widgets", widget);
        perchWindow!.Activate();
    }

    long popupGone;
    bool wasOpen;

    /// <summary>"NowPlaying" → "Now Playing".</summary>
    public static string DisplayName(string name) => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");

    public bool IsOn(string name) => windows.ContainsKey(name);
    public ResolvedLook? LookOf(string name) => Resolve(name, StateFor(name));
    public void Toggle(string name) => ToggleSkin(name);
    public void RefreshAll() => Reload(true);

    /// <summary>A widget that isn't on the desktop, for previews. Without a look: its Card in that theme.</summary>
    public Skin MakeSkin(string name, string? look, ThemeInfo? theme)
    {
        var folder = Path.Combine(Paths.Skins, name);
        var vars = VariablesFor(baseVars, theme, Settings);
        try
        {
            look ??= LookResolver.Resolve(folder, theme, themes, null, null)?.RelPath ?? throw new SkinException("No looks found");
            return Skin.Load(folder, vars, look, theme);
        }
        catch (Exception ex) { return Skin.Error(name, folder, ex.Message, vars); }
    }

    /// <summary>Applies a widget's lock, layer, opacity and mouse setting.</summary>
    public void ApplyState(string name)
    {
        if (windows.TryGetValue(name, out var w))
        {
            w.ApplyLayer();
            w.ApplyClickThrough();
            w.Opacity = Math.Clamp(w.State.Opacity, 0.05, 1);
        }
        SaveSoon();
        Changed?.Invoke();
    }

    public void SetTheme(string id) => SetGlobalTheme(id);

    public void SetAccent(string choice)
    {
        Settings.SetColor(CurrentTheme, choice);
        SaveSoon();
        ReloadAll();
    }

    public void SetClearGlass(bool on)
    {
        Settings.ClearGlass = on;
        SaveSoon();
        ReloadAll();
    }

    /// <summary>The look every widget on the desktop has, or null if they differ.</summary>
    public string? CommonLook()
    {
        var looks = windows.Values.Where(w => w.Skin.Theme != null && !w.Skin.IsError).Select(w => Path.GetFileNameWithoutExtension(w.Skin.File)).Distinct().ToList();
        return looks.Count == 1 ? looks[0] : null;
    }

    /// <summary>Slim, Card or Large for every widget.</summary>
    public void SetSize(string look)
    {
        foreach (var name in SkinFolders()) UseIn(name, StateFor(name), look + ".json");
        if (!Relayout(() => { foreach (var name in windows.Keys.ToList()) LoadSkin(name); })) ArrangeNeatly();
        SaveSoon();
        Changed?.Invoke();
    }

    public void ArrangeNeatly()
    {
        var boxes = windows.Select(w => new Layout.Box(w.Key, w.Value.Area, w.Value.Area.Size)).ToList();
        if (boxes.Count == 0) return;
        Layout.Arrange(boxes, Settings.SnapGap, Layout.Screens());
        foreach (var b in boxes) windows[b.Name].MoveTo(b.At);
        SaveSoon();
    }

    /// <summary>Runs something that may change widget heights, then keeps stacked widgets stacked. False if they no longer fit.</summary>
    bool Relayout(Action change)
    {
        var before = windows.ToDictionary(w => w.Key, w => w.Value.Area);
        change();
        var boxes = windows.Where(w => before.ContainsKey(w.Key)).Select(w => new Layout.Box(w.Key, before[w.Key], w.Value.Area.Size)).ToList();
        if (boxes.All(b => b.Was.Size == b.Size)) return true;
        bool fits = Layout.Restack(boxes, Settings.SnapGap, Layout.Screens());
        foreach (var b in boxes) if (b.At != b.Was.Location) windows[b.Name].MoveTo(b.At);
        return fits;
    }

    public bool AllLocked => windows.Count > 0 && windows.Values.All(w => w.State.Locked);

    public void LockAll(bool on)
    {
        foreach (var st in Settings.Skins.Values) st.Locked = on;
        SaveSoon();
    }

    public void SetHidden(bool hide)
    {
        Hidden = hide;
        foreach (var w in windows.Values)
            if (hide) w.Hide();
            else { w.Show(); w.ApplyLayer(); }
        SaveSoon();
        Changed?.Invoke();
    }

    public string? WeatherPlace()
    {
        try
        {
            var file = Path.Combine(Paths.Skins, "Weather", "_variables.json");
            return File.Exists(file) && Json.ParseFile(file) is JsonObject o && Json.AsString(o["latitude"]).Length > 0 ? Json.AsString(o["place"]) : null;
        }
        catch (Exception) { return null; }
    }

    public string? DiscordServer()
    {
        try
        {
            var file = Path.Combine(Paths.Skins, "Discord", "_variables.json");
            return File.Exists(file) && Json.ParseFile(file) is JsonObject o && DiscordServers.IsId(Json.AsString(o["server"])) ? Json.AsString(o["serverName"]) is { Length: > 0 } n ? n : "Set" : null;
        }
        catch (Exception) { return null; }
    }

    public void ResetPositions()
    {
        foreach (var st in Settings.Skins.Values) { st.X = null; st.Y = null; }
        LoadTheme();
        foreach (var name in windows.Keys.ToList()) { LoadSkin(name); windows[name].Place(); }
        SaveSoon();
    }

    /// <summary>A window closed without us asking: Alt+F4 means unload; otherwise (e.g. Explorer restarted) bring it back.</summary>
    public void OnWindowLost(SkinWindow w, bool userClosed)
    {
        if (exiting || !windows.TryGetValue(w.SkinName, out var current) || current != w) return;
        windows.Remove(w.SkinName);
        if (userClosed) { StateFor(w.SkinName).Loaded = false; SaveSoon(); Changed?.Invoke(); return; }
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        t.Tick += (_, _) => { t.Stop(); if (!exiting && !windows.ContainsKey(w.SkinName)) LoadSkin(w.SkinName); };
        t.Start();
    }

    public void CreateSkin()
    {
        int n = 1;
        string name;
        do { name = n == 1 ? "MySkin" : $"MySkin{n}"; n++; } while (Directory.Exists(Path.Combine(Paths.Skins, name)));
        var folder = Path.Combine(Paths.Skins, name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "skin.json"), NewSkinTemplate);
        LoadSkin(name);
        Changed?.Invoke();
        OpenInEditor(Path.Combine(folder, "skin.json"));
    }

    const string NewSkinTemplate = """
        {
          // Your new Perch widget. Save this file and the widget updates instantly.
          // Full reference: README.md next to Perch.exe.
          "title": "My Widget",
          "width": 260,
          "height": 120,
          "background": { "color": "$panel", "radius": 14, "border": "$border" },

          "measures": {
            "cpu":  { "type": "cpu" },
            "time": { "type": "time" }
          },

          "elements": [
            { "type": "text", "x": 18, "y": 14, "text": "Hello from Perch", "size": 16, "weight": "semibold" },
            { "type": "text", "x": 18, "y": 40, "text": "{time:dddd, h:mm tt}", "color": "$dim" },
            { "type": "text", "x": "$width - 18", "y": 64, "align": "right", "text": "CPU {cpu:0}%", "size": 12, "color": "$dim" },
            { "type": "bar", "x": 18, "y": 88, "w": "$width - 36", "h": 8, "measure": "cpu", "warnAt": 90 }
          ]
        }
        """;

    // ---------------------------------------------------------------- positions

    public Point InitialPosition(Skin s, SkinState st)
    {
        if (st.X is double x && st.Y is double y && OnAnyScreen(new Rect(x, y, s.Width, s.Height)))
            return KeepOnScreen(new Rect(x, y, s.Width, s.Height));
        var wa = SystemParameters.WorkArea;
        int cascade = windows.Count % 8;
        double px = s.DefaultX is double dx ? (dx >= 0 ? wa.Left + dx : wa.Right + dx) : wa.Left + 40 + 30 * cascade;
        double py = s.DefaultY is double dy ? (dy >= 0 ? wa.Top + dy : wa.Bottom + dy) : wa.Top + 40 + 30 * cascade;
        px = Math.Clamp(px, wa.Left, Math.Max(wa.Left, wa.Right - s.Width));
        py = Math.Clamp(py, wa.Top, Math.Max(wa.Top, wa.Bottom - s.Height));
        var taken = windows.Values.Where(w => w.State != st && w.State.X != null).Select(w => w.Area).ToList();
        var spot = Layout.FreeSpot(new Rect(px, py, s.Width, s.Height), taken, wa, Settings.SnapGap);
        if (st.X == null || st.Y == null)
        {
            st.X = Math.Round(spot.X); // remember it, so it stays there when other widgets come and go
            st.Y = Math.Round(spot.Y);
        }
        // else it belongs on a monitor that isn't connected right now: only borrow this spot
        return spot;
    }

    /// <summary>Nudges a widget fully inside the screen it's mostly on (e.g. after switching to a bigger look).</summary>
    static Point KeepOnScreen(Rect r)
    {
        double k = SystemParameters.PrimaryScreenWidth / Math.Max(1, WF.Screen.PrimaryScreen?.Bounds.Width ?? 1);
        Rect best = Rect.Empty;
        double bestArea = 0;
        foreach (var sc in WF.Screen.AllScreens)
        {
            var wa = new Rect(sc.WorkingArea.X * k, sc.WorkingArea.Y * k, sc.WorkingArea.Width * k, sc.WorkingArea.Height * k);
            var i = Rect.Intersect(r, wa);
            double area = i.IsEmpty ? 0 : i.Width * i.Height;
            if (area > bestArea) { bestArea = area; best = wa; }
        }
        if (best.IsEmpty) return r.Location;
        double x = Math.Clamp(r.X, best.Left, Math.Max(best.Left, best.Right - r.Width));
        double y = Math.Clamp(r.Y, best.Top, Math.Max(best.Top, best.Bottom - r.Height));
        return new Point(x, y);
    }

    static bool OnAnyScreen(Rect r)
    {
        double k = SystemParameters.PrimaryScreenWidth / Math.Max(1, WF.Screen.PrimaryScreen?.Bounds.Width ?? 1);
        foreach (var sc in WF.Screen.AllScreens)
        {
            var wa = sc.WorkingArea;
            var i = Rect.Intersect(r, new Rect(wa.X * k, wa.Y * k, wa.Width * k, wa.Height * k));
            if (!i.IsEmpty && i.Width >= 40 && i.Height >= 30) return true;
        }
        return false;
    }

    /// <summary>Snap a dragged widget to screen edges and to other widgets. Hold Shift to place freely.</summary>
    public (double, double) Snap(SkinWindow w, double l, double t, Native.POINT cursor)
    {
        if (!Settings.Snap || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return (l, t);
        const double threshold = 12;
        double gap = Settings.SnapGap;
        var dpi = VisualTreeHelper.GetDpi(w);
        var wa = WF.Screen.FromPoint(new SD.Point(cursor.X, cursor.Y)).WorkingArea;
        double sl = wa.Left / dpi.DpiScaleX, st = wa.Top / dpi.DpiScaleY, sr = wa.Right / dpi.DpiScaleX, sb = wa.Bottom / dpi.DpiScaleY;
        double ww = w.ActualWidth, hh = w.ActualHeight;

        var xs = new List<double> { sl, sl + gap, sr - ww, sr - ww - gap };
        var ys = new List<double> { st, st + gap, sb - hh, sb - hh - gap };
        foreach (var o in windows.Values)
        {
            if (o == w || !o.IsVisible) continue;
            double oL = o.Left, oT = o.Top, oR = oL + o.ActualWidth, oB = oT + o.ActualHeight;
            bool nearY = t < oB + threshold + gap && t + hh > oT - threshold - gap;
            bool nearX = l < oR + threshold + gap && l + ww > oL - threshold - gap;
            if (nearY) { xs.Add(oR + gap); xs.Add(oL - ww - gap); xs.Add(oL); xs.Add(oR - ww); }
            if (nearX) { ys.Add(oB + gap); ys.Add(oT - hh - gap); ys.Add(oT); ys.Add(oB - hh); }
        }
        return (Nearest(l, xs, threshold), Nearest(t, ys, threshold));
    }

    static double Nearest(double v, List<double> candidates, double threshold)
    {
        double best = v, bestDist = threshold;
        foreach (var c in candidates)
        {
            double d = Math.Abs(c - v);
            if (d < bestDist) { bestDist = d; best = c; }
        }
        return best;
    }

    // ---------------------------------------------------------------- actions

    /// <summary>Runs an element's onClick: a program, file, folder, URL, "media:next", or "perch:refresh".</summary>
    /// <param name="at">How far along the clicked element the mouse was, 0..1 (used by "media:seek").</param>
    public void RunAction(string action, Skin skin, double at = 0)
    {
        var a = action.Trim();
        if (a.Length == 0) return;
        if (a.StartsWith("media:", StringComparison.OrdinalIgnoreCase))
        {
            var media = skin.Measures.Values.OfType<MediaMeasure>().FirstOrDefault();
            MediaMeasure.Command(a[6..].Trim().ToLowerInvariant(), media?.App, media?.Shown, at);
            return;
        }
        if (a.Equals("discord:open", StringComparison.OrdinalIgnoreCase))
        {
            DiscordServers.Open(this, skin.Measures.Values.OfType<DiscordMeasure>().FirstOrDefault()?.Server ?? "");
            return;
        }
        if (a.Equals("discord:pick", StringComparison.OrdinalIgnoreCase)) { SetDiscordServer(); return; }
        int colon = a.IndexOf(':');
        var rest = a[(colon + 1)..].Trim().ToLowerInvariant();
        switch (colon < 0 ? "" : a[..colon].ToLowerInvariant())
        {
            case "volume": skin.Measures.Values.OfType<VolumeMeasure>().FirstOrDefault()?.Command(rest, at); return;
            case "calendar": skin.Measures.Values.OfType<CalendarMeasure>().FirstOrDefault()?.Command(rest); return;
            case "focus":
                FocusTimer.Command(rest);
                foreach (var m in skin.Measures.Values.OfType<FocusMeasure>()) m.Tick(0, true);
                return;
            case "todo":
                if (rest == "add") AddTodo(); else skin.Measures.Values.OfType<TodoMeasure>().FirstOrDefault()?.Command(rest);
                return;
            case "countdown": SetCountdown(); return;
            case "worldclock": SetWorldClock(); return;
            case "photos":
                var photos = skin.Measures.Values.OfType<PhotosMeasure>().FirstOrDefault();
                if (rest == "pick") PickPhotos();
                else if (rest == "open") { if (photos?.Shown is string photo) Shell(photo); }
                else photos?.Command(rest);
                return;
        }
        if (a.StartsWith("perch:", StringComparison.OrdinalIgnoreCase))
        {
            var cmd = a[6..].Trim();
            var lower = cmd.ToLowerInvariant();
            if (lower == "refresh") LoadSkin(skin.Name, fresh: true);
            else if (lower == "refreshall") ReloadAll();
            else if (lower == "unload") UnloadSkin(skin.Name);
            else if (lower == "edit") OpenInEditor(skin.File);
            else if (lower.StartsWith("toggle:")) ToggleSkin(cmd[7..].Trim());
            else if (lower.StartsWith("load:")) LoadSkin(cmd[5..].Trim());
            else if (lower.StartsWith("unload:")) UnloadSkin(cmd[7..].Trim());
            else Log.Error($"unknown action \"{a}\"");
            return;
        }

        string file = a, args = "";
        if (a.StartsWith('"'))
        {
            int end = a.IndexOf('"', 1);
            if (end > 0) { file = a[1..end]; args = a[(end + 1)..].Trim(); }
        }
        file = Environment.ExpandEnvironmentVariables(file);
        if (!Path.IsPathRooted(file) && !file.Contains(':'))
        {
            var local = Path.Combine(skin.Folder, file);
            if (File.Exists(local) || Directory.Exists(local)) file = local;
        }
        Shell(file, args);
    }

    public void Shell(string target, string args = "")
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, Arguments = args })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error($"could not open \"{target}\": {ex.Message}");
            Notify("Couldn't open", $"{target}\n{ex.Message}", warning: true);
        }
    }

    public void OpenInEditor(string path)
    {
        if (path == Paths.Theme && !File.Exists(path))
            File.WriteAllText(path, JsonSerializer.Serialize(DefaultTheme, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            Process.Start(new ProcessStartInfo(Settings.Editor) { UseShellExecute = true, Arguments = $"\"{path}\"" })?.Dispose();
        }
        catch
        {
            Shell("notepad.exe", $"\"{path}\"");
        }
    }

    readonly Dictionary<string, Window> dialogs = new();

    /// <summary>Opens a small window, or brings it to the front if it is already open.</summary>
    void Show(string id, Func<Window> make)
    {
        if (dialogs.TryGetValue(id, out var open)) { open.Activate(); return; }
        var w = dialogs[id] = make();
        w.Closed += (_, _) => { dialogs.Remove(id); Changed?.Invoke(); };
        w.Show();
        w.Activate();
    }

    public void SetCountdown() => Show("Countdown", () => new CountdownDialog());
    public void SetWorldClock() => Show("WorldClock", () => new WorldClockDialog());
    public void AddTodo() => Show("ToDo", () => new TodoDialog(TodoFile));
    public static string TodoFile => Path.Combine(Paths.Skins, "ToDo", "todo.txt");

    /// <summary>Opens the to-do list as text, making the file first if there isn't one yet.</summary>
    public void EditTodo()
    {
        if (!File.Exists(TodoFile)) TodoMeasure.Write(TodoFile, []);
        Shell(TodoFile);
    }

    public void PickPhotos()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder of photos" };
        if (WidgetSettings.Get("Photos", "folder") is { Length: > 0 } now && Directory.Exists(now)) d.InitialDirectory = now;
        else d.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
        if (d.ShowDialog() != true) return;
        try { WidgetSettings.Set("Photos", ("folder", d.FolderName)); }
        catch (Exception ex) { Log.Error(ex, "saving the photo folder"); Notify("Couldn't save the folder", ex.Message, warning: true); }
        Changed?.Invoke();
    }

    DiscordDialog? discordDialog;

    /// <summary>Opens the server picker. Saving writes Skins\Discord\_variables.json, which hot reload picks up.</summary>
    public void SetDiscordServer()
    {
        if (discordDialog != null) { discordDialog.Activate(); return; }
        discordDialog = new DiscordDialog(Path.Combine(Paths.Skins, "Discord", "_variables.json"));
        discordDialog.Closed += (_, _) => { discordDialog = null; Changed?.Invoke(); };
        discordDialog.Show();
        discordDialog.Activate();
    }

    LocationDialog? locationDialog;

    /// <summary>Opens the city picker. Saving writes Skins\Weather\_variables.json, which hot reload picks up.</summary>
    public void SetWeatherLocation()
    {
        if (locationDialog != null) { locationDialog.Activate(); return; }
        locationDialog = new LocationDialog(Path.Combine(Paths.Skins, "Weather", "_variables.json"));
        locationDialog.Closed += (_, _) => { locationDialog = null; Changed?.Invoke(); };
        locationDialog.Show();
        locationDialog.Activate();
    }

    // ---------------------------------------------------------------- settings

    public void SaveSoon()
    {
        if (saveTimer == null)
        {
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            saveTimer.Tick += (_, _) => { saveTimer.Stop(); Settings.Save(); };
        }
        saveTimer.Stop();
        saveTimer.Start();
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool StartWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("Perch") is string s && s.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("Perch", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("Perch", false);
        }
    }

    // ---------------------------------------------------------------- hot reload

    void StartWatcher()
    {
        fsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        fsTimer.Tick += (_, _) => FlushFileChanges();
        watcher = new FileSystemWatcher(Paths.Skins)
        {
            IncludeSubdirectories = true,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        FileSystemEventHandler onChange = (_, e) => Queue(e.FullPath);
        watcher.Changed += onChange;
        watcher.Created += onChange;
        watcher.Deleted += onChange;
        watcher.Renamed += (_, e) => Queue(e.FullPath);
        watcher.EnableRaisingEvents = true;
    }

    void Queue(string path) => app.Dispatcher.BeginInvoke(() =>
    {
        pendingPaths.Add(path);
        fsTimer!.Stop();
        fsTimer.Start();
    });

    void FlushFileChanges()
    {
        fsTimer!.Stop();
        var paths = pendingPaths.ToList();
        pendingPaths.Clear();
        bool all = false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in paths)
        {
            var rel = Path.GetRelativePath(Paths.Skins, p);
            var parts = rel.Split(Path.DirectorySeparatorChar, 2);
            if (parts.Length == 1)
            {
                if (parts[0].Equals("_theme.json", StringComparison.OrdinalIgnoreCase)) all = true;
                continue;
            }
            if (parts[0].Equals("_themes", StringComparison.OrdinalIgnoreCase)) { all = true; continue; }
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext is ".json" or ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico") names.Add(parts[0]);
        }
        if (all) { ReloadAll(); return; }
        foreach (var n in names.Except(windows.Keys, StringComparer.OrdinalIgnoreCase).ToList()) { Changed?.Invoke(); break; }
        foreach (var n in names)
            if (windows.ContainsKey(n) && Themes.IsSkinFolder(Path.Combine(Paths.Skins, n))) LoadSkin(n);
    }

    // ---------------------------------------------------------------- tray & menus

    void CreateTray()
    {
        trayMenu = new WF.ContextMenuStrip();
        Menus.Style(trayMenu);
        trayMenu.Opening += (_, _) =>
        {
            Clear(trayMenu.Items);
            trayMenu.Items.Add(Menus.Item("Open Perch", () => OpenPerch()));
            trayMenu.Items.Add(Menus.Item(Hidden ? "Show all widgets" : "Hide all widgets", () => SetHidden(!Hidden)));
            trayMenu.Items.Add(new WF.ToolStripSeparator());
            trayMenu.Items.Add(Menus.Item("Exit", Exit));
        };
        trayMenu.Items.Add("…"); // Opening is only raised for a non-empty menu

        tray = new WF.NotifyIcon
        {
            Icon = Menus.CreateTrayIcon(),
            Text = "Perch",
            ContextMenuStrip = trayMenu,
            Visible = true,
        };
        // Clicking the icon while the popup is open already makes it leave (it lost the focus), so that click must not open it again.
        tray.MouseDown += (_, _) => wasOpen = perchWindow != null || Environment.TickCount64 - popupGone < 200;
        tray.MouseUp += (_, e) =>
        {
            if (e.Button != WF.MouseButtons.Left) return;
            if (!wasOpen) OpenPerch(near: WF.Cursor.Position);
            else perchWindow?.Dismiss();
        };
    }

    static void Clear(WF.ToolStripItemCollection items)
    {
        var old = items.Cast<WF.ToolStripItem>().ToList();
        items.Clear();
        foreach (var i in old) i.Dispose();
    }

    public void ShowSkinMenu(SkinWindow w)
    {
        if (skinMenu == null) Menus.Style(skinMenu = new WF.ContextMenuStrip());
        Clear(skinMenu.Items);
        var st = w.State;
        var name = w.SkinName;

        void SetLayer(string layer) { st.Layer = layer; ApplyState(name); }
        void SetOpacity(double o) { st.Opacity = o; ApplyState(name); }

        skinMenu.Items.Add(Menus.Header(DisplayName(name)));
        var lookItems = LookItems(name).ToArray();
        if (lookItems.Length > 1) skinMenu.Items.Add(Menus.Sub("Look", lookItems));
        skinMenu.Items.Add(Menus.Sub("Layer",
            Menus.Item("Behind windows", () => SetLayer("desktop"), st.Layer is not ("normal" or "topmost")),
            Menus.Item("Normal", () => SetLayer("normal"), st.Layer == "normal"),
            Menus.Item("Always on top", () => SetLayer("topmost"), st.Layer == "topmost")));
        skinMenu.Items.Add(Menus.Sub("Opacity",
            new[] { 1.0, 0.9, 0.8, 0.7, 0.6, 0.5, 0.4, 0.3, 0.2 }
                .Select(o => (WF.ToolStripItem)Menus.Item($"{o * 100:0}%", () => SetOpacity(o), Math.Abs(st.Opacity - o) < 0.01))
                .ToArray()));
        skinMenu.Items.Add(Menus.Item("Lock position", () => { st.Locked = !st.Locked; ApplyState(name); }, st.Locked));
        skinMenu.Items.Add(new WF.ToolStripSeparator());
        skinMenu.Items.Add(Menus.Item("Turn off this widget", () => UnloadSkin(name)));
        skinMenu.Items.Add(Menus.Item("More options…", () => OpenPerch(name)));

        w.Activate();
        skinMenu.Show(WF.Cursor.Position);
    }

    void Notify(string title, string text, bool warning = false) =>
        tray?.ShowBalloonTip(5000, title, text, warning ? WF.ToolTipIcon.Warning : WF.ToolTipIcon.Info);
}
