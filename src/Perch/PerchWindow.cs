using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Perch;

/// <summary>The Perch popup: widgets, appearance and settings in one place. Slides up from the tray icon and goes away when something else is clicked.</summary>
sealed class PerchWindow : Window
{
    readonly PerchHost host;
    readonly ScrollViewer scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    readonly Dictionary<string, RadioButton> nav = new();
    readonly List<Preview> previews = new();
    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromSeconds(1) }, colorDelay = new() { Interval = TimeSpan.FromMilliseconds(120) };
    string page = "Widgets";
    string? open;           // the widget whose options are showing
    bool customColor, quiet;
    string? pendingColor;

    static readonly Dictionary<string, string> Icons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clock"] = "\uE823", ["System"] = "\uE950", ["Network"] = "\uE968", ["NowPlaying"] = "\uE8D6", ["Weather"] = "\uE707",
        ["Drives"] = "\uEDA2", ["Notes"] = "\uE70B", ["Launcher"] = "\uE8FC", ["Discord"] = "\uE8F2",
        ["Visualizer"] = "\uE9D9", ["Calendar"] = "\uE787", ["Countdown"] = "\uE81C", ["FocusTimer"] = "\uE916", ["WorldClock"] = "\uE774",
        ["Photos"] = "\uE91B", ["Graphics"] = "\uE7F4", ["Volume"] = "\uE767", ["ToDo"] = "\uE9D5",
    };

    const double Wide = 420, Tall = 676, Shadow = 16, Gap = 12;
    readonly Grid card = new();
    readonly TextBlock status = Ui.Text("", 12.5, dim: true);
    readonly TranslateTransform slide = new();
    bool shown;

    /// <summary>On its way out: the next click on the tray icon opens a new one.</summary>
    public bool Leaving { get; private set; }
    /// <summary>Don't close when something else is clicked (used by tests).</summary>
    internal bool StayOpen { get; set; }

    /// <param name="near">Where the tray icon was clicked, in screen pixels: picks the screen.</param>
    public PerchWindow(PerchHost host, SD.Point? near)
    {
        this.host = host;
        page = host.Settings.Page is "Appearance" or "Settings" ? host.Settings.Page : "Widgets";
        open = host.Settings.OpenWidget;
        Title = "Perch";
        Ui.Style(this);
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var logo = new Image { Width = 30, Height = 30, Margin = new Thickness(0, 0, 12, 0) };
        logo.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(Icon)) { Source = this }); // follows the color
        var header = new DockPanel { Margin = new Thickness(18, 14, 18, 12) };
        DockPanel.SetDock(logo, Dock.Left);
        header.Children.Add(logo);
        header.Children.Add(new StackPanel { Children = { Ui.Text("Perch", 16, bold: true), status } });

        var tabs = new UniformGrid { Rows = 1, Margin = new Thickness(8, 6, 8, 6) };
        foreach (var (name, glyph) in new[] { ("Widgets", "\uF0E2"), ("Appearance", "\uE790"), ("Settings", "\uE713") })
        {
            var t = Ui.Choice("Tab", name, "nav", name == page, () => Go(name));
            t.Tag = glyph;
            nav[name] = t;
            tabs.Children.Add(t);
        }
        var footer = new Border { Child = tabs, BorderThickness = new Thickness(0, 1, 0, 0), CornerRadius = new CornerRadius(0, 0, 11, 11) };
        footer.SetResourceReference(Border.BackgroundProperty, "Side");
        footer.SetResourceReference(Border.BorderBrushProperty, "Line");

        var body = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        body.Children.Add(header);
        body.Children.Add(footer);
        body.Children.Add(scroll);

        var back = new Border { CornerRadius = new CornerRadius(12), Effect = new DropShadowEffect { BlurRadius = Shadow, ShadowDepth = 3, Direction = 270, Opacity = 0.45 } };
        back.SetResourceReference(Border.BackgroundProperty, "Bg");
        var front = new Border { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = body };
        front.SetResourceReference(Border.BorderBrushProperty, "Line");
        card.Children.Add(back);
        card.Children.Add(front);
        card.Margin = new Thickness(Shadow);
        card.RenderTransform = slide;
        Content = card;
        Place(near);

        tick.Tick += (_, _) => { foreach (var p in previews) p.Tick(); };
        colorDelay.Tick += (_, _) => { colorDelay.Stop(); ApplyPendingColor(); };
        host.Changed += OnHostChanged;
        SourceInitialized += (_, _) => Native.SetExStyle(new WindowInteropHelper(this).Handle, Native.WS_EX_TOOLWINDOW, Native.WS_EX_APPWINDOW); // not in Alt+Tab
        Loaded += (_, _) => { Build(); tick.Start(); Slide(true); };
        ContentRendered += (_, _) => shown = true;
        Deactivated += (_, _) => { if (!StayOpen) Dismiss(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Dismiss(); } };
        Closed += (_, _) =>
        {
            Leaving = true;
            tick.Stop();
            colorDelay.Stop();
            ApplyPendingColor();
            host.Changed -= OnHostChanged;
            scroll.Content = null;
        };
    }

    /// <summary>Next to the clock: above the taskbar, or beside it when the taskbar is on another edge.</summary>
    void Place(SD.Point? near)
    {
        var screen = near is { } p ? WF.Screen.FromPoint(p) : WF.Screen.PrimaryScreen ?? WF.Screen.AllScreens[0];
        double k = SystemParameters.PrimaryScreenWidth / Math.Max(1, WF.Screen.PrimaryScreen?.Bounds.Width ?? 1);
        var (wa, all) = (screen.WorkingArea, screen.Bounds);
        if (wa == all && Native.TaskbarRect() is { } bar && all.Contains(bar) && bar.Width > bar.Height && bar.Bottom == all.Bottom)
            wa.Height -= bar.Height; // a taskbar that hides itself doesn't count as used space
        double h = Math.Min(Tall, wa.Height * k - 2 * Gap);
        bool atTop = wa.Top > all.Top, atLeft = wa.Left > all.Left;
        Width = Wide + 2 * Shadow;
        Height = h + 2 * Shadow;
        Left = (atLeft ? wa.Left * k + Gap : wa.Right * k - Gap - Wide) - Shadow;
        Top = (atTop ? wa.Top * k + Gap : wa.Bottom * k - Gap - h) - Shadow;
        away = atTop ? -48 : 48;
    }

    double away = 48;

    /// <summary>Slides in from the taskbar, or back into it.</summary>
    void Slide(bool into, Action? then = null)
    {
        var time = TimeSpan.FromMilliseconds(!SystemParameters.ClientAreaAnimation ? 1 : into ? 200 : 110);
        var ease = new CubicEase { EasingMode = into ? EasingMode.EaseOut : EasingMode.EaseIn };
        var fade = new DoubleAnimation(into ? 0 : card.Opacity, into ? 1 : 0, time);
        if (then != null) fade.Completed += (_, _) => then();
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(into ? away : slide.Y, into ? 0 : away, time) { EasingFunction = ease });
        card.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Slides away and closes.</summary>
    public void Dismiss()
    {
        if (Leaving) return;
        Leaving = true;
        if (shown) Slide(false, Close); else Dispatcher.BeginInvoke(Close);
    }

    /// <summary>Shows a page, optionally with one widget's options open.</summary>
    public void Go(string to, string? widget = null)
    {
        page = to;
        nav[to].IsChecked = true;
        if (widget != null) open = widget;
        customColor = false;
        Remember();
        if (IsLoaded) Build(top: true);
    }

    /// <summary>So the popup comes back the way it was left.</summary>
    void Remember()
    {
        host.Settings.Page = page;
        host.Settings.OpenWidget = open;
        host.SaveSoon();
    }

    void OnHostChanged() { if (!quiet && IsLoaded) Dispatcher.BeginInvoke(() => Build()); }

    /// <summary>Changes something without rebuilding the page, so a slider being dragged isn't pulled away.</summary>
    void Quietly(Action a)
    {
        quiet = true;
        try { a(); }
        finally { quiet = false; }
    }

    void Build(bool top = false)
    {
        double at = top ? 0 : scroll.VerticalOffset;
        previews.Clear();
        int on = host.OnCount;
        status.Text = host.Hidden ? "Widgets are hidden" : on == 0 ? "No widgets are on" : on == 1 ? "1 widget on" : $"{on} widgets on";
        var body = new StackPanel { Margin = new Thickness(16, 2, 14, 8) };
        switch (page)
        {
            case "Widgets": Widgets(body); break;
            case "Appearance": Appearance(body); break;
            default: SettingsPage(body); break;
        }
        scroll.Content = body;
        scroll.ScrollToVerticalOffset(at);
        if (open != null && page == "Widgets" && reveal is { } r)
        {
            reveal = null;
            if (at == 0) Dispatcher.BeginInvoke(() => r.BringIntoView(), DispatcherPriority.Loaded);
        }
    }

    FrameworkElement? reveal;

    /// <summary>Title and explanation, with the choices below them: there isn't room beside.</summary>
    static StackPanel Block(string title, string? note, UIElement control, bool first = false)
    {
        var p = new StackPanel { Margin = new Thickness(0, first ? 0 : 14, 0, 0), Children = { Ui.Text(title) } };
        if (note != null) p.Children.Add(Ui.Text(note, 12.5, dim: true));
        if (control is FrameworkElement f) f.Margin = new Thickness(0, 8, 0, 0);
        p.Children.Add(control);
        return p;
    }

    Preview Live(Func<Skin> make, double w = 148, double h = 104)
    {
        var p = new Preview(make, w, h);
        previews.Add(p);
        return p;
    }

    // ---------------------------------------------------------------- widgets

    void Widgets(StackPanel body)
    {
        var actions = new UniformGrid { Rows = 1, Margin = new Thickness(-4, 0, -4, 10) };
        actions.Children.Add(Ui.Button(host.Hidden ? "Show all" : "Hide all", () => host.SetHidden(!host.Hidden)));
        actions.Children.Add(Ui.Button("Arrange neatly", host.ArrangeNeatly));
        foreach (FrameworkElement f in actions.Children) f.Margin = new Thickness(4, 0, 4, 0);
        body.Children.Add(actions);
        foreach (var name in PerchHost.SkinFolders()) body.Children.Add(WidgetCard(name));
    }

    Border WidgetCard(string name)
    {
        bool on = host.IsOn(name), expanded = name.Equals(open, StringComparison.OrdinalIgnoreCase);
        var title = PerchHost.DisplayName(name);
        var look = host.LookOf(name);
        var label = look?.Siblings.FirstOrDefault(l => l.RelPath == look.RelPath)?.Label;

        var icon = Ui.Glyph(Icons.TryGetValue(name, out var g) ? g : "\uECAA", 18, on ? "Accent" : "Dim");
        icon.Width = 34;
        var arrow = Ui.Glyph(expanded ? "\uE70E" : "\uE70D", 11, "Dim");
        arrow.Margin = new Thickness(0, 0, 14, 0);
        var head = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(arrow, Dock.Right);
        head.Children.Add(icon);
        head.Children.Add(arrow);
        head.Children.Add(new StackPanel { Children = { Ui.Text(title, bold: true), Ui.Text(on ? label ?? "On" : "Off", 12, dim: true) } });

        var row = new Button { Style = (Style)Ui.Res["Row"], Content = head };
        AutomationProperties.SetName(row, title + " options");
        row.Click += (_, _) => { open = expanded ? null : name; Remember(); Build(); };
        var sw = Ui.Switch(title, on, _ => host.Toggle(name));
        sw.Margin = new Thickness(0, 0, 14, 0);
        var top = new DockPanel();
        DockPanel.SetDock(sw, Dock.Right);
        top.Children.Add(sw);
        top.Children.Add(row);

        var all = new StackPanel { Children = { top } };
        if (expanded && look != null) all.Children.Add(Options(name, title, on, look));
        var card = Ui.Card(all, padded: false);
        card.Margin = new Thickness(0, 0, 0, 6);
        if (expanded) reveal = card;
        return card;
    }

    StackPanel Options(string name, string title, bool on, ResolvedLook look)
    {
        var st = host.StateFor(name);
        var tiles = new WrapPanel { Margin = new Thickness(0, 0, -12, 4) };
        foreach (var l in look.Siblings)
        {
            var pick = l;
            var tile = Ui.Choice("Tile", Live(() => host.MakeSkin(name, pick.RelPath, look.Theme)), "look", l.RelPath == look.RelPath, () => host.SetLook(name, look, pick));
            tile.Tag = l.Label;
            AutomationProperties.SetName(tile, l.Label + " look");
            tiles.Children.Add(tile);
        }

        var layer = new WrapPanel();
        foreach (var (id, text) in new[] { ("desktop", "Behind windows"), ("normal", "Normal"), ("topmost", "Always on top") })
            layer.Children.Add(Ui.Choice("Choice", text, "layer", st.Layer == id || (id == "desktop" && st.Layer is not ("normal" or "topmost")),
                () => Quietly(() => { st.Layer = id; host.ApplyState(name); })));

        ((FrameworkElement)layer.Children[^1]).Margin = default;

        var percent = Ui.Text($"{st.Opacity * 100:0}%", 13, dim: true);
        percent.Width = 44;
        percent.TextAlignment = TextAlignment.Right;
        var opacity = new Slider { Minimum = 20, Maximum = 100, Value = st.Opacity * 100, Width = 170, SmallChange = 5, LargeChange = 10 };
        AutomationProperties.SetName(opacity, title + " opacity");
        opacity.ValueChanged += (_, e) =>
        {
            st.Opacity = Math.Round(e.NewValue) / 100;
            percent.Text = $"{e.NewValue:0}%";
            Quietly(() => host.ApplyState(name));
        };

        var files = new WrapPanel();
        if (name.Equals("Weather", StringComparison.OrdinalIgnoreCase)) files.Children.Add(Ui.Button("Change city…", host.SetWeatherLocation));
        if (name.Equals("Discord", StringComparison.OrdinalIgnoreCase)) files.Children.Add(Ui.Button("Change server…", host.SetDiscordServer));
        if (name.Equals("Notes", StringComparison.OrdinalIgnoreCase)) files.Children.Add(Ui.Button("Edit notes…", () => host.Shell(Path.Combine(Paths.Skins, name, "notes.txt"))));
        switch (name.ToLowerInvariant())
        {
            case "countdown": files.Children.Add(Ui.Button("Change date…", host.SetCountdown)); break;
            case "worldclock": files.Children.Add(Ui.Button("Change cities…", host.SetWorldClock)); break;
            case "photos": files.Children.Add(Ui.Button("Choose folder…", host.PickPhotos)); break;
            case "todo":
                files.Children.Add(Ui.Button("Add a task…", host.AddTodo));
                files.Children.Add(Ui.Button("Edit list…", host.EditTodo));
                break;
        }
        files.Children.Add(Ui.Button("Edit this look's file…", () => host.OpenInEditor(Path.Combine(Paths.Skins, name, look.RelPath))));
        foreach (FrameworkElement f in files.Children) f.Margin = new Thickness(0, 0, 8, 8);
        files.Margin = new Thickness(0, 16, 0, -8);

        var extra = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        if (name.Equals("FocusTimer", StringComparison.OrdinalIgnoreCase))
        {
            StackPanel Lengths(string what, int[] list, Func<int> now, Action<int> set, bool first)
            {
                var w = new WrapPanel();
                foreach (var n in list)
                {
                    var c = Ui.Choice("Choice", n.ToString(), what, n == now(), () => Quietly(() => set(n)));
                    AutomationProperties.SetName(c, $"{what} {n} minutes");
                    w.Children.Add(c);
                }
                return Block(what + " minutes", null, w, first);
            }
            extra.Children.Add(Lengths("Focus", [15, 25, 45, 60], () => FocusTimer.State.Minutes, n => FocusTimer.SetLengths(n, FocusTimer.State.Break), true));
            extra.Children.Add(Lengths("Break", [5, 10, 15], () => FocusTimer.State.Break, n => FocusTimer.SetLengths(FocusTimer.State.Minutes, n), false));
        }
        else extra.Visibility = Visibility.Collapsed;

        return new StackPanel
        {
            Margin = new Thickness(14, 2, 14, 14),
            Children =
            {
                tiles,
                extra,
                Ui.Line("Lock position", "Stop it from being dragged by accident", Ui.Switch(title + " lock position", st.Locked, v => Quietly(() => { st.Locked = v; host.ApplyState(name); })), first: true),
                Ui.Line("Ignore the mouse", "Clicks go through to whatever is behind it", Ui.Switch(title + " ignore the mouse", st.ClickThrough, v => Quietly(() => { st.ClickThrough = v; host.ApplyState(name); }))),
                Block("Layer", null, layer),
                Ui.Line("Opacity", null, new StackPanel { Orientation = Orientation.Horizontal, Children = { opacity, percent } }),
                files,
            },
        };
    }

    // ---------------------------------------------------------------- appearance

    void Appearance(StackPanel body)
    {
        var themes = new WrapPanel { Margin = new Thickness(0, 10, -12, -10) };
        foreach (var t in host.ThemeList)
        {
            var theme = t;
            var tile = Ui.Choice("Tile", Live(() => host.MakeSkin("System", null, theme), 146, 84), "theme", t == host.CurrentTheme, () => { customColor = false; host.SetTheme(theme.Id); });
            tile.Tag = t.Name;
            tile.ToolTip = t.Description;
            AutomationProperties.SetName(tile, t.Name + " theme");
            themes.Children.Add(tile);
        }
        body.Children.Add(Ui.Card(new StackPanel { Children = { Ui.Text("Theme", bold: true), themes } }));
        body.Children.Add(Ui.Card(ColorCard()));

        var size = new WrapPanel();
        var common = host.CommonLook();
        foreach (var s in new[] { "Slim", "Card", "Large" })
            size.Children.Add(Ui.Choice("Choice", s, "size", s == common, () => host.SetSize(s)));
        ((FrameworkElement)size.Children[^1]).Margin = default;
        body.Children.Add(Ui.Card(Block("Size", "The same layout for every widget", size, first: true)));

        if (host.CurrentTheme?.Vars.ContainsKey("glassMode") == true)
            body.Children.Add(Ui.Card(Ui.Line("Clear glass", "More see-through, less frosted", Ui.Switch("Clear glass", host.Settings.ClearGlass, host.SetClearGlass), first: true)));
    }

    StackPanel ColorCard()
    {
        bool own = Accent.HasOwn(host.CurrentTheme), mono = Accent.IsMono(host.CurrentTheme);
        var now = host.AccentChoice;
        bool preset = Accent.Presets.Any(p => p.Hex.Equals(now, StringComparison.OrdinalIgnoreCase));
        bool special = now is Accent.Wallpaper or Accent.FromTheme;
        var dots = new WrapPanel { Margin = new Thickness(-5, 0, -8, 0) };

        void Dot(string name, Brush fill, bool on, Action pick)
        {
            var d = Ui.Choice("Dot", null, "color", on, pick);
            d.Background = fill;
            d.ToolTip = name;
            d.Margin = new Thickness(0, 0, 3, 0);
            AutomationProperties.SetName(d, name);
            dots.Children.Add(d);
        }

        if (own) Dot(Accent.OwnName(host.CurrentTheme!), Palette.Brush(Accent.Resolve(Accent.FromTheme, host.CurrentTheme, host.CurrentTheme!.Vars)), now == Accent.FromTheme && !customColor, () => PickColor(Accent.FromTheme));
        foreach (var (name, hex) in Accent.Presets)
            Dot(name, Palette.Brush(Palette.Parse(hex, name)), now.Equals(hex, StringComparison.OrdinalIgnoreCase) && !customColor, () => PickColor(hex));

        var more = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        more.Children.Add(Ui.Choice("Choice", "Match wallpaper", "color", now == Accent.Wallpaper && !customColor, () => PickColor(Accent.Wallpaper)));
        more.Children.Add(Ui.Choice("Choice", "Custom", "color", customColor || (!preset && !special), () => { customColor = true; Build(); }));

        var card = new StackPanel { Children = { Ui.Text(own ? $"Color for {host.CurrentTheme!.Name}" : "Color", bold: true),
            Ui.Text(mono ? "Terminal is drawn in one color of its own" : own ? "This theme comes with its own color. Pick another and it is remembered for this theme" : "One color for every widget; pairs like download and upload use two shades of it", 12.5, dim: true, margin: new Thickness(0, 0, 0, 10)), dots, more } };
        if (customColor || (!preset && !special)) card.Children.Add(CustomColor());
        return card;
    }

    UIElement CustomColor()
    {
        var current = host.AccentColor;
        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 12; i++) rainbow.GradientStops.Add(new GradientStop(Accent.FromHue(i * 30), i / 12.0));
        rainbow.Freeze();
        var hue = new Slider { Minimum = 0, Maximum = 359, Value = Accent.HueOf(current), Width = 220, Background = rainbow, SmallChange = 2, LargeChange = 15 };
        AutomationProperties.SetName(hue, "Hue");
        var hex = new TextBox { Text = Accent.Hex(Color.FromRgb(current.R, current.G, current.B)), Width = 96, Margin = new Thickness(14, 0, 0, 0), MaxLength = 7 };
        AutomationProperties.SetName(hex, "Color code");
        bool syncing = false;
        void Queue(string c) { pendingColor = c; if (!colorDelay.IsEnabled) colorDelay.Start(); }
        hue.ValueChanged += (_, e) =>
        {
            if (syncing) return;
            syncing = true;
            hex.Text = Accent.Hex(Accent.FromHue(e.NewValue));
            syncing = false;
            Queue(hex.Text);
        };
        hex.TextChanged += (_, _) =>
        {
            var s = hex.Text.Trim();
            if (syncing || s.TrimStart('#').Length != 6 || !Palette.TryParse("#" + s.TrimStart('#'), out var c)) return;
            syncing = true;
            hue.Value = Accent.HueOf(c);
            syncing = false;
            Queue(Accent.Hex(c));
        };
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { hue, hex } };
    }

    void PickColor(string choice)
    {
        customColor = false;
        colorDelay.Stop();
        pendingColor = null;
        host.SetAccent(choice);
    }

    void ApplyPendingColor() { if (pendingColor is string c) { pendingColor = null; SetColor(c); } }

    /// <summary>From the custom color controls: updates everything but leaves this page in place.</summary>
    void SetColor(string hex)
    {
        Quietly(() => host.SetAccent(hex));
        foreach (var p in previews) p.Reload();
    }

    // ---------------------------------------------------------------- settings

    void SettingsPage(StackPanel body)
    {
        body.Children.Add(Ui.Card(new StackPanel
        {
            Children =
            {
                Ui.Line("Start with Windows", "Open Perch when you sign in", Ui.Switch("Start with Windows", PerchHost.StartWithWindows, v => PerchHost.StartWithWindows = v), first: true),
                Ui.Line("Snap widgets", "Line up with screen edges and each other. Hold Shift to place freely", Ui.Switch("Snap widgets", host.Settings.Snap, v => { host.Settings.Snap = v; host.SaveSoon(); })),
                Ui.Line("Lock all widgets", "Stop accidental dragging", Ui.Switch("Lock all widgets", host.AllLocked, host.LockAll)),
            },
        }));
        body.Children.Add(Ui.Card(new StackPanel
        {
            Children =
            {
                Ui.Line("Weather city", host.WeatherPlace() ?? "Not set yet", Ui.Button("Change…", host.SetWeatherLocation), first: true),
                Ui.Line("Discord server", host.DiscordServer() ?? "Not set yet", Ui.Button("Change…", host.SetDiscordServer)),
                Ui.Line("Widget positions", "Put every widget back where it started", Ui.Button("Reset positions", host.ResetPositions)),
            },
        }));

        body.Children.Add(Ui.Text("Advanced", bold: true, margin: new Thickness(2, 10, 0, 8)));
        body.Children.Add(Ui.Card(new StackPanel
        {
            Children =
            {
                Ui.Line("Widget files", "Every look is a text file you can change. Saving updates the widget right away", Ui.Button("Open folder", () => host.Shell(Paths.Skins)), first: true),
                Ui.Line("Make your own widget", "Starts from a small example", Ui.Button("Create…", host.CreateSkin)),
                Ui.Line("Edit the current theme", "Glass strength, text colors and corners", Ui.Button("Edit file…", () => host.OpenInEditor(host.CurrentTheme?.File ?? Paths.Theme))),
                Ui.Line("Refresh all widgets", "Reloads every file from disk", Ui.Button("Refresh", host.RefreshAll)),
            },
        }));
        body.Children.Add(Ui.Card(Ui.Line("Exit Perch", "Version " + (typeof(PerchWindow).Assembly.GetName().Version?.ToString(3) ?? "") + ". Your widgets come back when you open it again", Ui.Button("Exit", host.Exit), first: true)));
    }
}
