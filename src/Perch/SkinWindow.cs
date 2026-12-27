using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Perch;

sealed class SkinSurface : FrameworkElement
{
    public Skin Skin { get; }
    public Element? Hovered { get; set; }

    public SkinSurface(Skin skin)
    {
        Skin = skin;
        Width = skin.Width;
        Height = skin.Height;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
    }

    protected override void OnRender(DrawingContext dc) =>
        Skin.Render(dc, new RenderContext(Skin, VisualTreeHelper.GetDpi(this).PixelsPerDip), Hovered);
}

/// <summary>One borderless, transparent window per loaded skin.</summary>
sealed class SkinWindow : Window
{
    readonly PerchHost host;
    SkinSurface surface;
    readonly DispatcherTimer timer, moving = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    IntPtr hwnd, originalOwner;
    bool mouseDown, dragging, closingOnPurpose, userClosed;
    Native.POINT downPx;
    double startLeft, startTop;

    public Skin Skin => surface.Skin;
    public SkinState State { get; }
    public string SkinName => Skin.Name;

    public SkinWindow(PerchHost host, Skin skin, SkinState state)
    {
        this.host = host;
        State = state;
        surface = new SkinSurface(skin);

        Title = "Perch – " + skin.Title;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = surface;
        Width = skin.Width;
        Height = skin.Height;
        Opacity = Math.Clamp(state.Opacity, 0.05, 1);
        var pos = host.InitialPosition(skin, state);
        Left = pos.X;
        Top = pos.Y;

        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(skin.UpdateMs) };
        timer.Tick += (_, _) => Tick(false);
        moving.Tick += (_, _) => { if (Skin.Animating) surface.InvalidateVisual(); else { surface.InvalidateVisual(); moving.Stop(); } };
        MouseWheel += (_, e) =>
        {
            if (Skin.Measures.Values.OfType<VolumeMeasure>().FirstOrDefault() is not { } v) return;
            v.Command(e.Delta > 0 ? "up" : "down", 0);
            surface.InvalidateVisual();
            e.Handled = true;
        };

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => { Tick(true); timer.Start(); };
        Closed += OnClosed;

        MouseLeftButtonDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        MouseLeave += (_, _) => { if (!mouseDown) SetHover(null); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; host.ShowSkinMenu(this); };
        LocationChanged += (_, _) => UpdateBackdrop();
        DpiChanged += (_, _) => UpdateBackdrop();
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    /// <summary>Tells glass where this widget sits on the wallpaper. Called on move, DPI change and wallpaper change.</summary>
    public void UpdateBackdrop()
    {
        if (!Skin.UsesGlass || hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return;
        var b = Skin.Backdrop;
        var src = WallpaperBackdrop.Instance;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (b != null && b.X == r.Left && b.Y == r.Top && b.Scale == scale && ReferenceEquals(b.Source, src) && b.SourceVersion == src.Version) return;
        Skin.Backdrop = new Backdrop(src, r.Left, r.Top, scale);
        surface.InvalidateVisual();
    }

    /// <summary>Where the widget is and how big its look is.</summary>
    public Rect Area => new(Left, Top, Skin.Width, Skin.Height);

    public void MoveTo(Point p)
    {
        Left = p.X;
        Top = p.Y;
        State.X = Math.Round(p.X);
        State.Y = Math.Round(p.Y);
        host.SaveSoon();
    }

    /// <summary>Goes to its saved position, or its usual one.</summary>
    public void Place()
    {
        var p = host.InitialPosition(Skin, State);
        Left = p.X;
        Top = p.Y;
    }

    /// <summary>Shows another look, theme or color in the same window.</summary>
    public void Swap(Skin skin, bool keepData)
    {
        var old = Skin;
        if (keepData) skin.TakeData(old);
        old.Dispose();
        surface = new SkinSurface(skin);
        Content = surface;
        ToolTip = null;
        Cursor = null;
        Title = "Perch – " + skin.Title;
        Width = skin.Width;
        Height = skin.Height;
        timer.Interval = TimeSpan.FromMilliseconds(skin.UpdateMs);
        UpdateBackdrop();
        Tick(true);
    }

    void Tick(bool force)
    {
        if (!Skin.Update(force)) return;
        surface.InvalidateVisual();
        // Something started to move (a card flips, a photo fades): draw quickly until it is done.
        if (!moving.IsEnabled) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { if (Skin.Animating) moving.Start(); });
    }

    public void CloseQuietly()
    {
        closingOnPurpose = true;
        Close();
    }

    void OnClosed(object? sender, EventArgs e)
    {
        timer.Stop();
        moving.Stop();
        Skin.Dispose();
        if (!closingOnPurpose) host.OnWindowLost(this, userClosed);
    }

    void OnSourceInitialized(object? sender, EventArgs e)
    {
        hwnd = new WindowInteropHelper(this).Handle;
        originalOwner = Native.GetOwner(hwnd);
        Native.SetExStyle(hwnd, Native.WS_EX_TOOLWINDOW, Native.WS_EX_APPWINDOW); // keep out of Alt+Tab and the taskbar
        HwndSource.FromHwnd(hwnd)?.AddHook(WndProc);
        ApplyLayer();
        ApplyClickThrough();
        UpdateBackdrop();
    }

    bool OnDesktop => State.Layer is not ("normal" or "topmost");

    /// <summary>"desktop": pinned under all windows and survives Show Desktop. "normal" or "topmost" otherwise.</summary>
    public void ApplyLayer()
    {
        if (hwnd == IntPtr.Zero) return;
        switch (State.Layer)
        {
            case "topmost":
                Native.SetOwner(hwnd, originalOwner);
                Topmost = true;
                break;
            case "normal":
                Topmost = false;
                Native.SetOwner(hwnd, originalOwner);
                break;
            default:
                Topmost = false;
                // Owning the window by the desktop shell keeps it visible when the user presses Win+D.
                var progman = Native.FindWindow("Progman", null);
                if (progman != IntPtr.Zero) Native.SetOwner(hwnd, progman);
                Native.SetWindowPos(hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                break;
        }
    }

    public void ApplyClickThrough()
    {
        if (hwnd == IntPtr.Zero) return;
        if (State.ClickThrough) Native.SetExStyle(hwnd, Native.WS_EX_TRANSPARENT, 0);
        else Native.SetExStyle(hwnd, 0, Native.WS_EX_TRANSPARENT);
    }

    IntPtr WndProc(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Only Alt+F4 means "turn this widget off". Windows shutting down or an "End task" also closes windows, and must not.
        if (msg == Native.WM_SYSCOMMAND && ((long)wParam & 0xFFF0) == Native.SC_CLOSE) userClosed = true;
        if (msg == Native.WM_WINDOWPOSCHANGING && OnDesktop)
        {
            // Whatever happens (clicks, activation), stay at the bottom of the z-order.
            var wp = Marshal.PtrToStructure<Native.WINDOWPOS>(lParam);
            wp.hwndInsertAfter = Native.HWND_BOTTOM;
            wp.flags &= ~Native.SWP_NOZORDER;
            Marshal.StructureToPtr(wp, lParam, false);
        }
        return IntPtr.Zero;
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        Native.GetCursorPos(out downPx);
        startLeft = Left;
        startTop = Top;
        mouseDown = true;
        dragging = false;
        CaptureMouse();
        e.Handled = true;
    }

    void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (mouseDown)
        {
            if (State.Locked) return;
            Native.GetCursorPos(out var p);
            var dpi = VisualTreeHelper.GetDpi(this);
            double dx = (p.X - downPx.X) / dpi.DpiScaleX, dy = (p.Y - downPx.Y) / dpi.DpiScaleY;
            if (!dragging && Math.Abs(dx) + Math.Abs(dy) < 4) return;
            if (!dragging) { dragging = true; SetHover(null); }
            var (l, t) = host.Snap(this, startLeft + dx, startTop + dy, p);
            Left = l;
            Top = t;
            return;
        }
        SetHover(Skin.HitTest(e.GetPosition(surface)));
    }

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!mouseDown) return;
        mouseDown = false;
        ReleaseMouseCapture();
        if (dragging)
        {
            dragging = false;
            State.X = Math.Round(Left);
            State.Y = Math.Round(Top);
            host.SaveSoon();
            return;
        }
        var at = e.GetPosition(surface);
        if (Skin.HitTest(at) is { OnClick: string action } hit)
        {
            host.RunAction(action, Skin, hit.Bounds.Width > 0 ? (at.X - hit.Bounds.X) / hit.Bounds.Width : 0);
            surface.InvalidateVisual();
        }
        else if (Skin.NeedsLocation) host.SetWeatherLocation();
        else if (Skin.NeedsServer) host.SetDiscordServer();
        else if (Skin.SetupAction is string setup) host.RunAction(setup, Skin);
    }

    void SetHover(Element? el)
    {
        if (ReferenceEquals(el, surface.Hovered)) return;
        surface.Hovered = el;
        Cursor = el?.OnClick != null ? Cursors.Hand : null;
        ToolTip = el?.Tooltip is string tip ? Perch.Template.Format(tip, Skin) : null;
        surface.InvalidateVisual();
    }
}
