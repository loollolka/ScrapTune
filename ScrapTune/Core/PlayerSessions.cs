namespace ScrapTune.Core;

/// <summary>One stretch of play seen by ScrapTune: in Rust on one server (or with the server hidden) from start to last sighting.</summary>
public sealed class PlaySession
{
    /// <summary>Game address, or empty when the player was in Rust but Steam didn't show the server.</summary>
    public string Server { get; set; } = "";
    public string ServerName { get; set; } = "";
    public DateTime StartUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public bool Closed { get; set; }

    // A sighting stands for about one poll interval of play.
    public TimeSpan Length => LastSeenUtc - StartUtc + TimeSpan.FromMinutes(1);
}

/// <summary>
/// Play history built from the tracking polls (Steam shows who is in Rust and, with public game details, on which server).
/// There is no free source of past sessions, so history starts when a player is added to tracking.
/// </summary>
public static class PlayerSessions
{
    static readonly object Gate = new();
    static string FilePath => Path.Combine(AppPaths.Roaming, "sessions.json");
    static Dictionary<string, List<PlaySession>>? _data;
    static DateTime _savedAt;
    static bool _dirty;

    /// <summary>A gap longer than this (ScrapTune closed, PC asleep) ends a session.</summary>
    static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(5);

    static Dictionary<string, List<PlaySession>> Data
    {
        get { lock (Gate) return _data ??= JsonStore.Load<Dictionary<string, List<PlaySession>>>(FilePath); }
    }

    public static List<PlaySession> Of(string steamId)
    {
        lock (Gate) return Data.TryGetValue(steamId, out var list) ? list.ToList() : new();
    }

    public static bool HasHistory(string steamId) => Of(steamId).Count > 0;

    /// <summary>Called on every tracking poll with what Steam shows right now.</summary>
    public static void Observe(string steamId, bool inRust, string server, string serverName)
    {
        var now = DateTime.UtcNow;
        bool changed = false;
        lock (Gate)
        {
            if (!Data.TryGetValue(steamId, out var list)) Data[steamId] = list = new();
            var open = list.LastOrDefault(s => !s.Closed);
            if (open != null && (now - open.LastSeenUtc > MaxGap || !inRust || open.Server != server))
            {
                open.Closed = true;
                changed = true;
                open = null;
            }
            if (inRust)
            {
                if (open == null)
                {
                    list.Add(new PlaySession { Server = server, ServerName = serverName, StartUtc = now, LastSeenUtc = now });
                    changed = true;
                }
                else
                {
                    open.LastSeenUtc = now;
                    if (serverName.Length > 0) open.ServerName = serverName;
                    _dirty = true;
                }
            }
            // Keep a bit more than a year.
            if (list.Count > 0 && list[0].StartUtc < now.AddDays(-400))
            {
                list.RemoveAll(s => s.StartUtc < now.AddDays(-400));
                changed = true;
            }
        }
        // New and finished sessions are saved at once; the running one only every few minutes.
        if (changed || (_dirty && now - _savedAt > TimeSpan.FromMinutes(5))) Save();
    }

    public static void Forget(string steamId)
    {
        lock (Gate) Data.Remove(steamId);
        Save();
    }

    public static void Save()
    {
        lock (Gate)
        {
            JsonStore.Save(FilePath, Data);
            _savedAt = DateTime.UtcNow;
            _dirty = false;
        }
    }
}
