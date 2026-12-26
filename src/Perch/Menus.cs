using System;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace Perch;

static class Menus
{
    public static WF.ToolStripMenuItem Item(string text, Action onClick, bool isChecked = false, bool enabled = true)
    {
        var item = new WF.ToolStripMenuItem(text) { Checked = isChecked, Enabled = enabled, Padding = Space };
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
        Padding = Space,
        Font = new SD.Font("Segoe UI", 9.5f, SD.FontStyle.Bold),
    };

    public static WF.ToolStripMenuItem Sub(string text, params WF.ToolStripItem[] items)
    {
        var m = new WF.ToolStripMenuItem(text) { Padding = Space };
        m.DropDownItems.AddRange(items);
        Style(m.DropDown);
        return m;
    }

    static readonly WF.Padding Space = new(0, 4, 0, 4);

    /// <summary>Same background, font and rounded corners as the Perch window.</summary>
    public static void Style(WF.ToolStripDropDown menu)
    {
        menu.Font = new SD.Font("Segoe UI", 9.5f);
        menu.BackColor = Ui.Gdi("Side");
        menu.Opening += (_, _) => menu.BackColor = Ui.Gdi("Side");
        menu.HandleCreated += (_, _) => Ui.Round(menu.Handle);
    }

    /// <summary>Three bars on a rounded square, in the chosen color.</summary>
    public static SD.Icon CreateTrayIcon(int size = 32)
    {
        using var bmp = new SD.Bitmap(size, size);
        using (var g = SD.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
            g.ScaleTransform(size / 32f, size / 32f);
            using var path = new SD.Drawing2D.GraphicsPath();
            const float r = 9, x = 1, y = 1, w = 30, h = 30;
            path.AddArc(x, y, r * 2, r * 2, 180, 90);
            path.AddArc(x + w - r * 2, y, r * 2, r * 2, 270, 90);
            path.AddArc(x + w - r * 2, y + h - r * 2, r * 2, r * 2, 0, 90);
            path.AddArc(x, y + h - r * 2, r * 2, r * 2, 90, 90);
            path.CloseFigure();
            using var back = new SD.SolidBrush(Ui.Gdi("Accent"));
            g.FillPath(back, path);
            using var bars = new SD.SolidBrush(Ui.Gdi("OnAccent"));
            g.FillRectangle(bars, 8, 17, 4, 8);
            g.FillRectangle(bars, 14, 10, 4, 15);
            g.FillRectangle(bars, 20, 14, 4, 11);
        }
        var handle = bmp.GetHicon();
        var icon = (SD.Icon)SD.Icon.FromHandle(handle).Clone();
        Native.DestroyIcon(handle);
        return icon;
    }
}

/// <summary>Draws menus in the shared Perch style.</summary>
sealed class MenuRenderer : WF.ToolStripRenderer
{
    protected override void OnRenderToolStripBackground(WF.ToolStripRenderEventArgs e) => e.Graphics.Clear(Ui.Gdi("Side"));

    protected override void OnRenderToolStripBorder(WF.ToolStripRenderEventArgs e)
    {
        using var pen = new SD.Pen(Ui.Gdi("Line"));
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(WF.ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
        var g = e.Graphics;
        g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
        var r = new SD.RectangleF(4, 1, e.Item.Width - 8, e.Item.Height - 2);
        const float d = 12;
        using var path = new SD.Drawing2D.GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var brush = new SD.SolidBrush(Ui.Gdi("Hover"));
        g.FillPath(brush, path);
    }

    protected override void OnRenderSeparator(WF.ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new SD.Pen(Ui.Gdi("Line"));
        e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2);
    }

    protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Ui.Gdi((e.Item.Tag as string) == "header" ? "Accent" : e.Item.Enabled ? "Text" : "Dim");
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(WF.ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = Ui.Gdi("Dim");
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(WF.ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        var g = e.Graphics;
        g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
        using var pen = new SD.Pen(Ui.Gdi("Accent"), 2f);
        g.DrawLines(pen, new[]
        {
            new SD.PointF(r.Left + r.Width * 0.22f, r.Top + r.Height * 0.52f),
            new SD.PointF(r.Left + r.Width * 0.42f, r.Top + r.Height * 0.72f),
            new SD.PointF(r.Left + r.Width * 0.80f, r.Top + r.Height * 0.30f),
        });
    }
}
