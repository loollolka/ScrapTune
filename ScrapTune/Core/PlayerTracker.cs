using System.Text.Json;

namespace ScrapTune.Core;

public sealed class TrackedPlayer
{
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Group { get; set; } = "";
    public string? Avatar { get; set; }
    public bool Notify { get; set; } = true;

    [System.Text.Json.Serialization.JsonIgnore]
    public string GroupTitle => Group.Length > 0 ? Group : Loc.T("Без группы", "No group");

    // Last observed state; null until the first successful check.
    public int? PersonaState { get; set; }
    public bool? InRust { get; set; }
    public string? Server { get; set; }
    public string? ServerName { get; set; }
    public bool IsPrivate { get; set; }
    public DateTime? LastChange { get; set; }
    public DateTime? LastLogoff { get; set; }
    /// <summary>Nicknames seen by ScrapTune, oldest first.</summary>
    public List<NameChange> Names { get; set; } = new();

    public string Status
    {
        get
        {
            if (PersonaState == null) return Loc.T("Проверяем…", "Checking…");
            var since = LastChange is { } t ? $" · {RustServer.Ago(DateTime.Now - t)}" : "";
            if (InRust == true && !string.IsNullOrEmpty(ServerName)) return Loc.T($"В Rust: {ServerName}{since}", $"In Rust: {ServerName}{since}");
            if (InRust == true) return Loc.T($"В Rust (в меню или сервер скрыт){since}", $"In Rust (in the menu or server hidden){since}");
            if (PersonaState > 0) return IsPrivate ? Loc.T("В сети Steam · профиль закрыт, игра не видна", "Online in Steam · private profile, game not visible") : Loc.T($"В сети Steam, не в Rust{since}", $"Online in Steam, not in Rust{since}");
            var seen = LastLogoff is { } l ? Loc.T($" · был {RustServer.Ago(DateTime.Now - l)} назад", $" · seen {RustServer.Ago(DateTime.Now - l)} ago") : "";
            return Loc.T("Не в сети", "Offline") + seen;
        }
    }
}

public sealed class NameChange
{
    public string Name { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
}

public sealed class TrackEvent
{
    public DateTime Time { get; set; } = DateTime.Now;
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public string Line => $"{Time:g}  {Text}";
}

public sealed class TrackingData
{
    public List<TrackedPlayer> Players { get; set; } = new();
    public List<TrackEvent> Events { get; set; } = new();
    public bool OnRust { get; set; } = true;
    public bool OnServer { get; set; } = true;
    public bool OnName { get; set; } = true;
    public bool OnSteam { get; set; }
}

/// <summary>
/// Follows players through the Steam Web API: nickname, Steam online status, whether they are in Rust and on which server
/// (the server is visible only when the player's profile and game details are public).
/// </summary>
public static class PlayerTracker
{
    static readonly object Gate = new();
    static readonly Dictionary<string, string> ServerNames = new();
    static string FilePath => Path.Combine(AppPaths.Roaming, "tracking.json");
    static TrackingData? _data;

    public static TrackingData Data
    {
        get { lock (Gate) return _data ??= JsonStore.Load<TrackingData>(FilePath); }
    }

    public static DateTime? LastPoll { get; private set; }
    public static string? LastError { get; private set; }
    public static event Action? Changed;

    public static void Save()
    {
        lock (Gate) JsonStore.Save(FilePath, Data);
        Changed?.Invoke();
    }

    public static void Add(IEnumerable<(string SteamId, string Name)> players, string group)
    {
        lock (Gate)
        {
            foreach (var (id, name) in players)
            {
                var existing = Data.Players.FirstOrDefault(p => p.SteamId == id);
                if (existing != null)
                {
                    if (group.Length > 0) existing.Group = group;
                    continue;
                }
                Data.Players.Add(new TrackedPlayer { SteamId = id, Name = name, Group = group });
            }
        }
        Save();
    }

    public static void Remove(string steamId)
    {
        lock (Gate) Data.Players.RemoveAll(p => p.SteamId == steamId);
        Save();
    }

    public static async Task PollAsync(CancellationToken ct)
    {
        List<TrackedPlayer> players;
        lock (Gate) players = Data.Players.ToList();
        if (players.Count == 0 || SteamWeb.Key == null) return;

        try
        {
            foreach (var chunk in players.Chunk(100))
            {
                var response = await SteamWeb.GetAsync("ISteamUser/GetPlayerSummaries/v2", "steamids=" + string.Join(',', chunk.Select(p => p.SteamId)), ct);
                foreach (var s in response.GetProperty("response").GetProperty("players").EnumerateArray())
                {
                    var id = s.GetProperty("steamid").GetString();
                    var player = chunk.FirstOrDefault(p => p.SteamId == id);
                    if (player != null) await UpdateAsync(player, s, ct);
                }
            }
            LastError = null;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Log.Error("tracking poll", e);
        }
        LastPoll = DateTime.Now;
        Save();
    }

    static async Task UpdateAsync(TrackedPlayer p, JsonElement s, CancellationToken ct)
    {
        string Str(string n) => s.TryGetProperty(n, out var v) ? v.ToString() : "";
        int Int(string n) => s.TryGetProperty(n, out var v) && v.TryGetInt32(out var i) ? i : 0;

        bool first = p.PersonaState == null;
        var name = Str("personaname");
        var state = Int("personastate");
        bool inRust = Str("gameid") == SteamLocator.RustAppId;
        var server = Str("gameserverip");
        if (server is "0.0.0.0:0" || !inRust) server = "";
        p.IsPrivate = Int("communityvisibilitystate") != 3;
        p.Avatar = Str("avatarmedium") is { Length: > 0 } avatar ? avatar : null;
        if (s.TryGetProperty("lastlogoff", out var lo)) p.LastLogoff = DateTimeOffset.FromUnixTimeSeconds(lo.GetInt64()).LocalDateTime;

        var serverName = server.Length == 0 ? "" : await ServerNameAsync(server, ct);
        var events = new List<(string Text, bool Enabled)>();
        var d = Data;
        var label = p.Name.Length > 0 ? p.Name : name;

        if (!first)
        {
            if (name.Length > 0 && name != p.Name) events.Add((Loc.T($"{label} сменил ник на «{name}»", $"{label} changed name to “{name}”"), d.OnName));
            if (p.PersonaState == 0 && state > 0) events.Add((Loc.T($"{name} зашёл в Steam", $"{name} came online in Steam"), d.OnSteam));
            if (p.PersonaState > 0 && state == 0) events.Add((Loc.T($"{name} вышел из Steam", $"{name} went offline in Steam"), d.OnSteam));
            if (p.InRust != true && inRust && server.Length == 0) events.Add((Loc.T($"{name} запустил Rust", $"{name} started Rust"), d.OnRust));
            if (p.InRust == true && !inRust) events.Add((Loc.T($"{name} вышел из Rust", $"{name} left Rust"), d.OnRust));
            var before = p.Server ?? "";
            if (before.Length == 0 && server.Length > 0) events.Add((Loc.T($"{name} зашёл на сервер «{serverName}»", $"{name} joined the server “{serverName}”"), d.OnServer));
            else if (before.Length > 0 && server.Length > 0 && before != server) events.Add((Loc.T($"{name} перешёл на сервер «{serverName}»", $"{name} moved to the server “{serverName}”"), d.OnServer));
            else if (before.Length > 0 && server.Length == 0 && inRust) events.Add((Loc.T($"{name} вышел с сервера «{p.ServerName}»", $"{name} left the server “{p.ServerName}”"), d.OnServer));
        }

        if (first || p.PersonaState != state || p.InRust != inRust || (p.Server ?? "") != server) p.LastChange = DateTime.Now;
        if (name.Length > 0 && (p.Names.Count == 0 || p.Names[^1].Name != name)) p.Names.Add(new NameChange { Name = name });
        if (name.Length > 0) p.Name = name;
        PlayerSessions.Observe(p.SteamId, inRust, server, serverName);
        p.PersonaState = state;
        p.InRust = inRust;
        p.Server = server;
        p.ServerName = serverName;

        foreach (var (text, enabled) in events)
        {
            lock (Gate)
            {
                d.Events.Insert(0, new TrackEvent { SteamId = p.SteamId, Name = p.Name, Text = text });
                if (d.Events.Count > 500) d.Events.RemoveRange(500, d.Events.Count - 500);
            }
            if (enabled && p.Notify) Tray.Notify(p.Group.Length > 0 ? Loc.T($"Слежка · {p.Group}", $"Tracking · {p.Group}") : Loc.T("Слежка", "Tracking"), text);
        }
    }

    static async Task<string> ServerNameAsync(string address, CancellationToken ct)
    {
        lock (Gate) if (ServerNames.TryGetValue(address, out var cached)) return cached;
        string name = address;
        try
        {
            // gameserverip is the game port; Steam's list is keyed by the game address too.
            if ((await SteamServers.FindAsync(address, ct))?.Name is { Length: > 0 } found) name = found;
        }
        catch (Exception e)
        {
            Log.Error("server name", e);
        }
        lock (Gate) ServerNames[address] = name;
        return name;
    }
}
