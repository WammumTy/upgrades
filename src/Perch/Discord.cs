using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Perch;

/// <summary>
/// What a Discord server shows publicly once its "Server Widget" setting is on: who is online and who is in voice.
/// No sign-in and no developer app. Discord itself only refreshes this every five minutes.
/// </summary>
static class DiscordServers
{
    // Replaced by tests with a stand-in on this PC.
    static string api = "https://discord.com/api";

    static readonly HttpClient Http = CreateClient();
    static readonly Dictionary<string, (Task<JsonObject> reply, long at)> Replies = new();
    static long blockedUntil;

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Perch-Widgets/1.0");
        return c;
    }

    /// <summary>Discord's answer was no. <see cref="Final"/> means the server's settings have to change first.</summary>
    public sealed class DiscordException(string message, bool final) : Exception(message) { public bool Final => final; }

    public static bool IsId(string s) => Regex.IsMatch(s, @"^\d{17,20}$");

    /// <summary>One request per server, shared by every look and preview.</summary>
    public static Task<JsonObject> Info(string id, bool fresh = false)
    {
        if (!fresh && Replies.TryGetValue(id, out var r) && !r.reply.IsFaulted && !r.reply.IsCanceled && Environment.TickCount64 - r.at < 110_000) return r.reply;
        var t = Get($"/guilds/{id}/widget.json");
        Replies[id] = (t, Environment.TickCount64);
        return t;
    }

    /// <summary>The server a pasted invite link, channel link or server ID belongs to, or null if it is none of these.</summary>
    public static async Task<string?> Find(string pasted)
    {
        var s = pasted.Trim();
        if (IsId(s)) return s;
        if (Regex.Match(s, @"discord(?:app)?\.com/channels/(\d{17,20})(?!\d)", RegexOptions.IgnoreCase) is { Success: true } c) return c.Groups[1].Value;
        if (Regex.Match(s, @"(?:discord\.gg|discord(?:app)?\.com/invite)/([A-Za-z0-9-]{2,64})", RegexOptions.IgnoreCase) is not { Success: true } i) return null;
        var id = Json.AsString((await Get("/v10/invites/" + i.Groups[1].Value))["guild"]?["id"]);
        return IsId(id) ? id : throw new DiscordException("That invite is for a group chat, not a server.", true);
    }

    static async Task<JsonObject> Get(string path)
    {
        if (Environment.TickCount64 < blockedUntil) throw new DiscordException("Discord is busy, trying again soon", false);
        using var r = await Http.GetAsync(api + path);
        var text = await r.Content.ReadAsStringAsync();
        JsonObject? o = null;
        try { o = JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
        if (r.IsSuccessStatusCode && o != null) return o;
        bool invite = path.Contains("/invites/");
        switch (r.StatusCode)
        {
            case HttpStatusCode.Forbidden when !invite: throw new DiscordException("Server Widget is off", true);
            case HttpStatusCode.NotFound: throw new DiscordException(invite ? "That invite doesn't work. It may have expired." : "Server not found", true);
            case HttpStatusCode.TooManyRequests:
                var wait = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
                blockedUntil = Environment.TickCount64 + (long)Math.Clamp(wait.TotalMilliseconds, 1000, 3600_000);
                throw new DiscordException("Discord is busy, trying again soon", false);
            default: throw new DiscordException($"Discord isn't answering ({(int)r.StatusCode})", false);
        }
    }

    /// <summary>Opens the server in the Discord app, or in the browser without it.</summary>
    public static void Open(PerchHost host, string id)
    {
        if (!IsId(id)) return;
        using var app = Microsoft.Win32.Registry.ClassesRoot.OpenSubKey(@"discord\shell\open\command");
        host.Shell((app != null ? "discord://-/channels/" : "https://discord.com/channels/") + id);
    }
}

sealed class DiscordMeasure : Measure
{
    /// <summary>Lines a look can list, headings included.</summary>
    const int Rows = 9;

    string server = "";
    bool busy, loaded;

    /// <summary>No server yet, or one that doesn't share anything: clicking the widget opens the server picker.</summary>
    public bool NeedsServer { get; private set; }
    public string Server => server;

    protected override int DefaultInterval => 2 * 60 * 1000;
    public override object? Display => loaded ? Value : "--";

    protected override void Init()
    {
        server = (P.Str("server") ?? "").Trim();
        Clear("Loading\u2026");
        if (!DiscordServers.IsId(server)) { NeedsServer = true; Fields["desc"] = "No server yet"; }
        Fields["setup"] = NeedsServer;
    }

    protected override void Update()
    {
        if (DiscordServers.IsId(server) && !busy) _ = FetchAsync();
    }

    void Clear(string why)
    {
        loaded = false;
        Value = 0;
        Fields["loaded"] = false;
        Fields["name"] = "Discord";
        Fields["count"] = "--";
        Fields["desc"] = why;
        Fields["voice"] = 0.0;
        Fields["quiet"] = true;
        Fields["voiceText"] = Fields["voiceWho"] = "";
        for (int i = 1; i <= Rows; i++) Row(i);
    }

    void Row(int i, string head = "", string voice = "", string text = "", string sub = "", string status = "")
    {
        Fields[$"row{i}head"] = head;
        Fields[$"row{i}voice"] = voice;
        Fields[$"row{i}text"] = text;
        Fields[$"row{i}sub"] = sub;
        Fields[$"row{i}on"] = status == "online";
        Fields[$"row{i}away"] = status is not ("" or "online");
    }

    async Task FetchAsync()
    {
        busy = true;
        try
        {
            Show(await DiscordServers.Info(server));
            loaded = true;
            NeedsServer = false;
            Error = null;
        }
        catch (Exception ex)
        {
            var d = ex as DiscordServers.DiscordException;
            if (Error != ex.Message) Log.Error($"{Skin.Name}/{Name}: {ex.Message}");
            Error = ex.Message;
            // A hiccup keeps the last known list; a server that stopped sharing doesn't.
            if (d is { Final: true }) { NeedsServer = true; Clear(d.Message); }
            else if (!loaded) Clear(d?.Message ?? "Can't reach Discord");
        }
        finally { busy = false; Fields["setup"] = NeedsServer; }
    }

    static string Count(double n) => n < 10_000 ? n.ToString("N0") : n < 1_000_000 ? Math.Floor(n / 1000).ToString("0") + "K" : (Math.Floor(n / 100_000) / 10).ToString("0.#") + "M";

    void Show(JsonObject o)
    {
        // Discord names at most 100 people, so only the total is right for a big server.
        var people = (o["members"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(m => (name: Json.AsString(m["username"]), status: Json.AsString(m["status"]), game: Json.AsString(m["game"]?["name"]), channel: Json.AsString(m["channel_id"])))
            .Where(m => m.name.Length > 0).ToList();
        var channels = (o["channels"] as JsonArray ?? []).OfType<JsonObject>()
            .OrderBy(c => double.TryParse(Json.AsString(c["position"]), out var p) ? p : 0)
            .Select(c => (name: Json.AsString(c["name"]), who: people.Where(p => p.channel.Length > 0 && p.channel == Json.AsString(c["id"])).Select(p => p.name).ToList()))
            .Where(c => c.who.Count > 0).ToList();
        int talking = channels.Sum(c => c.who.Count);
        Value = double.TryParse(Json.AsString(o["presence_count"]), out var n) ? n : people.Count;

        Fields["loaded"] = true;
        Fields["name"] = Json.AsString(o["name"]) is { Length: > 0 } s ? s : "Discord";
        Fields["count"] = Count(Value);
        Fields["desc"] = "";
        Fields["voice"] = (double)talking;
        Fields["quiet"] = talking == 0;
        Fields["voiceText"] = talking == 0 ? "Nobody in voice" : $"{talking} in voice";
        Fields["voiceWho"] = string.Join(", ", channels.SelectMany(c => c.who));

        int i = 1;
        if (channels.Count > 0)
        {
            Row(i++, head: "In voice", sub: talking.ToString());
            foreach (var c in channels.Take(4)) Row(i++, voice: c.name, sub: string.Join(", ", c.who));
        }
        Row(i++, head: "Online", sub: Count(Value));
        foreach (var p in people.Where(p => p.channel.Length == 0).OrderBy(p => p.status == "online" ? 0 : 1).ThenBy(p => p.game.Length > 0 ? 0 : 1).Take(Rows + 1 - i).ToList())
            Row(i++, text: p.name, sub: p.game.Length > 0 ? p.game : p.status switch { "idle" => "Away", "dnd" => "Do not disturb", _ => "" }, status: p.status);
        while (i <= Rows) Row(i++);
    }
}

/// <summary>Picks the server the Discord widget shows, from an invite link, a channel link or a server ID.</summary>
sealed class DiscordDialog : Window
{
    readonly string file;
    readonly TextBox link = new();
    readonly Button save = new() { Content = "Save", IsEnabled = false, IsDefault = true, MinWidth = 80, Style = (Style)Ui.Res["Primary"] };
    readonly TextBlock status = Ui.Text("", 13, margin: new Thickness(0, 12, 0, 0));
    bool busy;

    public DiscordDialog(string file)
    {
        this.file = file;
        Title = "Discord server";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Ui.Style(this);
        System.Windows.Automation.AutomationProperties.SetName(link, "Invite link or server ID");

        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 80, Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => Close();
        save.Click += async (_, _) => await SaveAsync();
        link.TextChanged += (_, _) => { save.IsEnabled = !busy && link.Text.Trim().Length > 0; status.Text = ""; };
        Loaded += (_, _) => link.Focus();

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Children =
            {
                Ui.Text("Invite link, channel link or server ID", bold: true, margin: new Thickness(0, 0, 0, 6)),
                link,
                status,
                Ui.Text("The server has to share this first", bold: true, margin: new Thickness(0, 16, 0, 2)),
                Ui.Text("In Discord, someone who can manage the server opens Server Settings \u2192 Engagement and turns on Server Widget. Anyone who has the server's ID can then see who is online, so ask first if it isn't your server.", 13, dim: true),
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0), Children = { save, cancel } },
            },
        };
    }

    async Task SaveAsync()
    {
        if (busy) return;
        busy = true;
        save.IsEnabled = link.IsEnabled = false;
        status.Text = "Looking for the server\u2026";
        string problem = "";
        try
        {
            var id = await DiscordServers.Find(link.Text);
            if (id == null) problem = "Paste an invite like discord.gg/abc123, a link to one of the server's channels, or its ID.";
            else
            {
                var info = await DiscordServers.Info(id, fresh: true);
                var o = File.Exists(file) && Json.ParseFile(file) is JsonObject old ? old : new JsonObject(); // keep anything the user added
                o["serverName"] = Json.AsString(info["name"]);
                o["server"] = id;
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, o.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                Close();
                return;
            }
        }
        catch (DiscordServers.DiscordException ex)
        {
            problem = ex.Message == "Server Widget is off" ? "Found it, but its Server Widget is off. Turn it on as described below, then choose Save again." : ex.Message.TrimEnd('.') + ".";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { problem = "Can't reach Discord. Check your internet connection and try again."; }
        catch (Exception ex) { Log.Error(ex, "saving the Discord server"); problem = $"Couldn't save: {ex.Message}"; }
        busy = false;
        link.IsEnabled = save.IsEnabled = true;
        status.Text = problem;
        link.Focus();
    }
}
