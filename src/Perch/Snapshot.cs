using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Perch;

/// <summary>
/// "Perch.exe --snapshot gallery.png [Widget|all] [Theme|all] [clear] [plain] [#color]" renders every look of every theme (or a subset)
/// into a labeled gallery image over your wallpaper, then exits. Handy for picking looks or designing one.
/// </summary>
static class Snapshot
{
    /// <summary>Draw over a neutral gradient instead of the desktop wallpaper.</summary>
    public static bool Plain;

    sealed record Item(Skin Skin, string Label);
    sealed record Section(string Title, List<Item> Items);

    public static int Run(string output, string? onlySkin = null, string? onlyTheme = null, bool clear = false, string? accent = null)
    {
        static bool All(string? s) => s == null || s == "*" || s.Equals("all", StringComparison.OrdinalIgnoreCase);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        int code = 0;
        app.Startup += (_, _) =>
        {
            var baseVars = PerchHost.BaseVariables();
            var settings = AppSettings.Load();
            settings.ClearGlass = clear;
            if (accent != null) settings.Accent = settings.TerminalAccent = accent;
            var themes = Themes.Load();
            if (accent != null) foreach (var t in themes) settings.SetColor(t, accent);
            var sections = new List<Section>();
            var skinNames = PerchHost.SkinFolders().Where(n => All(onlySkin) || n.Equals(onlySkin, StringComparison.OrdinalIgnoreCase)).ToList();

            foreach (var t in themes)
            {
                if (!All(onlyTheme) && !t.Id.Equals(onlyTheme, StringComparison.OrdinalIgnoreCase) && !t.Name.Equals(onlyTheme, StringComparison.OrdinalIgnoreCase)) continue;
                var vars = PerchHost.VariablesFor(baseVars, t, settings);
                var items = new List<Item>();
                foreach (var name in skinNames)
                {
                    var folder = Path.Combine(Paths.Skins, name);
                    var sub = t.LookFolders.FirstOrDefault(f => Themes.Looks(folder, f).Count > 0);
                    if (sub == null) continue;
                    foreach (var l in Themes.Looks(folder, sub)) items.Add(Make(folder, name, l, vars, t));
                }
                if (items.Count > 0) sections.Add(new Section(t.Name + (clear ? "  ·  clear glass" : ""), items));
            }
            // skins that don't use themes
            if (All(onlyTheme))
            {
                var vars = PerchHost.VariablesFor(baseVars, null, settings);
                var items = new List<Item>();
                foreach (var name in skinNames)
                {
                    var folder = Path.Combine(Paths.Skins, name);
                    foreach (var l in Themes.Looks(folder, null)) items.Add(Make(folder, name, l, vars, null));
                }
                if (items.Count > 0) sections.Add(new Section("Other widgets", items));
            }

            if (sections.Count == 0)
            {
                Console.Error.WriteLine("Nothing to render.");
                code = 2;
                app.Shutdown();
                return;
            }

            var skins = sections.SelectMany(s => s.Items).Select(i => i.Skin).ToList();
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            timer.Tick += (_, _) =>
            {
                foreach (var s in skins) s.Update(true);
                if (++ticks < 8) return;
                timer.Stop();
                try { Save(sections, output); Console.WriteLine("Saved " + output); }
                catch (Exception ex) { Log.Error(ex, "snapshot"); Console.Error.WriteLine(ex); code = 1; }
                app.Shutdown();
            };
            foreach (var s in skins) s.Update(true);
            timer.Start();
        };
        app.Run();
        return code;
    }

    static Item Make(string folder, string name, LookInfo l, Dictionary<string, string> vars, ThemeInfo? t)
    {
        try { return new Item(Skin.Load(folder, vars, l.RelPath, t), $"{PerchHost.DisplayName(name)}  ·  {l.Label}"); }
        catch (Exception ex) { return new Item(Skin.Error(name, folder, ex.Message, vars, Path.Combine(folder, l.RelPath)), $"{name}  ·  {l.Label}"); }
    }

    static void Save(List<Section> sections, string output)
    {
        const double pad = 28, labelH = 24, headerH = 52, scale = 2;
        double colW = sections.SelectMany(s => s.Items).Max(i => i.Skin.Width);
        int cols = Math.Min(4, Math.Max(1, sections.Max(s => s.Items.Count)));
        double width = pad + cols * (colW + pad);

        // lay out: each section is a block with a heading and masonry columns
        var placed = new List<(Item item, Point at)>();
        var blocks = new List<(string title, Rect rect)>();
        double top = 0;
        foreach (var sec in sections)
        {
            var colY = Enumerable.Repeat(top + headerH, cols).ToArray();
            int col = 0;
            foreach (var it in sec.Items)
            {
                placed.Add((it, new Point(pad + col * (colW + pad), colY[col])));
                colY[col] += labelH + it.Skin.Height + pad;
                col = Array.IndexOf(colY, colY.Min());
            }
            double bottom = colY.Max();
            blocks.Add((sec.Title, new Rect(0, top, width, bottom - top)));
            top = bottom;
        }
        double height = top;
        int pw = (int)(width * scale), ph = (int)(height * scale);

        // 1) background: your wallpaper filling each section (or a colorful gradient), rendered first
        //    so glass widgets can refract it exactly as they would on the desktop
        BitmapSource? paper = null;
        if (!Plain) try { paper = WallpaperBackdrop.Instance.PrimaryImage(); } catch (Exception ex) { Log.Error(ex, "snapshot wallpaper"); }
        var bgVisual = new DrawingVisual();
        using (var dc = bgVisual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            foreach (var (_, r) in blocks)
            {
                if (paper != null)
                {
                    double k = Math.Max(r.Width / paper.PixelWidth, r.Height / paper.PixelHeight);
                    double iw = paper.PixelWidth * k, ih = paper.PixelHeight * k;
                    dc.PushClip(new RectangleGeometry(r));
                    dc.DrawImage(paper, new Rect(r.X + (r.Width - iw) / 2, r.Y + (r.Height - ih) / 2, iw, ih));
                    dc.Pop();
                }
                else
                {
                    dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0x1F, 0x3A, 0x5F), Color.FromRgb(0x4A, 0x2C, 0x5E), 35), null, r);
                    dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xC0, 0xFF, 0x8A, 0x3D), Color.FromArgb(0, 0xFF, 0x8A, 0x3D)), null, new Point(r.X + r.Width * 0.25, r.Y + r.Height * 0.3), r.Width * 0.25, r.Width * 0.25);
                    dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0xB0, 0x3D, 0xD6, 0xFF), Color.FromArgb(0, 0x3D, 0xD6, 0xFF)), null, new Point(r.X + r.Width * 0.75, r.Y + r.Height * 0.7), r.Width * 0.28, r.Width * 0.28);
                }
                // keep the section title readable on any wallpaper
                dc.DrawRectangle(new LinearGradientBrush(Color.FromArgb(0x70, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90), null, new Rect(r.X, r.Y, r.Width, headerH + 20));
            }
        }
        var bg = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        bg.Render(bgVisual);
        bg.Freeze();
        var source = new ImageBackdrop(bg);

        // 2) widgets on top
        var visual = new DrawingVisual();
        var labelFace = new Typeface("Segoe UI Semibold");
        var headFace = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(bg, new Rect(0, 0, width, height));
            foreach (var (title, r) in blocks)
            {
                var ft = new FormattedText(title, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, headFace, 22, Brushes.White, scale);
                dc.DrawText(ft, new Point(pad + 2, r.Y + 14));
            }
            foreach (var (item, at) in placed)
            {
                var ft = new FormattedText(item.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, labelFace, 13,
                    new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), scale);
                dc.DrawText(ft, new Point(at.X + 2, at.Y));
                var skin = item.Skin;
                if (skin.UsesGlass) skin.Backdrop = new Backdrop(source, (int)Math.Round(at.X * scale), (int)Math.Round((at.Y + labelH) * scale), scale);
                dc.PushTransform(new TranslateTransform(at.X, at.Y + labelH));
                skin.Render(dc, new RenderContext(skin, scale), null);
                dc.Pop();
            }
        }
        var bmp = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(output);
        enc.Save(fs);
    }
}
