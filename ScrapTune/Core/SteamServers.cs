using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScrapTune.Core;

/// <summary>Shared access to the Steam Web API with the user's own key.</summary>
public static class SteamWeb
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    public static string? Key => Settings.Current.SteamApiKey;

    public static async Task<JsonElement> GetAsync(string path, string query, CancellationToken ct = default)
    {
        var key = Key ?? throw new InvalidOperationException(Loc.T("Нужен ключ Steam API — сохраните его в разделе «Статистика».", "A Steam API key is needed. Save it in the “Statistics” section."));
        var json = await Http.GetStringAsync($"https://api.steampowered.com/{path}/?key={Uri.EscapeDataString(key)}&format=json&{query}", ct);
        return JsonDocument.Parse(json).RootElement.Clone();
    }
}

public sealed class RustServer
{
    public string Name { get; init; } = "";
    public string Ip { get; init; } = "";
    public int GamePort { get; init; }
    public int Players { get; init; }
    public int MaxPlayers { get; init; }
    public int Queue { get; init; }
    public string Map { get; init; } = "";
    public DateTime? Wiped { get; init; }
    public string Schedule { get; init; } = "";
    public string Region { get; init; } = "";
    public bool Modded { get; init; }
    public string Group { get; init; } = "";

    public string Address => $"{Ip}:{GamePort}";
    public string PlayersText => Queue > 0 ? $"{Players}/{MaxPlayers} (+{Queue})" : $"{Players}/{MaxPlayers}";
    public string WipeText => Wiped is { } w ? Ago(DateTime.Now - w) + Loc.T(" назад", " ago") : "—";
    // Many modded servers don't tag themselves, so only a positive "modded" is shown.
    public string Kind => Modded ? Loc.T("модовый", "modded") : "";

    public string Details => string.Join(" · ", new[] { Region, Schedule, Kind, Group, Map }.Where(s => !string.IsNullOrWhiteSpace(s)));

    public static string Ago(TimeSpan t) =>
        t.TotalMinutes < 60 ? Loc.T($"{Math.Max(1, (int)t.TotalMinutes)} мин", $"{Math.Max(1, (int)t.TotalMinutes)} min")
        : t.TotalHours < 48 ? Loc.T($"{(int)t.TotalHours} ч", $"{(int)t.TotalHours} h")
        : Loc.T($"{(int)t.TotalDays} д", $"{(int)t.TotalDays} d");
}

/// <summary>Rust servers from Steam's master server list. Rust puts players, queue and wipe time into the server tags.</summary>
public static class SteamServers
{
    static readonly Regex GroupRegex = new(@"\b(solo|duo|trio|quad|squad|max\s*\d+|\d+\s*x\s*\d+\s*group|no\s*limit|nolimit)\b", RegexOptions.IgnoreCase);
    static readonly HashSet<string> Regions = new(StringComparer.OrdinalIgnoreCase) { "eu", "na", "sa", "as", "af", "oc", "au", "ru", "us" };

    public static async Task<List<RustServer>> ListAsync(string? nameFilter, int limit, CancellationToken ct = default)
    {
        var filter = @"\appid\252490\dedicated\1\empty\1";
        if (!string.IsNullOrWhiteSpace(nameFilter)) filter += $@"\name_match\*{nameFilter.Trim().Replace("\\", "")}*";
        return await QueryAsync(filter, limit, ct);
    }

    public static async Task<RustServer?> FindAsync(string address, CancellationToken ct = default) =>
        (await QueryAsync($@"\appid\252490\gameaddr\{address}", 5, ct)).FirstOrDefault();

    static async Task<List<RustServer>> QueryAsync(string filter, int limit, CancellationToken ct)
    {
        var root = await SteamWeb.GetAsync("IGameServersService/GetServerList/v1", $"limit={limit}&filter={Uri.EscapeDataString(filter)}", ct);
        var list = new List<RustServer>();
        if (!root.GetProperty("response").TryGetProperty("servers", out var servers)) return list;
        foreach (var s in servers.EnumerateArray()) list.Add(Parse(s));
        return list.OrderByDescending(s => s.Players).ToList();
    }

    static RustServer Parse(JsonElement s)
    {
        string Str(string n) => s.TryGetProperty(n, out var v) ? v.ToString() : "";
        int Int(string n) => s.TryGetProperty(n, out var v) && v.TryGetInt32(out var i) ? i : 0;

        var tags = Str("gametype").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        int TagNum(string prefix) => tags.Where(t => t.StartsWith(prefix) && t.Length > prefix.Length && t[prefix.Length..].All(char.IsDigit))
            .Select(t => int.Parse(t[prefix.Length..])).FirstOrDefault();

        DateTime? wiped = null;
        var born = tags.FirstOrDefault(t => t.StartsWith("born") && t[4..].All(char.IsDigit) && t.Length > 4);
        if (born != null && long.TryParse(born[4..], out var unix) && unix > 1_000_000_000)
            wiped = DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime;

        var name = Str("name");
        var ip = Str("addr").Split(':')[0];
        var players = TagNum("cp") is > 0 and var cp ? cp : Int("players");
        var max = TagNum("mp") is > 0 and var mp ? mp : Int("max_players");

        return new RustServer
        {
            Name = name,
            Ip = ip,
            GamePort = Int("gameport"),
            Players = players,
            MaxPlayers = max,
            Queue = TagNum("qp"),
            Map = Str("map"),
            Wiped = wiped,
            Schedule = tags.FirstOrDefault(t => t is "monthly" or "biweekly" or "weekly") switch
            {
                "monthly" => Loc.T("вайп раз в месяц", "monthly wipe"),
                "biweekly" => Loc.T("вайп раз в 2 недели", "wipe every 2 weeks"),
                "weekly" => Loc.T("вайп каждую неделю", "weekly wipe"),
                _ => "",
            },
            Region = tags.FirstOrDefault(Regions.Contains)?.ToUpperInvariant() ?? "",
            Modded = tags.Any(t => t is "oxide" or "carbon" or "modded"),
            Group = GroupRegex.Match(name) is { Success: true } m ? m.Value.ToLowerInvariant() : "",
        };
    }
}

/// <summary>Watches favourite servers and notifies when one of them wipes.</summary>
public static class ServerWatch
{
    static string StatePath => Path.Combine(AppPaths.Roaming, "server-wipes.json");

    public static async Task PollFavoritesAsync(CancellationToken ct)
    {
        if (SteamWeb.Key == null || Settings.Current.FavoriteServers.Count == 0) return;
        var known = JsonStore.Load<Dictionary<string, DateTime>>(StatePath);
        bool changed = false;
        foreach (var address in Settings.Current.FavoriteServers.ToList())
        {
            var server = await SteamServers.FindAsync(address, ct);
            if (server?.Wiped is not { } wiped) continue;
            if (known.TryGetValue(address, out var last) && wiped > last.AddMinutes(1))
                Tray.Notify(Loc.T("Вайп сервера", "Server wipe"), Loc.T($"{server.Name} только что вайпнулся ({server.PlayersText} игроков).", $"{server.Name} just wiped ({server.PlayersText} players)."));
            if (!known.TryGetValue(address, out last) || last != wiped)
            {
                known[address] = wiped;
                changed = true;
            }
        }
        if (changed) JsonStore.Save(StatePath, known);
    }
}
