using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.RegularExpressions;
using System.Windows;

namespace Perch;

// ---------------------------------------------------------------- focus timer

/// <summary>Where the focus timer is. Saved, so it carries on after a restart.</summary>
public sealed class FocusState
{
    public int Minutes { get; set; } = 25;
    public int Break { get; set; } = 5;
    public bool OnBreak { get; set; }
    /// <summary>When the running part ends; null while it is paused or hasn't started.</summary>
    public DateTime? Ends { get; set; }
    /// <summary>Seconds left while paused; null for a fresh start.</summary>
    public double? Left { get; set; }
    public int Done { get; set; }
    public string DoneOn { get; set; } = "";
}

/// <summary>One timer, shared by every look that shows it.</summary>
static class FocusTimer
{
    public static FocusState State { get; private set; } = new();
    static Action save = () => { };
    internal static Action Chime = SystemSounds.Asterisk.Play;
    static Action<string, string> tell = (_, _) => { };

    public static void Attach(FocusState s, Action save, Action<string, string> tell) => (State, FocusTimer.save, FocusTimer.tell) = (s, save, tell);

    public static double Length => (State.OnBreak ? State.Break : State.Minutes) * 60;
    public static double Left => State.Ends is DateTime e ? Math.Max(0, (e - DateTime.UtcNow).TotalSeconds) : Math.Min(State.Left ?? Length, Length);
    public static bool Running => State.Ends != null;
    public static int DoneToday => State.DoneOn == DateTime.Today.ToString("yyyy-MM-dd") ? State.Done : 0;

    public static void Command(string cmd)
    {
        if (cmd == "reset") { State.Ends = null; State.Left = null; }
        else if (cmd == "skip") Next(finished: false);
        else if (Running) { State.Left = Left; State.Ends = null; }
        else { State.Ends = DateTime.UtcNow.AddSeconds(Left); State.Left = null; }
        save();
    }

    public static void SetLengths(int minutes, int pause)
    {
        (State.Minutes, State.Break) = (minutes, pause);
        if (!Running) State.Left = null;
        save();
    }

    static void Next(bool finished)
    {
        if (!State.OnBreak && finished) { State.Done = DoneToday + 1; State.DoneOn = DateTime.Today.ToString("yyyy-MM-dd"); }
        State.OnBreak = !State.OnBreak;
        State.Ends = null; // the next part waits for you to start it
        State.Left = null;
    }

    /// <summary>Has the time run out?</summary>
    public static void Check()
    {
        if (State.Ends is not DateTime e || e > DateTime.UtcNow) return;
        bool late = DateTime.UtcNow - e > TimeSpan.FromMinutes(2); // it ended while the PC was off
        bool rest = State.OnBreak;
        Next(finished: true);
        save();
        if (late) return;
        Chime();
        if (rest) tell("Break\u2019s over", $"Press play for another {State.Minutes} minutes.");
        else tell("Time for a break", $"You focused for {State.Minutes} minutes. Press play to start a {State.Break} minute break.");
    }
}

/// <summary>Actions: focus:toggle, focus:reset, focus:skip.</summary>
sealed class FocusMeasure : Measure
{
    protected override void Init() => Update();

    protected override void Update()
    {
        FocusTimer.Check();
        double left = Math.Ceiling(FocusTimer.Left), all = FocusTimer.Length;
        Value = all <= 0 ? 0 : (all - left) / all * 100;
        Fields["left"] = $"{(int)left / 60}:{(int)left % 60:00}";
        Fields["minutes"] = $"{(int)left / 60:00}";
        Fields["seconds"] = $"{(int)left % 60:00}";
        Fields["running"] = FocusTimer.Running;
        Fields["started"] = FocusTimer.Running || FocusTimer.State.Left != null;
        Fields["phase"] = FocusTimer.State.OnBreak ? "Break" : "Focus";
        Fields["icon"] = FocusTimer.Running ? "\uE769" : "\uE768";
        Fields["next"] = FocusTimer.State.OnBreak ? $"then {FocusTimer.State.Minutes} min focus" : $"then {FocusTimer.State.Break} min break";
        int n = FocusTimer.DoneToday;
        Fields["done"] = n == 0 ? "None done today" : $"{n} done today";
        for (int i = 1; i <= 8; i++) Fields["dot" + i] = n >= i;
    }
}

// ---------------------------------------------------------------- to-do list

/// <summary>A plain text list: "[ ] something to do" or "[x] done". Actions: todo:toggle:1, todo:add, todo:clear.</summary>
sealed class TodoMeasure : Measure
{
    static readonly Regex Line = new(@"^\s*(?:[-*]\s*)?\[(?<x>[ xX]?)\]\s*(?<t>.*)$", RegexOptions.Compiled);
    string path = "";
    int rows;
    DateTime seen = DateTime.MinValue;
    List<(string text, bool done)> all = new();
    List<int> shown = new();

    protected override void Init()
    {
        var p = Environment.ExpandEnvironmentVariables(P.Str("path") ?? "todo.txt");
        path = Path.IsPathRooted(p) ? p : Path.Combine(P.Folder, p);
        rows = (int)Math.Clamp(P.Num("rows", 5), 1, 40);
        Fill();
    }

    public static List<(string text, bool done)> Read(string path)
    {
        if (!File.Exists(path)) return new();
        return Json.ReadShared(path).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0)
            .Select(l => Line.Match(l) is { Success: true } m ? (m.Groups["t"].Value, m.Groups["x"].Value.Trim().Length > 0) : (l, false))
            .Where(l => l.Item1.Length > 0).ToList();
    }

    public static void Write(string path, IEnumerable<(string text, bool done)> items) =>
        File.WriteAllLines(path, items.Select(i => $"[{(i.done ? 'x' : ' ')}] {i.text}"));

    protected override void Update()
    {
        var at = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue.AddTicks(1);
        if (at == seen) return;
        seen = at;
        all = Read(path);
        Fill();
    }

    void Fill()
    {
        int open = all.Count(i => !i.done), n = all.Count;
        // The order of the file, unless it doesn't fit: then what is still to do goes first.
        var order = Enumerable.Range(0, n);
        shown = (n > rows ? order.OrderBy(i => all[i].done) : order).Take(rows).ToList();
        Value = n == 0 ? 0 : (n - open) * 100.0 / n;
        Fields["open"] = open.ToString();
        Fields["count"] = n == 0 ? "" : open == 0 ? "all done" : $"{open} left";
        Fields["empty"] = n == 0;
        Fields["anyDone"] = open < n;
        Fields["next"] = n == 0 ? "Nothing to do" : open == 0 ? "All done" : all.First(i => !i.done).text;
        Fields["more"] = n > rows ? $"and {n - rows} more" : "";
        for (int i = 1; i <= rows; i++)
        {
            bool has = i <= shown.Count, done = has && all[shown[i - 1]].done;
            Fields[$"row{i}"] = has && !done ? all[shown[i - 1]].text : "";
            Fields[$"done{i}"] = done ? all[shown[i - 1]].text : "";
            Fields[$"has{i}"] = has;
        }
    }

    public void Command(string cmd)
    {
        try
        {
            all = Read(path); // it may have been edited a moment ago
            if (cmd == "clear") all.RemoveAll(i => i.done);
            else if (cmd.StartsWith("toggle:") && int.TryParse(cmd[7..], out int row) && row >= 1 && row <= shown.Count && shown[row - 1] < all.Count)
                all[shown[row - 1]] = (all[shown[row - 1]].text, !all[shown[row - 1]].done);
            else return;
            Write(path, all);
            seen = File.GetLastWriteTimeUtc(path);
            Fill();
        }
        catch (Exception ex) { Log.Error($"to-do list: {ex.Message}"); }
    }
}

sealed class TodoDialog : SmallDialog
{
    public TodoDialog(string path) : base("Add to your to-do list", 400)
    {
        var text = Box("Something to do");
        text.MaxLength = 200;
        Body.Children.Add(Ui.Text("Something to do", bold: true, margin: new Thickness(0, 0, 0, 6)));
        Body.Children.Add(text);
        Finish("Add", "Close", () =>
        {
            var t = text.Text.Trim();
            if (t.Length == 0) return;
            var all = TodoMeasure.Read(path);
            all.Add((t, false));
            TodoMeasure.Write(path, all);
            Status.Text = $"Added \u201C{t}\u201D. Type another, or close.";
            text.Text = "";
            text.Focus();
        });
        Loaded += (_, _) => text.Focus();
    }
}
