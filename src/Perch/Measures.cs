using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media;
using Windows.Media.Control;

namespace Perch;

/// <summary>Fixed-size ring buffer of past values, used by graphs and auto-scaling.</summary>
sealed class History(int capacity)
{
    readonly double[] buf = new double[capacity];
    int start, count;

    public int Count => count;

    public void Push(double v)
    {
        if (count < buf.Length) { buf[(start + count) % buf.Length] = v; count++; }
        else { buf[start] = v; start = (start + 1) % buf.Length; }
    }

    /// <summary>Index 0 is the oldest sample.</summary>
    public double this[int i] => buf[(start + i) % buf.Length];

    public double Max(int lastN)
    {
        double m = 0;
        int n = Math.Min(lastN, count);
        for (int i = count - n; i < count; i++) m = Math.Max(m, this[i]);
        return m;
    }
}

/// <summary>A data source. Each tick it refreshes Value (a number) and optional named Fields.</summary>
abstract class Measure
{
    public string Name { get; private set; } = "";
    public double Value;
    public double Min = 0, Max = 100;
    public bool AutoMax;
    public int IntervalMs;
    public string? Error;
    public readonly Dictionary<string, object?> Fields = new(StringComparer.OrdinalIgnoreCase);
    public readonly History History = new(600);
    protected Props P = null!;
    protected Skin Skin = null!;
    long nextDue;
    string? lastLoggedError;

    public static Measure Create(string name, Props p)
    {
        var type = (p.Str("type") ?? "").Trim().ToLowerInvariant();
        return type switch
        {
            "cpu" => new CpuMeasure(),
            "memory" or "ram" => new MemoryMeasure(),
            "disk" or "drive" => new DiskMeasure(),
            "network" or "net" => new NetworkMeasure(),
            "battery" => new BatteryMeasure(),
            "uptime" => new UptimeMeasure(),
            "time" or "clock" => new TimeMeasure(),
            "file" or "textfile" => new FileMeasure(),
            "weather" => new WeatherMeasure(),
            "discord" => new DiscordMeasure(),
            "audio" or "sound" => new AudioMeasure(),
            "volume" => new VolumeMeasure(),
            "gpu" or "graphics" => new GpuMeasure(),
            "calendar" => new CalendarMeasure(),
            "countdown" => new CountdownMeasure(),
            "focus" or "timer" => new FocusMeasure(),
            "todo" => new TodoMeasure(),
            "photos" => new PhotosMeasure(),
            "media" or "nowplaying" => new MediaMeasure(),
            "" => throw new SkinException($"measure \"{name}\" is missing \"type\""),
            _ => throw new SkinException($"measure \"{name}\": unknown type \"{type}\". Available: cpu, memory, disk, network, battery, uptime, time, file, weather, media, discord, audio, volume, gpu, calendar, countdown, focus, todo, photos"),
        };
    }

    /// <summary>The measure as written, with variables filled in: two with the same one are interchangeable.</summary>
    public string Signature = "";

    public void MoveTo(Skin skin) => Skin = skin;

    public void Setup(string name, Props p, Skin skin)
    {
        Name = name;
        P = p;
        Skin = skin;
        IntervalMs = (int)Math.Max(0, p.Num("interval", DefaultInterval));
        Init();
        if (p.Has("min")) Min = p.Num("min", 0);
        if (p.Has("max")) { Max = p.Num("max", 100); AutoMax = false; }
    }

    protected virtual int DefaultInterval => 1000;
    protected virtual void Init() { }
    protected abstract void Update();

    /// <summary>What {name} shows in text when no field is given.</summary>
    public virtual object? Display => Value;

    /// <summary>Smallest scale an auto-scaling measure will use (stops idle graphs looking noisy).</summary>
    public virtual double AutoFloor => 1;

    public double EffectiveMax => AutoMax ? Math.Max(History.Max(120) * 1.1, AutoFloor) : Max;

    public double Fraction
    {
        get
        {
            double mx = EffectiveMax;
            return mx <= Min ? 0 : Math.Clamp((Value - Min) / (mx - Min), 0, 1);
        }
    }

    /// <summary>What a click anywhere on the widget should do while this still has to be set up.</summary>
    public virtual string? SetupAction => null;

    /// <summary>Nothing changed in the last update, so there is no need to draw again.</summary>
    protected bool Still;

    /// <summary>Returns true if there may be something new to draw.</summary>
    public bool Tick(long nowMs, bool force)
    {
        if (!force && nowMs < nextDue) return false;
        nextDue = nowMs + IntervalMs;
        try
        {
            Update();
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            if (ex.Message != lastLoggedError) { lastLoggedError = ex.Message; Log.Error($"{Skin.Name}/{Name}: {ex.Message}"); }
        }
        History.Push(Value);
        return !Still;
    }

    public object? Get(string? field)
    {
        if (field == null) return Display;
        if (Fields.TryGetValue(field, out var v)) return v;
        return field.ToLowerInvariant() switch
        {
            "value" => Value,
            "percent" => Fraction * 100,
            "max" => EffectiveMax,
            "min" => Min,
            "error" => Error,
            _ => null,
        };
    }

    public virtual void Dispose() { }
}

sealed class CpuMeasure : Measure
{
    int core = -1;
    long prevIdle, prevTotal;
    bool primed;

    protected override void Init()
    {
        core = (int)P.Num("core", -1);
        Fields["cores"] = (double)Environment.ProcessorCount;
    }

    protected override void Update()
    {
        long idle, total;
        if (core < 0)
        {
            if (!Native.GetSystemTimes(out idle, out long kernel, out long user)) return;
            total = kernel + user; // kernel time includes idle time
        }
        else
        {
            var all = Native.ProcessorTimes();
            if (core >= all.Length) throw new SkinException($"CPU core {core} does not exist (this PC has {all.Length})");
            idle = all[core].Idle;
            total = all[core].Kernel + all[core].User;
        }
        if (primed)
        {
            long dt = total - prevTotal, di = idle - prevIdle;
            if (dt > 0) Value = Math.Clamp((1.0 - (double)di / dt) * 100, 0, 100);
        }
        prevIdle = idle;
        prevTotal = total;
        primed = true;
    }
}

sealed class MemoryMeasure : Measure
{
    protected override void Update()
    {
        var s = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref s)) return;
        double total = s.ullTotalPhys, free = s.ullAvailPhys, used = total - free;
        Value = total > 0 ? used / total * 100 : 0;
        Fields["total"] = total;
        Fields["used"] = used;
        Fields["free"] = free;
    }
}

sealed class DiskMeasure : Measure
{
    string drive = @"C:\";
    protected override int DefaultInterval => 10000;

    protected override void Init()
    {
        var d = (P.Str("drive", "C:") ?? "C:").Trim();
        if (d.Length == 1) d += ":";
        if (!d.EndsWith('\\')) d += "\\";
        drive = d;
        Fields["name"] = d.TrimEnd('\\');
    }

    protected override void Update()
    {
        var di = new DriveInfo(drive);
        if (!di.IsReady)
        {
            Value = 0;
            Fields["label"] = "Not available";
            Fields["present"] = false;
            return;
        }
        double total = di.TotalSize, free = di.TotalFreeSpace;
        Value = total > 0 ? (total - free) / total * 100 : 0;
        Fields["present"] = true;
        Fields["total"] = total;
        Fields["free"] = free;
        Fields["used"] = total - free;
        Fields["label"] = string.IsNullOrWhiteSpace(di.VolumeLabel) ? "Local Disk" : di.VolumeLabel;
        Fields["format"] = di.DriveFormat;
    }
}

sealed class NetworkMeasure : Measure
{
    string direction = "total";
    string? filter;
    NetworkInterface[] nics = [];
    long lastScan;
    bool scanned;
    readonly Dictionary<string, (long rx, long tx)> prev = new();
    readonly Stopwatch clock = new();
    bool primed;

    // Virtual adapters and VPN tunnels are skipped by default: their traffic also passes through the
    // physical adapter, so counting them would double the numbers. Use "interface" to pick one explicitly.
    static readonly string[] VirtualHints = ["Hyper-V", "VirtualBox", "VMware", "Virtual Adapter", "WAN Miniport", "Bluetooth",
        "Loopback", "vEthernet", "Tunnel", "VPN", "TAP-", "WireGuard", "NordLynx", "Wintun", "ZeroTier", "Tailscale"];

    protected override void Init()
    {
        direction = (P.Str("direction", "total") ?? "total").Trim().ToLowerInvariant();
        filter = P.Str("interface");
        AutoMax = true;
        Min = 0;
        Fields["in"] = 0.0;
        Fields["out"] = 0.0;
        Fields["total"] = 0.0;
    }

    public override double AutoFloor => 32 * 1024;
    public override object? Display => Fmt.Bytes(Value) + "/s";

    protected override void Update()
    {
        long now = Environment.TickCount64;
        if (!scanned || now - lastScan > 30000)
        {
            scanned = true;
            lastScan = now;
            nics = NetworkInterface.GetAllNetworkInterfaces().Where(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                (filter != null
                    ? n.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || n.Description.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    : !VirtualHints.Any(h => n.Description.Contains(h, StringComparison.OrdinalIgnoreCase) || n.Name.Contains(h, StringComparison.OrdinalIgnoreCase))))
                .ToArray();
        }

        long sumRx = 0, sumTx = 0, dRx = 0, dTx = 0;
        foreach (var nic in nics)
        {
            try
            {
                var st = nic.GetIPStatistics();
                long rx = st.BytesReceived, tx = st.BytesSent;
                sumRx += rx;
                sumTx += tx;
                if (prev.TryGetValue(nic.Id, out var p))
                {
                    dRx += Math.Max(0, rx - p.rx);
                    dTx += Math.Max(0, tx - p.tx);
                }
                prev[nic.Id] = (rx, tx);
            }
            catch { /* adapter went away */ }
        }

        double secs = clock.Elapsed.TotalSeconds;
        clock.Restart();
        double rateIn = 0, rateOut = 0;
        if (primed && secs > 0.05) { rateIn = dRx / secs; rateOut = dTx / secs; }
        primed = true;

        Fields["in"] = rateIn;
        Fields["out"] = rateOut;
        Fields["total"] = rateIn + rateOut;
        Fields["receivedTotal"] = (double)sumRx;
        Fields["sentTotal"] = (double)sumTx;
        Value = direction switch
        {
            "in" or "down" or "download" or "received" => rateIn,
            "out" or "up" or "upload" or "sent" => rateOut,
            _ => rateIn + rateOut,
        };
    }
}

sealed class BatteryMeasure : Measure
{
    protected override int DefaultInterval => 5000;

    protected override void Update()
    {
        if (!Native.GetSystemPowerStatus(out var s)) return;
        bool none = s.BatteryFlag == 255 || (s.BatteryFlag & 128) != 0;
        bool plugged = s.ACLineStatus == 1;
        bool charging = (s.BatteryFlag & 8) != 0;
        Value = none ? 100 : s.BatteryLifePercent == 255 ? 0 : s.BatteryLifePercent;
        Fields["present"] = !none;
        Fields["charging"] = charging;
        Fields["plugged"] = plugged;
        Fields["status"] = none ? "No battery" : charging ? "Charging" : plugged ? "Plugged in" : "On battery";
        Fields["remaining"] = !none && !plugged && s.BatteryLifeTime > 0 ? Fmt.Duration(TimeSpan.FromSeconds(s.BatteryLifeTime)) : "";
    }
}

sealed class UptimeMeasure : Measure
{
    protected override int DefaultInterval => 10000;
    public override object? Display => Fmt.Duration(TimeSpan.FromSeconds(Value));

    protected override void Update()
    {
        var t = TimeSpan.FromMilliseconds(Environment.TickCount64);
        Value = t.TotalSeconds;
        Max = Math.Max(Value, 1);
        Fields["days"] = (double)(int)t.TotalDays;
        Fields["hours"] = (double)t.Hours;
        Fields["minutes"] = (double)t.Minutes;
    }
}

sealed class TimeMeasure : Measure
{
    TimeZoneInfo? zone;
    DateTime now = DateTime.Now;

    protected override int DefaultInterval => 0; // every skin tick
    public override object? Display => now;

    protected override void Init()
    {
        Max = 60;
        var z = P.Str("timezone");
        if (!string.IsNullOrWhiteSpace(z))
        {
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(z); }
            catch { throw new SkinException($"measure \"{Name}\": unknown timezone \"{z}\" (use e.g. \"Pacific Standard Time\" or \"Europe/London\")"); }
        }
    }

    protected override void Update()
    {
        now = zone == null ? DateTime.Now : TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone);
        Value = now.Second;
        Fields["now"] = now;
        Fields["hour"] = (double)now.Hour;
        Fields["hour12"] = (double)(now.Hour % 12 == 0 ? 12 : now.Hour % 12);
        Fields["minute"] = (double)now.Minute;
        Fields["second"] = (double)now.Second;
        Fields["minutef"] = now.Minute + now.Second / 60.0;
        Fields["hourf"] = now.Hour % 12 + now.Minute / 60.0;
        Fields["hour24f"] = now.Hour + now.Minute / 60.0;
        Fields["secondf"] = now.Second + now.Millisecond / 1000.0;
        Fields["dayProgress"] = now.TimeOfDay.TotalSeconds / 864.0;
        Fields["dayOfYear"] = (double)now.DayOfYear;
        Fields["hourWord"] = Words.Hour(now);
        Fields["minuteWord"] = Words.Minute(now);
        Fields["partWord"] = Words.Part(now);
        if (zone == null) return;
        // How far ahead or behind this PC's own time the place is.
        var gap = zone.GetUtcOffset(DateTime.UtcNow) - TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow);
        var by = Math.Abs(gap.TotalHours).ToString("0.##") + "h";
        Fields["gap"] = gap == TimeSpan.Zero ? "same time" : gap > TimeSpan.Zero ? "+" + by : "\u2212" + by;
        int day = (now.Date - DateTime.Now.Date).Days;
        Fields["when"] = day == 0 ? "Today" : day > 0 ? "Tomorrow" : "Yesterday";
        Fields["sky"] = now.Hour is >= 6 and < 19 ? "\uE706" : "\uE708"; // sun or moon
    }
}

sealed class FileMeasure : Measure
{
    string path = "";
    DateTime lastWrite;
    string content = "";
    int maxChars;

    protected override int DefaultInterval => 2000;
    public override object? Display => content;

    protected override void Init()
    {
        var p = P.Str("path") ?? throw new SkinException($"measure \"{Name}\": \"path\" is required");
        p = Environment.ExpandEnvironmentVariables(p);
        path = Path.IsPathRooted(p) ? p : Path.Combine(P.Folder, p);
        maxChars = (int)P.Num("maxChars", 4000);
    }

    protected override void Update()
    {
        var fi = new FileInfo(path);
        if (!fi.Exists) { content = P.Str("emptyText", "") ?? ""; lastWrite = default; return; }
        if (fi.LastWriteTimeUtc == lastWrite) return;
        lastWrite = fi.LastWriteTimeUtc;
        var text = Json.ReadShared(path).Replace("\r\n", "\n").TrimEnd();
        content = text.Length > maxChars ? text[..maxChars] + "…" : text;
        Fields["lines"] = (double)(content.Length == 0 ? 0 : content.Split('\n').Length);
        Value = content.Length;
    }
}

/// <summary>Current conditions + 3 day forecast from Open-Meteo (free, no API key).</summary>
sealed class WeatherMeasure : Measure
{
    static readonly HttpClient Http = CreateClient();
    string lat = "", lon = "";
    bool fahrenheit, busy, loaded;

    /// <summary>No usable coordinates yet: clicking the widget opens the location picker.</summary>
    public bool NeedsLocation { get; private set; }

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Perch-Widgets/1.0");
        return c;
    }

    protected override int DefaultInterval => 15 * 60 * 1000;
    public override object? Display => loaded ? Value : "--";

    protected override void Init()
    {
        lat = ParseCoordinate(P.Str("latitude") ?? P.Str("lat") ?? "");
        lon = ParseCoordinate(P.Str("longitude") ?? P.Str("lon") ?? "");
        fahrenheit = (P.Str("units", "fahrenheit") ?? "").Trim().StartsWith("f", StringComparison.OrdinalIgnoreCase);
        Min = fahrenheit ? -20 : -30;
        Max = fahrenheit ? 110 : 45;
        Fields["unit"] = fahrenheit ? "°F" : "°C";
        Fields["windUnit"] = fahrenheit ? "mph" : "km/h";
        Fields["loaded"] = false;
        Fields["desc"] = "Loading weather…";
        Fields["icon"] = "";
        NeedsLocation = !double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out _) ||
                        !double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        if (NeedsLocation) Fields["desc"] = "Click to set city";
    }

    protected override void Update()
    {
        if (NeedsLocation) return;
        if (!busy) _ = FetchAsync();
    }

    static readonly System.Text.RegularExpressions.Regex Dms = new(
        @"^\s*(?<d>\d+(?:\.\d+)?)\s*°\s*(?:(?<m>\d+(?:\.\d+)?)\s*['′]\s*)?(?:(?<s>\d+(?:\.\d+)?)\s*(?:""|″|'')\s*)?(?<h>[NSEWnsew])?\s*$");

    /// <summary>Accepts "40.7128", "-74.0060" or degrees-minutes-seconds like 40°42'46.0"N / 74°00'22.0"W.</summary>
    static string ParseCoordinate(string s)
    {
        s = s.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return s;
        var m = Dms.Match(s);
        if (!m.Success) return s;
        double v = double.Parse(m.Groups["d"].Value, CultureInfo.InvariantCulture);
        if (m.Groups["m"].Success) v += double.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture) / 60;
        if (m.Groups["s"].Success) v += double.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) / 3600;
        if (m.Groups["h"].Value.ToUpperInvariant() is "S" or "W") v = -v;
        return v.ToString("0.######", CultureInfo.InvariantCulture);
    }

    static readonly Dictionary<string, (Task<string> reply, DateTime at)> Replies = new();

    /// <summary>One request per place, shared by every look and preview, so switching looks doesn't ask again.</summary>
    static Task<string> Shared(string url)
    {
        if (Replies.TryGetValue(url, out var r) && !r.reply.IsFaulted && !r.reply.IsCanceled && DateTime.UtcNow - r.at < TimeSpan.FromMinutes(14)) return r.reply;
        var t = Http.GetStringAsync(url);
        Replies[url] = (t, DateTime.UtcNow);
        return t;
    }

    async Task FetchAsync()
    {
        busy = true;
        try
        {
            var url = "https://api.open-meteo.com/v1/forecast" +
                      $"?latitude={lat}&longitude={lon}" +
                      "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,wind_speed_10m,is_day" +
                      "&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=4" +
                      (fahrenheit ? "&temperature_unit=fahrenheit&wind_speed_unit=mph" : "");
            var root = JsonNode.Parse(await Shared(url))!;
            var cur = root["current"]!;
            var daily = root["daily"]!;
            int code = cur["weather_code"]!.GetValue<int>();
            bool day = cur["is_day"]?.GetValue<int>() != 0;
            var (desc, icon) = Describe(code, day);

            Value = cur["temperature_2m"]!.GetValue<double>();
            Fields["temp"] = Value;
            Fields["feels"] = cur["apparent_temperature"]!.GetValue<double>();
            Fields["humidity"] = cur["relative_humidity_2m"]!.GetValue<double>();
            Fields["wind"] = cur["wind_speed_10m"]!.GetValue<double>();
            Fields["code"] = (double)code;
            Fields["desc"] = desc;
            Fields["icon"] = icon;
            Fields["glyph"] = Glyph(code, day);
            Fields["high"] = daily["temperature_2m_max"]![0]!.GetValue<double>();
            Fields["low"] = daily["temperature_2m_min"]![0]!.GetValue<double>();
            for (int i = 1; i <= 3; i++)
            {
                var date = DateTime.Parse(daily["time"]![i]!.GetValue<string>(), CultureInfo.InvariantCulture);
                var (dDesc, dIcon) = Describe(daily["weather_code"]![i]!.GetValue<int>(), true);
                Fields[$"day{i}Name"] = date.ToString("ddd", CultureInfo.CurrentCulture);
                Fields[$"day{i}High"] = daily["temperature_2m_max"]![i]!.GetValue<double>();
                Fields[$"day{i}Low"] = daily["temperature_2m_min"]![i]!.GetValue<double>();
                Fields[$"day{i}Icon"] = dIcon;
                Fields[$"day{i}Glyph"] = Glyph(daily["weather_code"]![i]!.GetValue<int>(), true);
                Fields[$"day{i}Desc"] = dDesc;
            }
            Fields["updated"] = DateTime.Now;
            Fields["loaded"] = true;
            loaded = true;
            Error = null;
        }
        catch (Exception ex)
        {
            Error = ex.Message;
            if (!loaded) Fields["desc"] = "Weather unavailable (retrying later)";
            Log.Error($"{Skin.Name}/{Name}: weather fetch failed: {ex.Message}");
        }
        finally { busy = false; }
    }

    /// <summary>Outline icon (Segoe Fluent Icons; rain/snow fall back to Segoe UI Symbol).</summary>
    static string Glyph(int code, bool day) => code switch
    {
        0 or 1 => day ? "\uE706" : "\uE708",
        2 or 3 or 45 or 48 => "\uE753",
        >= 71 and <= 77 or 85 or 86 => "\u2744",
        >= 95 => "\uE945",
        >= 51 and <= 82 => "\u2602",
        _ => "\uE753",
    };

    static (string desc, string icon) Describe(int code, bool day) => code switch
    {
        0 => ("Clear", day ? "\u2600" : "\u263E"),
        1 => (day ? "Mostly sunny" : "Mostly clear", day ? "\u26C5" : "\u263E"),
        2 => ("Partly cloudy", "\u26C5"),
        3 => ("Overcast", "\u2601"),
        45 or 48 => ("Fog", "\u2601"),
        >= 51 and <= 57 => ("Drizzle", "\u2602"),
        >= 61 and <= 67 => ("Rain", "\u2602"),
        >= 71 and <= 77 => ("Snow", "\u2744"),
        >= 80 and <= 82 => ("Showers", "\u2602"),
        85 or 86 => ("Snow showers", "\u2744"),
        >= 95 => ("Thunderstorms", "\u26A1"),
        _ => ("—", "\u2601"),
    };
}

/// <summary>
/// Whatever is playing in Spotify, a browser, Media Player, etc. (Windows media session).
/// With several players it follows the one that started last. "app": "spotify" makes it follow only that app.
/// </summary>
sealed class MediaMeasure : Measure, IPicture
{
    static GlobalSystemMediaTransportControlsSessionManager? manager;
    static Task<GlobalSystemMediaTransportControlsSessionManager>? managerTask;
    bool busy;
    string title = "";
    string trackKey = "";
    int coverTries;
    byte[]? coverBytes;

    public const string PlayGlyph = "\uE768", PauseGlyph = "\uE769", RepeatAllGlyph = "\uE8EE", RepeatOneGlyph = "\uE8ED";
    public override object? Display => title;

    /// <summary>Only follow the app whose id contains this, e.g. "spotify". Null = whatever Windows considers current.</summary>
    public string? App { get; private set; }

    /// <summary>Id of the app being shown, so buttons act on what the widget shows.</summary>
    public string? Shown { get; private set; }

    /// <summary>The current track's cover art, if the player provides one.</summary>
    public ImageSource? Cover { get; private set; }
    public ImageSource? Picture => Cover;

    protected override void Init()
    {
        Max = 100;
        App = P.Str("app") is string a && a.Trim().Length > 0 ? a.Trim() : null;
        Clear();
    }

    void Clear()
    {
        title = P.Str("emptyText", "Nothing playing") ?? "";
        Fields["title"] = title;
        Fields["artist"] = "";
        Fields["album"] = "";
        Fields["app"] = "";
        Fields["status"] = "Stopped";
        Fields["playing"] = false;
        Fields["playIcon"] = PlayGlyph;
        Fields["position"] = "";
        Fields["duration"] = "";
        Fields["idle"] = true;
        Fields["spotify"] = false;
        Fields["icon"] = "\uE8D6";
        Fields["hasSpotify"] = MediaApps.HasSpotify;
        Shown = null;
        Fields["shuffle"] = Fields["canShuffle"] = false;
        Fields["repeat"] = Fields["canRepeat"] = false;
        Fields["repeatIcon"] = RepeatAllGlyph;
        Fields["canSeek"] = Fields["canNext"] = Fields["canPrev"] = false;
        trackKey = "";
        SetCover(null);
        Value = 0;
    }

    void SetCover(byte[]? bytes)
    {
        coverBytes = bytes;
        Cover = bytes == null ? null : CoverArt.Decode(bytes);
        Fields["cover"] = Cover != null;
    }

    static async Task<GlobalSystemMediaTransportControlsSessionManager> GetManager()
    {
        if (manager != null) return manager;
        managerTask ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
        manager = await managerTask;
        return manager;
    }

    protected override void Update()
    {
        if (!busy) _ = RefreshAsync();
    }

    async Task RefreshAsync()
    {
        busy = true;
        try
        {
            var session = Pick(await GetManager(), App, Shown);
            if (session == null) { Clear(); return; }
            Shown = session.SourceAppUserModelId;
            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            title = string.IsNullOrWhiteSpace(props?.Title) ? "Unknown title" : props!.Title;
            Fields["title"] = title;
            Fields["artist"] = props?.Artist ?? "";
            Fields["album"] = props?.AlbumTitle ?? "";
            Fields["app"] = MediaApps.IsSpotify(Shown) ? "Spotify" : MediaApps.Site(Shown, title) ?? PrettyApp(Shown);
            Fields["spotify"] = MediaApps.IsSpotify(Shown);
            Fields["icon"] = playback?.PlaybackType == MediaPlaybackType.Video || MediaApps.IsVideoSite(Fields["app"] as string) ? "\uE8B2" : "\uE8D6";
            Fields["status"] = playback?.PlaybackStatus.ToString() ?? "";
            Fields["playing"] = playing;
            Fields["playIcon"] = playing ? PauseGlyph : PlayGlyph;
            Fields["idle"] = false;

            var controls = playback?.Controls;
            var repeat = playback?.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None;
            Fields["canShuffle"] = controls?.IsShuffleEnabled ?? false;
            Fields["shuffle"] = playback?.IsShuffleActive ?? false;
            Fields["canRepeat"] = controls?.IsRepeatEnabled ?? false;
            Fields["repeat"] = repeat != MediaPlaybackAutoRepeatMode.None;
            Fields["repeatIcon"] = repeat == MediaPlaybackAutoRepeatMode.Track ? RepeatOneGlyph : RepeatAllGlyph;
            Fields["canSeek"] = controls?.IsPlaybackPositionEnabled ?? false;
            Fields["canNext"] = controls?.IsNextEnabled ?? false;
            Fields["canPrev"] = controls?.IsPreviousEnabled ?? false;

            var length = timeline.EndTime - timeline.StartTime;
            var pos = timeline.Position - timeline.StartTime;
            var sinceUpdate = DateTimeOffset.Now - timeline.LastUpdatedTime;
            if (playing && sinceUpdate > TimeSpan.Zero && sinceUpdate < TimeSpan.FromHours(6)) pos += sinceUpdate;
            if (length.TotalSeconds >= 1)
            {
                if (pos > length) pos = length;
                if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
                Value = pos.TotalSeconds / length.TotalSeconds * 100;
                Fields["position"] = Fmt.Clock(pos);
                Fields["duration"] = Fmt.Clock(length);
            }
            else
            {
                Value = 0;
                Fields["position"] = "";
                Fields["duration"] = "";
            }
            await RefreshCover(props);
        }
        catch (Exception ex) { Error = ex.Message; }
        finally { busy = false; }
    }

    /// <summary>Reads the cover when the track changes. Players often send it a moment after the title, so look a few times.</summary>
    async Task RefreshCover(GlobalSystemMediaTransportControlsSessionMediaProperties? props)
    {
        var key = $"{props?.Title}\n{props?.Artist}\n{props?.AlbumTitle}";
        if (key != trackKey) { trackKey = key; coverTries = 6; }
        if (coverTries <= 0) return;
        coverTries--;
        byte[]? bytes = null;
        if (props?.Thumbnail != null)
        {
            try
            {
                using var ras = await props.Thumbnail.OpenReadAsync();
                using var stream = ras.AsStreamForRead();
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                if (copy.Length > 0) bytes = copy.ToArray();
            }
            catch (Exception) { /* the player replaced it while we were reading; the next try gets the new one */ }
        }
        if (bytes == null) { if (coverTries == 0) SetCover(null); return; }
        if (coverBytes == null || !bytes.AsSpan().SequenceEqual(coverBytes)) SetCover(bytes);
    }

    /// <summary>When each player was last seen to start playing, so the newest one wins.</summary>
    static readonly Dictionary<string, (bool playing, long since)> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The session to show or control. The player that started most recently wins; when everything is paused the widget
    /// stays on <paramref name="shown"/>, so pausing a song doesn't make it jump to an old video.
    /// </summary>
    static GlobalSystemMediaTransportControlsSession? Pick(GlobalSystemMediaTransportControlsSessionManager m, string? app, string? shown)
    {
        var all = m.GetSessions().Where(s => app == null || (s.SourceAppUserModelId ?? "").Contains(app, StringComparison.OrdinalIgnoreCase)).ToList();
        GlobalSystemMediaTransportControlsSession? best = null, same = null;
        long newest = long.MinValue;
        var current = m.GetCurrentSession()?.SourceAppUserModelId;
        foreach (var s in all)
        {
            var id = s.SourceAppUserModelId ?? "";
            bool playing;
            try { playing = s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
            catch (Exception) { continue; } // the player has just closed
            bool known = Seen.TryGetValue(id, out var was);
            // Players already going when Perch starts: Windows' own pick counts as the newest.
            if (!known) was = (playing, playing ? (id == current ? 1 : 0) : -1);
            else if (playing != was.playing) was = (playing, playing ? Environment.TickCount64 : was.since);
            Seen[id] = was;
            if (id.Equals(shown, StringComparison.OrdinalIgnoreCase)) same ??= s;
            if (playing && was.since > newest) { newest = was.since; best = s; }
        }
        return best ?? same ?? all.FirstOrDefault(s => s.SourceAppUserModelId == current) ?? all.FirstOrDefault();
    }

    static string PrettyApp(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        var s = id;
        int bang = s.LastIndexOf('!');
        if (bang >= 0) s = s[(bang + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        int dot = s.LastIndexOf('.');
        if (dot >= 0 && dot < s.Length - 1) s = s[(dot + 1)..];
        s = s.ToLowerInvariant() switch
        {
            "zunemusic" => "Media Player",
            "msedge" => "Edge",
            "308046b0af4a39cb" or "firefox" => "Firefox",
            "zunevideo" => "Movies & TV",
            "vlc" => "VLC",
            _ => s,
        };
        return s.Length > 0 ? char.ToUpper(s[0], CultureInfo.CurrentCulture) + s[1..] : s;
    }

    /// <summary>Runs a "media:" click action. <paramref name="at"/> is how far along the clicked element the mouse was (0..1), for seeking.</summary>
    public static async void Command(string cmd, string? app = null, string? shown = null, double at = 0)
    {
        try
        {
            if (cmd == "open") { MediaApps.Open(shown); return; }
            var manager = await GetManager();
            var session = manager.GetSessions().FirstOrDefault(s => shown != null && s.SourceAppUserModelId == shown) ?? Pick(manager, app, shown);
            if (session == null) return;
            switch (cmd)
            {
                case "playpause": case "toggle": await session.TryTogglePlayPauseAsync(); break;
                case "play": await session.TryPlayAsync(); break;
                case "pause": await session.TryPauseAsync(); break;
                case "stop": await session.TryStopAsync(); break;
                case "next": await session.TrySkipNextAsync(); break;
                case "prev": case "previous": await session.TrySkipPreviousAsync(); break;
                case "shuffle": await session.TryChangeShuffleActiveAsync(!(session.GetPlaybackInfo().IsShuffleActive ?? false)); break;
                case "repeat":
                    await session.TryChangeAutoRepeatModeAsync(session.GetPlaybackInfo().AutoRepeatMode switch
                    {
                        MediaPlaybackAutoRepeatMode.List => MediaPlaybackAutoRepeatMode.Track,
                        MediaPlaybackAutoRepeatMode.Track => MediaPlaybackAutoRepeatMode.None,
                        _ => MediaPlaybackAutoRepeatMode.List,
                    });
                    break;
                case "seek":
                    var t = session.GetTimelineProperties();
                    var length = t.EndTime - t.StartTime;
                    if (length > TimeSpan.Zero) await session.TryChangePlaybackPositionAsync((t.StartTime + length * Math.Clamp(at, 0, 1)).Ticks);
                    break;
                default: Log.Error($"unknown media command \"{cmd}\""); break;
            }
        }
        catch (Exception ex) { Log.Error(ex, "media command"); }
    }
}

/// <summary>Turns the picture a player hands Windows into a cover that can be drawn.</summary>
static class CoverArt
{
    public static ImageSource? Decode(byte[] bytes)
    {
        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(bytes);
            bi.EndInit();
            bi.Freeze();
            return Trim(bi);
        }
        catch (Exception ex) { Log.Error($"cover art: {ex.Message}"); return null; }
    }

    /// <summary>
    /// Spotify hands Windows its cover inset in a transparent square with a logo strip underneath.
    /// If both sides are see-through, keep just the square cover between them; otherwise leave the picture alone.
    /// </summary>
    static BitmapSource Trim(BitmapSource src)
    {
        int w = src.PixelWidth, h = src.PixelHeight;
        if (w != h || w < 32) return src;
        var px = new byte[w * h * 4];
        new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0).CopyPixels(px, w * 4, 0);
        bool Solid(int x, int y) => px[(y * w + x) * 4 + 3] > 200;
        int row = h / 3, left = 0, right = w - 1, top = 0;
        while (left < w && !Solid(left, row)) left++;
        while (right > left && !Solid(right, row)) right--;
        int size = right - left + 1;
        if (left < 4 || w - 1 - right < 4 || size < w / 2) return src;
        while (top < row && !Solid(left + size / 2, top)) top++;
        if (top + size > h) return src;
        var cropped = new CroppedBitmap(src, new Int32Rect(left, top, size, size));
        cropped.Freeze();
        return cropped;
    }
}
