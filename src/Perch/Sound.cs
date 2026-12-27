using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;

namespace Perch;

/// <summary>The parts of Windows' audio interfaces Perch needs.</summary>
static class CoreAudio
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        void Activate(ref Guid iid, int context, IntPtr args, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        void OpenPropertyStore(int access, out IPropertyStore store);
        void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [StructLayout(LayoutKind.Sequential)] public struct PropertyKey { public Guid Id; public int Pid; }
    [StructLayout(LayoutKind.Sequential)] public struct PropVariant { public ushort Type, R1, R2, R3; public IntPtr A, B; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        void GetCount(out int n);
        void GetAt(int i, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioEndpointVolume
    {
        void RegisterControlChangeNotify(IntPtr p);
        void UnregisterControlChangeNotify(IntPtr p);
        void GetChannelCount(out int n);
        void SetMasterVolumeLevel(float db, ref Guid context);
        void SetMasterVolumeLevelScalar(float level, ref Guid context);
        void GetMasterVolumeLevel(out float db);
        void GetMasterVolumeLevelScalar(out float level);
        void SetChannelVolumeLevel(uint ch, float db, ref Guid context);
        void SetChannelVolumeLevelScalar(uint ch, float level, ref Guid context);
        void GetChannelVolumeLevel(uint ch, out float db);
        void GetChannelVolumeLevelScalar(uint ch, out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioClient
    {
        void Initialize(int share, uint flags, long buffer, long period, IntPtr format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long def, out long min);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr h);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioCaptureClient
    {
        void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        void ReleaseBuffer(uint frames);
        void GetNextPacketSize(out uint frames);
    }

    /// <summary>The device sound comes out of, or null if there is none.</summary>
    public static IMMDevice? Speakers()
    {
        var e = (IMMDeviceEnumerator)new DeviceEnumerator();
        try { return e.GetDefaultAudioEndpoint(0, 1, out var d) == 0 ? d : null; }
        finally { Marshal.ReleaseComObject(e); }
    }

    public static T Activate<T>(IMMDevice d)
    {
        var iid = typeof(T).GUID;
        d.Activate(ref iid, 23, IntPtr.Zero, out var o);
        return (T)o;
    }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);

    /// <summary>"Speakers", "Headphones"… (what the person sees in the taskbar, without the driver's name).</summary>
    public static string NameOf(IMMDevice d)
    {
        d.OpenPropertyStore(0, out var store);
        try
        {
            var key = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
            store.GetValue(ref key, out var v);
            var name = v.Type == 31 ? Marshal.PtrToStringUni(v.A) ?? "" : "";
            PropVariantClear(ref v);
            int cut = name.IndexOf(" (", StringComparison.Ordinal);
            return cut > 0 ? name[..cut] : name;
        }
        finally { Marshal.ReleaseComObject(store); }
    }
}

/// <summary>
/// How loud each pitch of whatever the PC is playing is right now. It listens to the sound going to the speakers, not to a microphone;
/// only the 64 levels below are kept, for a fraction of a second. It listens only while a widget is asking.
/// </summary>
static class AudioLevels
{
    public const int Bands = 64;
    const int Size = 2048;
    static volatile float[] levels = new float[Bands];
    static long lastRead;
    static Thread? thread;
    static readonly object Gate = new();
    /// <summary>Made-up levels, for pictures and tests.</summary>
    internal static float[]? Fake = null;

    public static float[] Read()
    {
        if (Fake != null) return Fake;
        Interlocked.Exchange(ref lastRead, Environment.TickCount64);
        lock (Gate)
            if (thread == null)
            {
                thread = new Thread(Listen) { IsBackground = true, Name = "Visualizer" };
                thread.SetApartmentState(ApartmentState.MTA);
                thread.Start();
            }
        return levels;
    }

    static bool Wanted => Environment.TickCount64 - Interlocked.Read(ref lastRead) < 3000;

    static void Listen()
    {
        string? logged = null;
        while (true)
        {
            try { Capture(); }
            catch (Exception ex)
            {
                if (logged != ex.Message) Log.Error("visualizer: " + (logged = ex.Message)); // e.g. the headphones were unplugged: try the next device
                levels = new float[Bands];
                Thread.Sleep(1500);
            }
            lock (Gate) if (!Wanted) { thread = null; levels = new float[Bands]; return; }
        }
    }

    static void Capture()
    {
        var device = CoreAudio.Speakers();
        if (device == null) { Thread.Sleep(1500); return; }
        CoreAudio.IAudioClient? client = null;
        CoreAudio.IAudioCaptureClient? capture = null;
        IntPtr format = IntPtr.Zero;
        try
        {
            device.GetId(out var id);
            client = CoreAudio.Activate<CoreAudio.IAudioClient>(device);
            client.GetMixFormat(out format);
            int tag = (ushort)Marshal.ReadInt16(format), channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14);
            bool real = tag == 3 || tag == 0xFFFE && Marshal.ReadInt32(format, 24) == 3;
            if (!(real && bits == 32) && bits != 16) throw new NotSupportedException($"sound format {tag}/{bits} isn't supported");
            client.Initialize(0, 0x00020000 /* loopback */, 2_000_000, 0, format, IntPtr.Zero);
            var iid = typeof(CoreAudio.IAudioCaptureClient).GUID;
            client.GetService(ref iid, out var o);
            capture = (CoreAudio.IAudioCaptureClient)o;
            client.Start();

            var ring = new float[Size];
            int at = 0;
            float[] frame = [];
            short[] small = [];
            double gain = 1;
            long heard = Environment.TickCount64, check = heard + 2000;
            while (Wanted)
            {
                Thread.Sleep(14);
                long now = Environment.TickCount64;
                capture.GetNextPacketSize(out uint next);
                if (next > 0) heard = now;
                while (next > 0)
                {
                    capture.GetBuffer(out var data, out uint frames, out uint flags, out _, out _);
                    int n = (int)frames * channels;
                    if (frame.Length < n) { frame = new float[n]; small = new short[n]; }
                    if ((flags & 2) != 0) Array.Clear(frame, 0, n); // marked silent
                    else if (bits == 32) Marshal.Copy(data, frame, 0, n);
                    else { Marshal.Copy(data, small, 0, n); for (int i = 0; i < n; i++) frame[i] = small[i] / 32768f; }
                    capture.ReleaseBuffer(frames);
                    for (int i = 0; i < n; i += channels)
                    {
                        float sum = 0;
                        for (int c = 0; c < channels; c++) sum += frame[i + c];
                        ring[at] = sum / channels;
                        at = (at + 1) % Size;
                    }
                    capture.GetNextPacketSize(out next);
                }
                if (now - heard > 100) Array.Clear(ring); // nothing is playing, so nothing arrives
                levels = Analyze(ring, at, rate, levels, ref gain);
                if (now > check)
                {
                    check = now + 2000;
                    var d = CoreAudio.Speakers();
                    string? other = null;
                    d?.GetId(out other);
                    if (d != null) Marshal.ReleaseComObject(d);
                    if (other != id) return; // the person switched speakers
                }
            }
        }
        finally
        {
            try { client?.Stop(); } catch { }
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            if (capture != null) Marshal.ReleaseComObject(capture);
            if (client != null) Marshal.ReleaseComObject(client);
            Marshal.ReleaseComObject(device);
        }
    }

    /// <summary>Turns the last moment of sound into levels from 0 to 1, low notes first.</summary>
    internal static float[] Analyze(float[] ring, int at, int rate, float[] before, ref double gain)
    {
        var re = new double[Size];
        var im = new double[Size];
        for (int i = 0; i < Size; i++) re[i] = ring[(at + i) % Size] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (Size - 1)));
        Fft(re, im);
        var raw = new double[Bands];
        double top = 0, lo = 45, hi = Math.Min(14000, rate * 0.45);
        for (int b = 0; b < Bands; b++)
        {
            double f0 = lo * Math.Pow(hi / lo, b / (double)Bands), f1 = lo * Math.Pow(hi / lo, (b + 1) / (double)Bands);
            double k0 = f0 * Size / rate, k1 = f1 * Size / rate, m = 0;
            if (k1 - k0 < 1) { int k = (int)k0; double t = k0 - k; m = Mag(re, im, k) * (1 - t) + Mag(re, im, k + 1) * t; } // low notes share a bin: blend, so they don't move as one block
            else for (int k = (int)Math.Ceiling(k0); k < k1; k++) m = Math.Max(m, Mag(re, im, k));
            double db = 20 * Math.Log10(m / (Size / 4.0) + 1e-9) + 9.0 * b / Bands; // high notes are naturally quieter
            raw[b] = Math.Clamp((db + 62) / 62, 0, 1);
            top = Math.Max(top, raw[b]);
        }
        gain = top > 0.05 ? gain + (Math.Min(2.2, 0.92 / top) - gain) * (0.92 / top < gain ? 0.2 : 0.01) : gain; // quiet music still fills the widget
        var now = new float[Bands];
        for (int b = 0; b < Bands; b++)
        {
            double v = Math.Clamp(Math.Pow(raw[b] * gain, 1.7), 0, 1), was = before[b];
            now[b] = (float)(v > was ? was + (v - was) * 0.6 : Math.Max(v, was - 0.012 - was * 0.07));
            if (now[b] < 0.002f) now[b] = 0;
        }
        return now;
    }

    static double Mag(double[] re, double[] im, int k) => Math.Sqrt(re[k] * re[k] + im[k] * im[k]);

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len, wr = Math.Cos(a), wi = Math.Sin(a);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int p = i + k, q = p + len / 2;
                    double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - xr; im[q] = im[p] - xi;
                    re[p] += xr; im[p] += xi;
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
    }
}

sealed class AudioMeasure : Measure
{
    public float[] Levels { get; private set; } = new float[AudioLevels.Bands];
    bool wasQuiet;

    protected override int DefaultInterval => 0;

    protected override void Update()
    {
        Levels = AudioLevels.Read();
        Value = Levels.Average() * 100;
        bool quiet = Levels.All(v => v == 0);
        Still = quiet && wasQuiet;
        wasQuiet = quiet;
        Fields["quiet"] = quiet;
    }

    /// <summary>The levels as <paramref name="n"/> bars.</summary>
    public double[] Bars(int n)
    {
        var r = new double[n];
        for (int i = 0; i < n; i++)
        {
            double from = i * (double)Levels.Length / n, to = (i + 1) * (double)Levels.Length / n;
            if (to - from <= 1) { int k = (int)from; double t = from - k; r[i] = Levels[k] * (1 - t) + Levels[Math.Min(k + 1, Levels.Length - 1)] * t; }
            else for (int k = (int)from; k < Math.Min(to, Levels.Length); k++) r[i] = Math.Max(r[i], Levels[k]);
        }
        return r;
    }
}

/// <summary>Bars, a mirrored row, a wave, a grid of lights or a ring that moves with the sound.</summary>
sealed class SpectrumElement : Element
{
    readonly Rect r;
    readonly string shape, measure;
    readonly int bars;
    readonly double gap, inner, length, radius;
    readonly Brush fill, faint;
    readonly Pen pen, faintPen;
    readonly Color? glow;

    public override IEnumerable<string> MeasureRefs => [measure];

    public SpectrumElement(Props p) : base(p)
    {
        measure = p.Str("measure") ?? throw new SkinException($"{p.Where}: spectrum needs \"measure\" (one of type \"audio\")");
        shape = (p.Str("shape") ?? "bars").Trim().ToLowerInvariant();
        r = ReadRect(p);
        bars = (int)Math.Clamp(p.Num("bars", 32), 4, 128);
        gap = p.Num("gap", 3);
        inner = p.Num("radius", 50);
        length = p.Num("length", 30);
        radius = p.Num("corner", 99);
        var c = p.GetColor("color") ?? p.ThemeColor("accent", Colors.DeepSkyBlue);
        var c2 = p.GetColor("color2");
        fill = shape == "ring" ? Palette.Brush(c) : Palette.Fill(c2 ?? c, c2 == null ? null : c, 90);
        faint = Palette.Brush(p.GetColor("bg") ?? p.ThemeColor("faint", Color.FromArgb(0x22, 255, 255, 255)));
        double th = shape == "wave" ? 2 : Math.Max(1, 2 * Math.PI * inner / bars - gap);
        Pen Make(Brush b) { var q = new Pen(b, th) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; q.Freeze(); return q; }
        pen = Make(fill);
        faintPen = Make(faint);
        glow = p.GetColor("glow");
    }

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        if (rc.Skin.Measure(measure) is not AudioMeasure m) return;
        if (shape == "ring") { Ring(dc, m); return; }
        Bounds = r;
        var v = m.Bars(bars);
        if (shape == "wave") { Wave(dc, v); return; }
        double w = (r.Width - gap * (bars - 1)) / bars;
        for (int i = 0; i < bars; i++)
        {
            double x = r.X + i * (w + gap);
            if (shape == "lights")
            {
                int rows = Math.Max(1, (int)((r.Height + gap) / (w + gap)));
                int lit = (int)Math.Round(v[i] * rows);
                for (int k = 0; k < rows; k++)
                    dc.DrawEllipse(k < Math.Max(1, lit) && (lit > 0 || k == 0) ? (lit > 0 ? fill : faint) : faint, null, new Point(x + w / 2, r.Bottom - w / 2 - k * (w + gap)), w / 2, w / 2);
                continue;
            }
            double h = Math.Max(Math.Min(w, 3), v[i] * r.Height), rr = Math.Min(radius, Math.Min(w, h) / 2);
            var bar = new Rect(x, shape == "mirror" ? r.Y + (r.Height - h) / 2 : r.Bottom - h, w, h);
            if (glow is Color g && v[i] > 0) Glow.Box(dc, bar, rr, g);
            dc.DrawRoundedRectangle(v[i] > 0 ? fill : faint, null, bar, rr, rr);
        }
    }

    void Ring(DrawingContext dc, AudioMeasure m)
    {
        double cx = r.X, cy = r.Y, outer = inner + length;
        Bounds = new Rect(cx - outer, cy - outer, outer * 2, outer * 2);
        var half = m.Bars(bars / 2); // low notes at the top, mirrored left and right, so the ring closes
        for (int i = 0; i < bars; i++)
        {
            double v = half[i < bars / 2 ? i : Math.Max(0, bars - 1 - i) % half.Length], a = (-90 + 360.0 * (i + 0.5) / bars) * Math.PI / 180;
            var d = new Vector(Math.Cos(a), Math.Sin(a));
            var c = new Point(cx, cy);
            if (glow is Color g && v > 0) Glow.Line(dc, c + d * inner, c + d * (inner + v * length), pen.Thickness, g);
            dc.DrawLine(v > 0 ? pen : faintPen, c + d * inner, c + d * (inner + Math.Max(0.1, v * length)));
        }
    }

    void Wave(DrawingContext dc, double[] v)
    {
        var g = new StreamGeometry();
        var line = new StreamGeometry();
        double step = r.Width / (v.Length - 1);
        Point At(int i) => new(r.X + i * step, r.Bottom - 1 - v[Math.Clamp(i, 0, v.Length - 1)] * (r.Height - 2));
        void Curve(StreamGeometryContext c) { for (int i = 1; i < v.Length; i++) { Point a = At(i - 1), b = At(i); double mx = (a.X + b.X) / 2; c.BezierTo(new Point(mx, a.Y), new Point(mx, b.Y), b, true, true); } }
        using (var c = g.Open()) { c.BeginFigure(new Point(r.X, r.Bottom), true, true); c.LineTo(At(0), false, false); Curve(c); c.LineTo(r.BottomRight, false, false); }
        using (var c = line.Open()) { c.BeginFigure(At(0), false, false); Curve(c); }
        g.Freeze(); line.Freeze();
        dc.PushOpacity(0.35);
        dc.DrawGeometry(fill, null, g);
        dc.Pop();
        dc.DrawGeometry(null, pen, line);
    }
}

/// <summary>The volume of the speakers or headphones in use. Actions: volume:set (where the bar was clicked), up, down, mute.</summary>
sealed class VolumeMeasure : Measure
{
    protected override int DefaultInterval => 250;
    static Guid context = Guid.NewGuid();

    protected override void Update() => With(v => Read(v));

    void Read(CoreAudio.IAudioEndpointVolume? v)
    {
        bool mute = false;
        if (v != null) { v.GetMasterVolumeLevelScalar(out var level); v.GetMute(out mute); Value = Math.Round(level * 100); }
        else Value = 0;
        Fields["muted"] = mute;
        Fields["on"] = v != null && !mute;
        Fields["shown"] = mute ? 0.0 : Value;
        Fields["text"] = v == null ? "No speakers" : mute ? "Muted" : $"{Value:0}%";
        Fields["icon"] = v == null || mute ? "\uE74F" : Value == 0 ? "\uE992" : Value < 34 ? "\uE993" : Value < 67 ? "\uE994" : "\uE995";
    }

    string? nameId;
    void With(Action<CoreAudio.IAudioEndpointVolume?> use)
    {
        var d = CoreAudio.Speakers();
        if (d == null) { Fields["device"] = ""; use(null); return; }
        CoreAudio.IAudioEndpointVolume? v = null;
        try
        {
            d.GetId(out var id);
            if (id != nameId) { Fields["device"] = CoreAudio.NameOf(d); nameId = id; }
            v = CoreAudio.Activate<CoreAudio.IAudioEndpointVolume>(d);
            use(v);
        }
        finally
        {
            if (v != null) Marshal.ReleaseComObject(v);
            Marshal.ReleaseComObject(d);
        }
    }

    public void Command(string cmd, double at)
    {
        try
        {
            With(v =>
            {
                if (v == null) return;
                v.GetMasterVolumeLevelScalar(out var level);
                v.GetMute(out var mute);
                if (cmd == "mute") v.SetMute(!mute, ref context);
                else
                {
                    double to = cmd switch { "up" => Math.Round(level * 50 + 1) / 50, "down" => Math.Round(level * 50 - 1) / 50, "set" => at, _ => level };
                    v.SetMasterVolumeLevelScalar((float)Math.Clamp(to, 0, 1), ref context);
                    if (mute && cmd is ("up" or "set")) v.SetMute(false, ref context);
                }
                Read(v);
            });
        }
        catch (Exception ex) { Log.Error($"volume: {ex.Message}"); }
    }
}
