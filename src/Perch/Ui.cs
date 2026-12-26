using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SD = System.Drawing;

namespace Perch;

/// <summary>Colors and building blocks shared by the Perch window, the city search, the menus and the tray icon.</summary>
static class Ui
{
    public static ResourceDictionary Res { get; } = new() { Source = new Uri("/Perch;component/Ui.xaml", UriKind.Relative) };
    public static event Action? Changed;
    static bool light;

    public static void Apply(IReadOnlyDictionary<string, string> vars)
    {
        light = vars.TryGetValue("glassMode", out var m) && m == "light";
        void Set(string key, string dark, string bright) => Res[key] = Palette.Brush(Palette.Parse(light ? bright : dark, key));
        Set("Bg", "#16181D", "#F4F5F8");
        Set("Side", "#1B1E24", "#E9ECF1");
        Set("Card", "#23272F", "#FFFFFF");
        Set("Hover", "#2C313A", "#EDF0F4");
        Set("Line", "#333943", "#D9DEE6");
        Set("Text", "#F4F6FA", "#16181D");
        Set("Dim", "#A3ACB9", "#59616D");
        Set("Track", "#4A515E", "#B9C0CB");
        Set("Accent", vars["accent"], vars["accent"]);
        Set("OnAccent", vars["onAccent"], vars["onAccent"]);
        Changed?.Invoke();
    }

    /// <summary>A shared color for the menus and tray icon, which are drawn with GDI.</summary>
    public static SD.Color Gdi(string key)
    {
        var c = ((SolidColorBrush)Res[key]).Color;
        return SD.Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);

    /// <summary>Asks Windows 11 for rounded corners (menus). Does nothing on Windows 10.</summary>
    public static void Round(IntPtr hwnd) { int v = 2; DwmSetWindowAttribute(hwnd, 33, ref v, 4); }

    /// <summary>Gives a window the shared style, including a title bar that matches.</summary>
    public static void Style(Window w)
    {
        w.Resources.MergedDictionaries.Add(Res);
        w.SetResourceReference(Control.BackgroundProperty, "Bg");
        w.SetResourceReference(Control.ForegroundProperty, "Text");
        w.FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        w.FontSize = 14;
        w.UseLayoutRounding = true;
        w.Icon = Icon();
        void Bar()
        {
            var h = new WindowInteropHelper(w).Handle;
            if (h == IntPtr.Zero) return;
            int dark = light ? 0 : 1;
            DwmSetWindowAttribute(h, 20, ref dark, 4);
            var c = ((SolidColorBrush)Res["Bg"]).Color;
            int rgb = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(h, 35, ref rgb, 4); // Windows 11 only
        }
        void Refresh() { Bar(); w.Icon = Icon(); }
        w.SourceInitialized += (_, _) => Bar();
        Changed += Refresh;
        w.Closed += (_, _) => Changed -= Refresh;
    }

    static BitmapSource Icon()
    {
        using var icon = Menus.CreateTrayIcon(64);
        var s = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        s.Freeze();
        return s;
    }

    public static TextBlock Text(string text, double size = 14, bool dim = false, bool bold = false, Thickness margin = default)
    {
        var t = new TextBlock { Text = text, FontSize = size, Margin = margin, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        if (dim) t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        if (bold) t.FontWeight = FontWeights.SemiBold;
        return t;
    }

    public static TextBlock Glyph(string glyph, double size = 16, string color = "Accent")
    {
        var t = new TextBlock { Text = glyph, FontSize = size, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, color);
        return t;
    }

    public static Button Button(string text, Action click, bool primary = false)
    {
        var b = new Button { Content = text };
        if (primary) b.Style = (Style)Res["Primary"];
        b.Click += (_, _) => click();
        return b;
    }

    public static CheckBox Switch(string name, bool on, Action<bool> set)
    {
        var c = new CheckBox { IsChecked = on };
        System.Windows.Automation.AutomationProperties.SetName(c, name);
        c.Click += (_, _) => set(c.IsChecked == true);
        return c;
    }

    public static RadioButton Choice(string style, object? content, string group, bool on, Action pick)
    {
        var r = new RadioButton { Style = (Style)Res[style], Content = content, GroupName = group, IsChecked = on };
        r.Click += (_, _) => pick();
        return r;
    }

    public static Border Card(UIElement content, bool padded = true)
    {
        var b = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 10), Child = content };
        if (padded) b.Padding = new Thickness(16, 14, 16, 14);
        b.SetResourceReference(Border.BackgroundProperty, "Side");
        b.SetResourceReference(Border.BorderBrushProperty, "Line");
        return b;
    }

    /// <summary>Title and explanation on the left, a control on the right.</summary>
    public static DockPanel Line(string title, string? note, UIElement? control, bool first = false)
    {
        var p = new DockPanel { Margin = new Thickness(0, first ? 0 : 14, 0, 0) };
        if (control != null)
        {
            if (control is FrameworkElement f) { f.VerticalAlignment = VerticalAlignment.Center; f.Margin = new Thickness(16, 0, 0, 0); }
            DockPanel.SetDock(control, Dock.Right);
            p.Children.Add(control);
        }
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { Text(title) } };
        if (note != null) text.Children.Add(Text(note, 12.5, dim: true));
        p.Children.Add(text);
        return p;
    }
}

/// <summary>A small live picture of a widget over the wallpaper.</summary>
sealed class Preview : FrameworkElement
{
    const int PaperW = 800, PaperH = 560;
    static (int version, BitmapSource image, ImageBackdrop backdrop)? paper;
    readonly Func<Skin> make;
    Skin skin;

    public Preview(Func<Skin> make, double w, double h)
    {
        this.make = make;
        skin = make();
        Width = w;
        Height = h;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        Loaded += (_, _) => Tick(true);
        Unloaded += (_, _) => skin.Dispose();
    }

    /// <summary>Redraws with the current theme and color.</summary>
    public void Reload()
    {
        var old = skin;
        skin = make();
        skin.TakeData(old);
        old.Dispose();
        Tick(true);
    }

    public void Tick(bool force = false)
    {
        skin.Update(force);
        InvalidateVisual();
    }

    static (int version, BitmapSource image, ImageBackdrop backdrop) Paper()
    {
        int version = WallpaperBackdrop.Instance.Version;
        if (paper is { } p && p.version == version) return p;
        BitmapSource? img = null;
        try { img = WallpaperBackdrop.Instance.PrimaryImage(); } catch (Exception ex) { Log.Error(ex, "preview wallpaper"); }
        var v = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(v, BitmapScalingMode.HighQuality);
        using (var dc = v.RenderOpen())
        {
            var all = new Rect(0, 0, PaperW, PaperH);
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x2B, 0x3A, 0x4F), Color.FromRgb(0x5A, 0x6B, 0x80), 45), null, all);
            if (img != null)
            {
                double k = Math.Max((double)PaperW / img.PixelWidth, (double)PaperH / img.PixelHeight), w = img.PixelWidth * k, h = img.PixelHeight * k;
                dc.DrawImage(img, new Rect((PaperW - w) / 2, (PaperH - h) / 2, w, h));
            }
        }
        var bmp = new RenderTargetBitmap(PaperW, PaperH, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        bmp.Freeze();
        paper = (version, bmp, new ImageBackdrop(bmp));
        return paper.Value;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var (_, image, backdrop) = Paper();
        double k = Math.Min(Math.Min((Width - 16) / skin.Width, (Height - 16) / skin.Height), 0.62);
        double w = Width / k, h = Height / k;                        // the tile, in widget units
        double left = Math.Round((w - skin.Width) / 2), top = Math.Round((h - skin.Height) / 2);
        double px = Math.Max(0, Math.Round((PaperW - w) / 2)), py = Math.Max(0, Math.Round((PaperH - h) / 2));
        if (skin.UsesGlass && skin.Backdrop == null) skin.Backdrop = new Backdrop(backdrop, (int)(px + left), (int)(py + top), 1);
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Width, Height), 8, 8));
        dc.PushTransform(new ScaleTransform(k, k));
        dc.PushTransform(new TranslateTransform(-px, -py));
        dc.DrawImage(image, new Rect(0, 0, Math.Max(PaperW, w), Math.Max(PaperH, h)));
        dc.Pop();
        dc.PushTransform(new TranslateTransform(left, top));
        skin.Render(dc, new RenderContext(skin, 1), null);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
