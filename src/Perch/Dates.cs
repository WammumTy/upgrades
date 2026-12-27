using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Perch;

/// <summary>A widget's _variables.json: the choices made in Perch that all of its looks share.</summary>
static class WidgetSettings
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static string FileOf(string widget) => Path.Combine(Paths.Skins, widget, "_variables.json");

    public static string Get(string widget, string key)
    {
        try { return File.Exists(FileOf(widget)) && Json.ParseFile(FileOf(widget)) is JsonObject o ? Json.AsString(o[key]) : ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>Saves values, keeping anything else in the file. The widget reloads by itself.</summary>
    public static void Set(string widget, params (string key, string value)[] values)
    {
        JsonObject o;
        try { o = File.Exists(FileOf(widget)) && Json.ParseFile(FileOf(widget)) is JsonObject old ? old : new JsonObject(); }
        catch (JsonException) { o = new JsonObject(); }
        foreach (var (k, v) in values) o[k] = v;
        Directory.CreateDirectory(Path.GetDirectoryName(FileOf(widget))!);
        File.WriteAllText(FileOf(widget), o.ToJsonString(Options));
    }
}

/// <summary>Numbers as words, for the clock that spells the time.</summary>
static class Words
{
    static readonly string[] Small = "zero one two three four five six seven eight nine ten eleven twelve thirteen fourteen fifteen sixteen seventeen eighteen nineteen".Split(' ');
    static readonly string[] Tens = "- - twenty thirty forty fifty".Split(' ');

    public static string Number(int n) => n < 20 ? Small[n] : Tens[n / 10] + (n % 10 == 0 ? "" : "-" + Small[n % 10]);
    public static string Hour(DateTime t) => Number(t.Hour % 12 == 0 ? 12 : t.Hour % 12);
    public static string Minute(DateTime t) => t.Minute == 0 ? "o\u2019clock" : t.Minute < 10 ? "oh " + Number(t.Minute) : Number(t.Minute);
    public static string Part(DateTime t) => t.Hour < 5 ? "at night" : t.Hour < 12 ? "in the morning" : t.Hour < 17 ? "in the afternoon" : t.Hour < 21 ? "in the evening" : "at night";
}

/// <summary>A month and the year around it. Actions: calendar:next, calendar:prev, calendar:today.</summary>
sealed class CalendarMeasure : Measure
{
    int offset;
    public DateTime Today { get; private set; } = DateTime.Today;
    public DateTime Month { get; private set; }
    public static DayOfWeek FirstDay => CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    protected override void Init() => Update();

    protected override void Update()
    {
        Today = Now().Date;
        Month = new DateTime(Today.Year, Today.Month, 1).AddMonths(offset);
        int days = DateTime.IsLeapYear(Today.Year) ? 366 : 365;
        Min = 0;
        Max = days;
        Value = Today.DayOfYear;
        Fields["month"] = Month.ToString("MMMM");
        Fields["monthYear"] = Month.ToString("Y");
        Fields["year"] = Today.Year.ToString();
        Fields["day"] = Today.Day.ToString();
        Fields["dayName"] = Today.ToString("dddd");
        Fields["away"] = offset != 0;
        Fields["left"] = days - Today.DayOfYear == 1 ? "1 day left" : $"{days - Today.DayOfYear} days left";
        Fields["week"] = $"Week {ISOWeek.GetWeekOfYear(Today)}";
        var start = Today.AddDays(-(((int)Today.DayOfWeek - (int)FirstDay + 7) % 7));
        for (int i = 0; i < 7; i++)
        {
            var d = start.AddDays(i);
            Fields[$"w{i + 1}Name"] = Letter(d.DayOfWeek);
            Fields[$"w{i + 1}"] = d.Day.ToString();
            Fields[$"w{i + 1}Today"] = d == Today;
        }
    }

    /// <summary>Replaced by tests and pictures.</summary>
    internal static Func<DateTime> Now = () => DateTime.Now;

    public static string Letter(DayOfWeek d) => CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(d) is { Length: > 0 } s ? s[..1].ToUpper(CultureInfo.CurrentCulture) : "";

    public void Command(string cmd)
    {
        offset = cmd switch { "next" => offset + 1, "prev" => offset - 1, _ => 0 };
        offset = Math.Clamp(offset, -1200, 1200);
        Update();
    }
}

/// <summary>Shared by the two calendar drawings.</summary>
abstract class CalendarPart : Element
{
    protected readonly Rect R;
    protected readonly string Name;
    protected readonly Brush Text, Dim, Faint, Mark, OnMark;
    protected readonly Color? Glows;
    protected readonly bool Square;
    public override IEnumerable<string> MeasureRefs => [Name];

    protected CalendarPart(Props p) : base(p)
    {
        Name = p.Str("measure") ?? throw new SkinException($"{p.Where}: needs \"measure\" (one of type \"calendar\")");
        R = ReadRect(p);
        Text = Palette.Brush(p.GetColor("color") ?? p.ThemeColor("text", Colors.White));
        Dim = Palette.Brush(p.GetColor("dimColor") ?? p.ThemeColor("dim", Colors.Gray));
        Faint = Palette.Brush(p.GetColor("bg") ?? p.ThemeColor("faint", Color.FromArgb(0x22, 255, 255, 255)));
        Mark = Palette.Brush(p.GetColor("markColor") ?? p.ThemeColor("accent", Colors.DeepSkyBlue));
        OnMark = Palette.Brush(p.GetColor("onMarkColor") ?? p.ThemeColor("onAccent", Colors.Black));
        Glows = p.GetColor("glow");
        Square = (p.Str("shape") ?? "").Equals("square", StringComparison.OrdinalIgnoreCase);
    }

    protected void Spot(DrawingContext dc, Brush b, Point c, double r)
    {
        if (Square) dc.DrawRectangle(b, null, new Rect(c.X - r, c.Y - r, 2 * r, 2 * r));
        else dc.DrawEllipse(b, null, c, r, r);
    }
}

/// <summary>The days of the month under their weekdays, today marked.</summary>
sealed class MonthElement(Props p) : CalendarPart(p)
{
    readonly double size = p.Num("size", 13);
    readonly Typeface face = new(new FontFamily(p.Str("font") ?? p.Theme("font", "Segoe UI")), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    readonly Typeface bold = new(new FontFamily(p.Str("font") ?? p.Theme("font", "Segoe UI")), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = R;
        if (rc.Skin.Measure(Name) is not CalendarMeasure m) return;
        double w = R.Width / 7, h = R.Height / 7;
        void Put(string s, int col, double row, Brush b, Typeface f, double sz)
        {
            var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, f, sz, b, rc.PixelsPerDip);
            dc.DrawText(ft, new Point(R.X + (col + .5) * w - ft.Width / 2, R.Y + (row + .5) * h - ft.Height / 2));
        }
        int first = (int)CalendarMeasure.FirstDay;
        for (int i = 0; i < 7; i++) Put(CalendarMeasure.Letter((DayOfWeek)((first + i) % 7)), i, 0, Dim, bold, size * .85);
        int col0 = ((int)m.Month.DayOfWeek - first + 7) % 7, days = DateTime.DaysInMonth(m.Month.Year, m.Month.Month);
        for (int d = 1; d <= days; d++)
        {
            int k = col0 + d - 1;
            bool today = m.Month.AddDays(d - 1) == m.Today;
            if (today)
            {
                var c = new Point(R.X + (k % 7 + .5) * w, R.Y + (1 + k / 7 + .5) * h);
                if (Glows is Color g) Glow.Dot(dc, c, h * .47, g);
                Spot(dc, Mark, c, h * .47);
            }
            Put(d.ToString(), k % 7, 1 + k / 7, today ? OnMark : k % 7 is var n && (DayOfWeek)((first + n) % 7) is DayOfWeek.Saturday or DayOfWeek.Sunday ? Dim : Text, today ? bold : face, size);
        }
    }
}

/// <summary>A dot for every day of the year, a row per month: gone, today, still to come.</summary>
sealed class YearElement(Props p) : CalendarPart(p)
{
    public override void Render(DrawingContext dc, RenderContext rc, bool hovered)
    {
        Bounds = R;
        if (rc.Skin.Measure(Name) is not CalendarMeasure m) return;
        double w = R.Width / 31, h = R.Height / 12, r = Math.Min(w, h) * .32;
        for (int mo = 1; mo <= 12; mo++)
            for (int d = 1; d <= DateTime.DaysInMonth(m.Today.Year, mo); d++)
            {
                var day = new DateTime(m.Today.Year, mo, d);
                var c = new Point(R.X + (d - .5) * w, R.Y + (mo - .5) * h);
                if (day == m.Today && Glows is Color g) Glow.Dot(dc, c, r * 1.6, g);
                Spot(dc, day == m.Today ? Mark : day < m.Today ? Dim : Faint, c, day == m.Today ? r * 1.6 : r);
            }
    }
}

/// <summary>Days until (or since) a date picked in Perch.</summary>
sealed class CountdownMeasure : Measure
{
    DateTime? target;
    DateTime since;
    string title = "";

    public override string? SetupAction => target == null ? "countdown:pick" : null;

    protected override void Init()
    {
        target = DateTime.TryParse(P.Str("date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        since = DateTime.TryParse(P.Str("since"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var s) ? s : DateTime.Today;
        title = (P.Str("event") ?? "").Trim();
        if (title.StartsWith('$')) title = "";
        Update();
    }

    protected override void Update()
    {
        var now = CalendarMeasure.Now();
        Fields["setup"] = target == null;
        Fields["loaded"] = target != null;
        Fields["name"] = target == null ? "Countdown" : title.Length > 0 ? title : "Countdown";
        if (target is not DateTime t) { Fields["days"] = Fields["unit"] = Fields["until"] = Fields["date"] = Fields["clock"] = Fields["short"] = ""; Value = 0; return; }
        int days = (int)(t.Date - now.Date).TotalDays;
        var left = t - now;
        Fields["days"] = days == 0 ? "Today" : Math.Abs(days).ToString("N0");
        Fields["unit"] = days == 0 ? "" : Math.Abs(days) == 1 ? "day" : "days";
        Fields["date"] = t.ToString("D");
        Fields["short"] = t.ToString("MMM d, yyyy");
        Fields["until"] = days == 0 ? "it\u2019s here" : days == 1 ? "day to go" : days > 1 ? "days to go" : days == -1 ? "day ago" : "days ago";
        Fields["clock"] = days == 0 ? "" : left > TimeSpan.Zero && left.TotalDays < 2 ? $"{(int)left.TotalHours}h  {left.Minutes}m" : t.ToString("dddd");
        double all = (t - since).TotalSeconds;
        Value = left <= TimeSpan.Zero || all <= 0 ? 100 : Math.Clamp((now - since).TotalSeconds / all * 100, 0, 100);
    }
}

/// <summary>A small month to click a day in, in Perch's own style.</summary>
sealed class DayPicker : StackPanel
{
    DateTime month;
    public DateTime Selected { get; private set; }
    readonly TextBlock head = Ui.Text("", bold: true);
    readonly UniformGrid grid = new() { Columns = 7, Margin = new Thickness(0, 8, 0, 0) };

    public DayPicker(DateTime day)
    {
        Selected = day.Date;
        month = new DateTime(day.Year, day.Month, 1);
        var top = new DockPanel();
        foreach (var (g, name, step) in new[] { ("\uE76C", "Next month", 1), ("\uE76B", "Previous month", -1) })
        {
            var b = Ui.Button("", () => { month = month.AddMonths(step); Fill(); });
            b.Content = Ui.Glyph(g, 11, "Text");
            b.Margin = new Thickness(6, 0, 0, 0);
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            DockPanel.SetDock(b, Dock.Right);
            top.Children.Add(b);
        }
        top.Children.Add(head);
        Children.Add(top);
        Children.Add(grid);
        Fill();
    }

    void Fill()
    {
        head.Text = month.ToString("Y");
        grid.Children.Clear();
        int first = (int)CalendarMeasure.FirstDay;
        for (int i = 0; i < 7; i++)
        {
            var t = Ui.Text(CalendarMeasure.Letter((DayOfWeek)((first + i) % 7)), 12, dim: true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.Margin = new Thickness(0, 0, 0, 4);
            grid.Children.Add(t);
        }
        for (int i = 0; i < ((int)month.DayOfWeek - first + 7) % 7; i++) grid.Children.Add(new FrameworkElement());
        for (int d = 1; d <= DateTime.DaysInMonth(month.Year, month.Month); d++)
        {
            var day = month.AddDays(d - 1);
            var b = Ui.Button(d.ToString(), () => { Selected = day; Fill(); }, primary: day == Selected);
            b.Padding = new Thickness(0, 5, 0, 5);
            b.Margin = new Thickness(2);
            if (day != Selected) { b.Background = Brushes.Transparent; if (day != DateTime.Today) b.BorderBrush = Brushes.Transparent; }
            System.Windows.Automation.AutomationProperties.SetName(b, day.ToString("D"));
            grid.Children.Add(b);
        }
    }
}

/// <summary>A small window with one thing to fill in and Save / Cancel.</summary>
abstract class SmallDialog : Window
{
    protected readonly StackPanel Body = new() { Margin = new Thickness(20) };
    protected readonly TextBlock Status = Ui.Text("", 13, margin: new Thickness(0, 10, 0, 0));

    protected SmallDialog(string title, double width)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Ui.Style(this);
        Content = Body;
    }

    protected Button Finish(string save, string cancel, Action act)
    {
        var ok = Ui.Button(save, () =>
        {
            try { act(); }
            catch (Exception ex) { Log.Error(ex, Title); Status.Text = $"Couldn't save: {ex.Message}"; }
        }, primary: true);
        ok.IsDefault = true;
        ok.MinWidth = 80;
        var no = new Button { Content = cancel, IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        no.Click += (_, _) => Close();
        Body.Children.Add(Status);
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { ok, no } });
        return ok;
    }

    protected static TextBox Box(string name, string text = "")
    {
        var b = new TextBox { Text = text };
        System.Windows.Automation.AutomationProperties.SetName(b, name);
        return b;
    }
}

sealed class CountdownDialog : SmallDialog
{
    public CountdownDialog() : base("Countdown", 380)
    {
        var name = Box("What are you counting down to?", WidgetSettings.Get("Countdown", "event"));
        name.MaxLength = 60;
        var day = new DayPicker(DateTime.TryParse(WidgetSettings.Get("Countdown", "date"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.Today.AddDays(30)) { Margin = new Thickness(0, 16, 0, 0) };
        Body.Children.Add(Ui.Text("What are you counting down to?", bold: true, margin: new Thickness(0, 0, 0, 6)));
        Body.Children.Add(name);
        Body.Children.Add(day);
        Finish("Save", "Cancel", () =>
        {
            WidgetSettings.Set("Countdown", ("event", name.Text.Trim().Replace("$", "")), ("date", day.Selected.ToString("yyyy-MM-dd")), ("since", DateTime.Today.ToString("yyyy-MM-dd")));
            Close();
        });
        Loaded += (_, _) => name.Focus();
    }
}

/// <summary>Cities for the World Clock. The list is built in, so choosing one asks nothing of the internet.</summary>
sealed class WorldClockDialog : SmallDialog
{
    public static readonly (string City, string Zone)[] Cities = """
        Abu Dhabi=Asia/Dubai|Accra=Africa/Accra|Addis Ababa=Africa/Addis_Ababa|Adelaide=Australia/Adelaide|Amsterdam=Europe/Amsterdam|Anchorage=America/Anchorage|Athens=Europe/Athens|Atlanta=America/New_York|Auckland=Pacific/Auckland|Austin=America/Chicago
        Baghdad=Asia/Baghdad|Bangkok=Asia/Bangkok|Barcelona=Europe/Madrid|Beijing=Asia/Shanghai|Berlin=Europe/Berlin|Bogotá=America/Bogota|Boston=America/New_York|Brisbane=Australia/Brisbane|Brussels=Europe/Brussels|Bucharest=Europe/Bucharest|Budapest=Europe/Budapest|Buenos Aires=America/Argentina/Buenos_Aires
        Cairo=Africa/Cairo|Calgary=America/Edmonton|Cape Town=Africa/Johannesburg|Caracas=America/Caracas|Casablanca=Africa/Casablanca|Chicago=America/Chicago|Colombo=Asia/Colombo|Copenhagen=Europe/Copenhagen|Dallas=America/Chicago|Delhi=Asia/Kolkata|Denver=America/Denver|Detroit=America/Detroit|Dhaka=Asia/Dhaka|Doha=Asia/Qatar|Dubai=Asia/Dubai|Dublin=Europe/Dublin
        Frankfurt=Europe/Berlin|Geneva=Europe/Zurich|Halifax=America/Halifax|Hanoi=Asia/Ho_Chi_Minh|Havana=America/Havana|Helsinki=Europe/Helsinki|Ho Chi Minh City=Asia/Ho_Chi_Minh|Hong Kong=Asia/Hong_Kong|Honolulu=Pacific/Honolulu|Houston=America/Chicago|Istanbul=Europe/Istanbul|Jakarta=Asia/Jakarta|Jerusalem=Asia/Jerusalem|Johannesburg=Africa/Johannesburg
        Karachi=Asia/Karachi|Kathmandu=Asia/Kathmandu|Kyiv=Europe/Kyiv|Kuala Lumpur=Asia/Kuala_Lumpur|Lagos=Africa/Lagos|Las Vegas=America/Los_Angeles|Lima=America/Lima|Lisbon=Europe/Lisbon|London=Europe/London|Los Angeles=America/Los_Angeles|Madrid=Europe/Madrid|Manila=Asia/Manila|Melbourne=Australia/Melbourne|Mexico City=America/Mexico_City|Miami=America/New_York|Milan=Europe/Rome|Montreal=America/Toronto|Moscow=Europe/Moscow|Mumbai=Asia/Kolkata|Munich=Europe/Berlin
        Nairobi=Africa/Nairobi|New York=America/New_York|Oslo=Europe/Oslo|Paris=Europe/Paris|Perth=Australia/Perth|Philadelphia=America/New_York|Phoenix=America/Phoenix|Prague=Europe/Prague|Reykjavik=Atlantic/Reykjavik|Rio de Janeiro=America/Sao_Paulo|Riyadh=Asia/Riyadh|Rome=Europe/Rome
        San Francisco=America/Los_Angeles|Santiago=America/Santiago|São Paulo=America/Sao_Paulo|Seattle=America/Los_Angeles|Seoul=Asia/Seoul|Shanghai=Asia/Shanghai|Singapore=Asia/Singapore|St. John's=America/St_Johns|Stockholm=Europe/Stockholm|Sydney=Australia/Sydney|Taipei=Asia/Taipei|Tehran=Asia/Tehran|Tokyo=Asia/Tokyo|Toronto=America/Toronto|Vancouver=America/Vancouver|Vienna=Europe/Vienna|Warsaw=Europe/Warsaw|Washington=America/New_York|Zurich=Europe/Zurich
        """.Split(['|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('=')).Select(s => (s[0], s[1])).ToArray();

    readonly List<(string City, string Zone)> chosen = new();
    readonly WrapPanel chips = new() { Margin = new Thickness(0, 0, 0, 4) };
    readonly TextBox query = Box("Search for a city");
    readonly ListBox list = new() { Height = 190, Margin = new Thickness(0, 8, 0, 0) };

    public WorldClockDialog() : base("World clock", 420)
    {
        for (int i = 1; i <= 4; i++)
            if (WidgetSettings.Get("WorldClock", $"city{i}") is { Length: > 0 } c && WidgetSettings.Get("WorldClock", $"zone{i}") is { Length: > 0 } z) chosen.Add((c, z));
        Body.Children.Add(Ui.Text("Your cities, up to four", bold: true, margin: new Thickness(0, 0, 0, 8)));
        Body.Children.Add(chips);
        Body.Children.Add(Ui.Text("Add a city", bold: true, margin: new Thickness(0, 8, 0, 6)));
        Body.Children.Add(query);
        Body.Children.Add(list);
        query.TextChanged += (_, _) => Search();
        query.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && query.Text.Trim().Length > 0 && list.Items.Count > 0) { Add((string)list.Items[0]); e.Handled = true; } };
        list.PreviewMouseLeftButtonUp += (_, _) => { if (list.SelectedItem is string s) Add(s); };
        list.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && list.SelectedItem is string s) { Add(s); e.Handled = true; } };
        Finish("Save", "Cancel", () =>
        {
            WidgetSettings.Set("WorldClock", Enumerable.Range(0, 4).SelectMany(i => new[] { ($"city{i + 1}", i < chosen.Count ? chosen[i].City : ""), ($"zone{i + 1}", i < chosen.Count ? chosen[i].Zone : "") }).ToArray());
            Close();
        });
        ShowChosen(); Search();
        Loaded += (_, _) => query.Focus();
        void Search() => list.ItemsSource = Cities.Where(c => c.City.Contains(query.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).Select(c => c.City).ToList();
    }

    void Add(string city)
    {
        if (chosen.Any(c => c.City == city)) Status.Text = $"{city} is already there.";
        else if (chosen.Count == 4) Status.Text = "Four is the most. Take one off first.";
        else { chosen.Add(Cities.First(c => c.City == city)); Status.Text = ""; query.Text = ""; }
        ShowChosen();
    }

    void ShowChosen()
    {
        chips.Children.Clear();
        foreach (var c in chosen)
        {
            var b = Ui.Button("", () => { chosen.Remove(c); Status.Text = ""; ShowChosen(); });
            b.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { Ui.Text(c.City), new Border { Width = 8 }, Ui.Glyph("\uE711", 10, "Dim") } };
            b.Margin = new Thickness(0, 0, 8, 8);
            b.ToolTip = "Take off " + c.City;
            System.Windows.Automation.AutomationProperties.SetName(b, "Take off " + c.City);
            chips.Children.Add(b);
        }
        if (chosen.Count == 0) chips.Children.Add(Ui.Text("None yet", 13, dim: true));
    }
}
