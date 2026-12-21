using System;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Perch;

static class Menus
{
    public static WF.ToolStripMenuItem Item(string text, Action onClick, bool isChecked = false, bool enabled = true)
    {
        var item = new WF.ToolStripMenuItem(text) { Checked = isChecked, Enabled = enabled };
        item.Click += (_, _) =>
        {
            try { onClick(); }
            catch (Exception ex) { Log.Error(ex, $"menu \"{text}\""); }
        };
        return item;
    }

    public static WF.ToolStripMenuItem Header(string text) => new(text)
    {
        Enabled = false,
        Tag = "header",
        Font = new SD.Font("Segoe UI", 9f, SD.FontStyle.Bold),
    };

    public static WF.ToolStripMenuItem Sub(string text, params WF.ToolStripItem[] items)
    {
        var m = new WF.ToolStripMenuItem(text);
        m.DropDownItems.AddRange(items);
        return m;
    }

    public static SD.Icon CreateTrayIcon()
    {
        using var bmp = new SD.Bitmap(32, 32);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            using var path = new SD.Drawing2D.GraphicsPath();
            const float r = 9, x = 1, y = 1, w = 30, h = 30;
            path.AddArc(x, y, r * 2, r * 2, 180, 90);
            path.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            path.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var bg = new SD.Drawing2D.LinearGradientBrush(new SD.Rectangle(0, 0, 32, 32),
                SD.Color.FromArgb(91, 192, 248), SD.Color.FromArgb(167, 139, 250), 45f);
            g.FillPath(bg, path);
            using var white = new SD.SolidBrush(SD.Color.White);
            g.FillRectangle(white, 8, 17, 4, 8);
            g.FillRectangle(white, 14, 10, 4, 15);
            g.FillRectangle(white, 20, 14, 4, 11);
        }
        var handle = bmp.GetHicon();
        var icon = (SD.Icon)SD.Icon.FromHandle(handle).Clone();
        Native.DestroyIcon(handle);
        return icon;
    }
}

sealed class DarkColors : WF.ProfessionalColorTable
{
    static readonly SD.Color Bg = SD.Color.FromArgb(32, 33, 37);
    static readonly SD.Color Hover = SD.Color.FromArgb(56, 59, 66);
    static readonly SD.Color Line = SD.Color.FromArgb(68, 70, 76);

    public override SD.Color ToolStripDropDownBackground => Bg;
    public override SD.Color ImageMarginGradientBegin => Bg;
    public override SD.Color ImageMarginGradientMiddle => Bg;
    public override SD.Color ImageMarginGradientEnd => Bg;
    public override SD.Color MenuBorder => Line;
    public override SD.Color MenuItemBorder => Hover;
    public override SD.Color MenuItemSelected => Hover;
    public override SD.Color MenuItemSelectedGradientBegin => Hover;
    public override SD.Color MenuItemSelectedGradientEnd => Hover;
    public override SD.Color MenuItemPressedGradientBegin => Hover;
    public override SD.Color MenuItemPressedGradientMiddle => Hover;
    public override SD.Color MenuItemPressedGradientEnd => Hover;
    public override SD.Color SeparatorDark => Line;
    public override SD.Color SeparatorLight => Line;
    public override SD.Color CheckBackground => Bg;
    public override SD.Color CheckSelectedBackground => Hover;
    public override SD.Color CheckPressedBackground => Hover;
}

sealed class DarkRenderer : WF.ToolStripProfessionalRenderer
{
    public DarkRenderer() : base(new DarkColors()) { RoundedEdges = false; }

    protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = (e.Item.Tag as string) == "header" ? SD.Color.FromArgb(120, 200, 250)
            : e.Item.Enabled ? SD.Color.FromArgb(236, 238, 241)
            : SD.Color.FromArgb(130, 134, 140);
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(WF.ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = SD.Color.FromArgb(200, 202, 206);
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(WF.ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        var g = e.Graphics;
        g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new SD.Pen(SD.Color.FromArgb(91, 192, 248), 2f);
        g.DrawLines(pen, new[]
        {
            new SD.PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
            new SD.PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
            new SD.PointF(r.Left + r.Width * 0.80f, r.Top + r.Height * 0.30f),
        });
    }
}
