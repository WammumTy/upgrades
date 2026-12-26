using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using WF = System.Windows.Forms;

namespace Perch;

/// <summary>Keeps widgets in tidy columns: after a look changes height, after an update, and for "Arrange neatly".</summary>
static class Layout
{
    /// <summary>A widget where it is now, and the size it is about to have.</summary>
    public sealed class Box(string name, Rect was, Size size)
    {
        public string Name { get; } = name;
        public Rect Was { get; } = was;
        public Size Size { get; } = size;
        public Point At = was.Location;
        public Rect Now => new(At, Size);
    }

    /// <summary>The usable area of every monitor, in the units widgets are placed in.</summary>
    public static List<Rect> Screens()
    {
        double k = SystemParameters.PrimaryScreenWidth / Math.Max(1, WF.Screen.PrimaryScreen?.Bounds.Width ?? 1);
        return WF.Screen.AllScreens.OrderByDescending(s => s.Primary)
            .Select(s => new Rect(s.WorkingArea.X * k, s.WorkingArea.Y * k, s.WorkingArea.Width * k, s.WorkingArea.Height * k)).ToList();
    }

    /// <summary>The screen a widget is mostly on.</summary>
    public static Rect ScreenOf(Rect r, IReadOnlyList<Rect> screens)
    {
        static double Area(Rect a) => a.IsEmpty ? 0 : a.Width * a.Height;
        return screens.OrderByDescending(s => Area(Rect.Intersect(s, r))).First();
    }

    /// <summary>
    /// Widgets that sat right below another one stay right below it when its height changes. A column that would run off the
    /// bottom moves up. Returns false if widgets still overlap or don't fit, so the caller can arrange them instead.
    /// </summary>
    public static bool Restack(List<Box> boxes, double gap, IReadOnlyList<Rect> screens)
    {
        var order = boxes.OrderBy(b => b.Was.Y).ToList();
        var above = new Dictionary<Box, Box>();
        foreach (var b in order)
        {
            var a = order.Where(o => o != b && o.Was.Y < b.Was.Y
                    && Math.Min(o.Was.Right, b.Was.Right) - Math.Max(o.Was.X, b.Was.X) > 0.5 * Math.Min(o.Was.Width, b.Was.Width)
                    && b.Was.Y - o.Was.Bottom is >= -4 and <= 30)
                .OrderBy(o => b.Was.Y - o.Was.Bottom).FirstOrDefault();
            if (a == null) continue;
            above[b] = a;
            b.At.Y = a.At.Y + a.Size.Height + Math.Max(0, Math.Round(b.Was.Y - a.Was.Bottom));
        }
        Box Root(Box b) { while (above.TryGetValue(b, out var a)) b = a; return b; }
        foreach (var column in order.GroupBy(Root).ToList())
        {
            var s = ScreenOf(column.Key.Was, screens);
            double over = column.Max(b => b.Now.Bottom) - (s.Bottom - gap);
            double room = Math.Max(0, column.Key.At.Y - (s.Top + gap));
            if (over > 0) foreach (var b in column) b.At.Y -= Math.Min(over, room);
        }
        return boxes.All(b => b.Now.Bottom <= ScreenOf(b.Was, screens).Bottom + 1)
            && !boxes.Any(b => boxes.Any(o => o != b && Overlap(b.Now, o.Now)));
    }

    static bool Overlap(Rect a, Rect b)
    {
        var i = Rect.Intersect(a, b);
        return !i.IsEmpty && i.Width > 2 && i.Height > 2;
    }

    /// <summary>Puts the widgets of each screen into columns against the side they are on, keeping columns and order where there are any.</summary>
    public static void Arrange(List<Box> boxes, double gap, IReadOnlyList<Rect> screens)
    {
        foreach (var group in boxes.GroupBy(b => ScreenOf(b.Was, screens)).ToList())
        {
            var s = group.Key;
            bool right = group.Average(b => b.Was.X + b.Was.Width / 2) >= s.X + s.Width / 2;
            double room = s.Height - 2 * gap;

            var clusters = new List<List<Box>>();
            foreach (var b in group.OrderBy(b => b.Was.X))
            {
                var c = clusters.LastOrDefault();
                if (c != null && Math.Abs(b.Was.X - c[0].Was.X) <= 150) c.Add(b);
                else clusters.Add([b]);
            }
            if (right) clusters.Reverse();
            foreach (var c in clusters) c.Sort((a, b) => a.Was.Y.CompareTo(b.Was.Y));

            // Stragglers join a real column if one has space for them.
            double Height(List<Box> c) => c.Sum(b => b.Size.Height + gap) - gap;
            var columns = clusters.Where(c => c.Count > 1).ToList();
            foreach (var one in clusters.Where(c => c.Count == 1).Select(c => c[0]).ToList())
            {
                var home = columns.Where(c => Height(c) + gap + one.Size.Height <= room).OrderBy(c => Math.Abs(c[0].Was.X - one.Was.X)).FirstOrDefault();
                if (home != null) home.Add(one);
                else columns.Add([one]);
            }

            double edge = right ? s.Right - gap : s.X + gap;
            for (int i = 0; i < columns.Count; i++)
            {
                var c = columns[i];
                var spill = new List<Box>();
                while (c.Count > 1 && Height(c) > room) { spill.Insert(0, c[^1]); c.RemoveAt(c.Count - 1); }
                if (spill.Count > 0) columns.Insert(i + 1, spill);
                double w = c.Max(b => b.Size.Width), left = right ? edge - w : edge, y = s.Y + gap;
                foreach (var b in c)
                {
                    b.At = new Point(Math.Round(left + (w - b.Size.Width) / 2), Math.Round(y));
                    y += b.Size.Height + gap;
                }
                edge = right ? left - gap : left + w + gap;
            }
        }
    }

    /// <summary>Where to put a widget that has never been placed: its usual spot, else the nearest free one in a column.</summary>
    public static Point FreeSpot(Rect want, IReadOnlyList<Rect> taken, Rect screen, double gap)
    {
        if (!taken.Any(t => Overlap(t, want))) return want.Location;
        double step = want.Width + gap;
        int dir = want.X + want.Width / 2 >= screen.X + screen.Width / 2 ? -1 : 1;
        for (double x = want.X; x >= screen.X - 1 && x + want.Width <= screen.Right + 1; x += dir * step)
            for (double y = screen.Y + gap; y + want.Height <= screen.Bottom; y += 76)
                if (!taken.Any(t => Overlap(t, new Rect(x, y, want.Width, want.Height)))) return new Point(x, y);
        return want.Location;
    }
}
