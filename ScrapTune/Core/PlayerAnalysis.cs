using System.Text.RegularExpressions;

namespace ScrapTune.Core;

public sealed record RadarAxis(string Title, double Score, string Detail);

/// <summary>Level: 0 weak, 1 normal, 2 good, 3 suspiciously high.</summary>
public sealed record GaugeValue(string Title, double Value, double Max, string Text, string Verdict, int Level, string Detail);

public sealed record ResourceValue(string Title, double Amount, double PerHour, double Position);

public sealed record RiskResult(int Score, string Verdict, int Level, List<string> Reasons);

public sealed record ServerHours(string Address, string Name, TimeSpan Played, DateTime FirstSeen, DateTime LastSeen, string? Mode, List<PlaySession> Sessions);

public sealed class ActivityReport
{
    public Dictionary<DateTime, double> HoursByDay { get; init; } = new();
    public (DateTime Day, double Hours)? Peak { get; init; }
    public string BusyDays { get; init; } = "";
    public string QuietDays { get; init; } = "";
    public string UsualHours { get; init; } = "";
    public TimeSpan InRust { get; init; }
    public TimeSpan OnServers { get; init; }
    public List<ServerHours> Servers { get; init; } = new();
    public DateTime Since { get; init; }
}

/// <summary>Turns raw Steam stats and ScrapTune's own session history into the numbers the statistics page shows.</summary>
public static class PlayerAnalysis
{
    static double S(PlayerProfile p, params string[] keys) => keys.Max(k => RustStatNames.Get(p.Stats, k) ?? 0);
    static double Hours(PlayerProfile p) => Math.Max(1, p.RustHours ?? 1);
    static double Part(double value, double full) => full <= 0 ? 0 : Math.Clamp(value / full, 0, 1);

    public static double Kills(PlayerProfile p) => S(p, "kill_player");
    public static double Deaths(PlayerProfile p) => S(p, "deaths");
    public static double Headshots(PlayerProfile p) => S(p, "headshot", "headshots");
    public static double PlayerHits(PlayerProfile p) => S(p, "bullet_hit_player");
    public static double ShotsFired(PlayerProfile p) => S(p, "bullet_fired");

    /// <summary>Bullets that hit a player, per bullet fired — shots at walls and barrels don't flatter it.</summary>
    public static double Accuracy(PlayerProfile p)
    {
        double fired = S(p, "bullet_fired");
        return fired > 0 ? Math.Min(1, PlayerHits(p) / fired) : 0;
    }

    public static List<RadarAxis> Radar(PlayerProfile p)
    {
        double h = Hours(p);
        double playerAcc = Accuracy(p);
        double hs = PlayerHits(p) > 0 ? Headshots(p) / PlayerHits(p) : 0;
        double kph = Kills(p) / h;
        double kd = Deaths(p) > 0 ? Kills(p) / Deaths(p) : 0;
        double pve = new[] { "kill_scientist", "kill_bear", "kill_boar", "kill_wolf", "kill_stag", "kill_chicken", "kill_horse" }.Sum(k => S(p, k)) / h;
        double farm = (S(p, "harvested_wood", "harvest.wood") + S(p, "harvested_stones", "harvest.stones") + S(p, "acquired_metal.ore", "harvest.metal_ore")
            + S(p, "harvest.sulfur_ore") + S(p, "acquired_scrap") * 10) / h;
        double build = (S(p, "placed_blocks") + S(p, "upgraded_blocks")) / h;
        double life = Deaths(p) > 0 ? h / Deaths(p) : 0;
        return new()
        {
            new(Loc.T("Аим", "Aim"), 0.5 * Part(playerAcc, 0.5) + 0.5 * Part(hs, 0.6), Loc.T($"точность {playerAcc:P0}, в голову {hs:P0}", $"accuracy {playerAcc:P0}, headshots {hs:P0}")),
            new("PvP", 0.5 * Part(kd, 2) + 0.5 * Part(kph, 2), Loc.T($"K/D {kd:0.00}, {kph:0.00} убийства в час", $"K/D {kd:0.00}, {kph:0.00} kills per hour")),
            new("PvE", Part(pve, 3), Loc.T($"{pve:0.0} NPC и животных в час", $"{pve:0.0} NPCs and animals per hour")),
            new(Loc.T("Фарм", "Farm"), Part(farm, 3000), Loc.T($"{farm:N0} ресурсов в час", $"{farm:N0} resources per hour")),
            new(Loc.T("Стройка", "Building"), Part(build, 70), Loc.T($"{build:0.0} блоков в час", $"{build:0.0} blocks per hour")),
            new(Loc.T("Выживание", "Survival"), Part(life, 0.8), Loc.T($"{life:0.00} ч жизни на смерть", $"{life:0.00} h alive per death")),
        };
    }

    public static string PlayerType(List<RadarAxis> axes)
    {
        var top = axes.MaxBy(a => a.Score)!;
        if (top.Score < 0.15) return Loc.T("Новичок", "Newbie");
        return axes.IndexOf(top) switch
        {
            0 => Loc.T("Стрелок", "Shooter"), 1 => Loc.T("ПвП-игрок", "PvP player"), 2 => Loc.T("Охотник на NPC", "NPC hunter"), 3 => Loc.T("Фармер", "Farmer"),
            4 => Loc.T("Строитель", "Builder"), _ => Loc.T("Выживальщик", "Survivor"),
        };
    }

    public static List<GaugeValue> Gauges(PlayerProfile p)
    {
        double kd = Deaths(p) > 0 ? Kills(p) / Deaths(p) : Kills(p);
        double acc = Accuracy(p) * 100;
        double hs = PlayerHits(p) > 0 ? Headshots(p) / PlayerHits(p) * 100 : 0;
        (string, int) Kd() => kd < 0.8 ? (Loc.T("Не очень", "Not great"), 0) : kd < 1.5 ? (Loc.T("Нормально", "Normal"), 1) : kd < 2.5 ? (Loc.T("Хорошо", "Good"), 2) : (Loc.T("Отлично", "Excellent"), 2);
        (string, int) Acc() => acc < 15 ? (Loc.T("Слабо", "Weak"), 0) : acc < 35 ? (Loc.T("Нормально", "Normal"), 1) : acc < 50 ? (Loc.T("Хорошо", "Good"), 2) : (Loc.T("Подозрительно высокая", "Suspiciously high"), 3);
        (string, int) Hs() => hs < 15 ? (Loc.T("Слабо", "Weak"), 0) : hs < 35 ? (Loc.T("Нормально", "Normal"), 1) : hs < 55 ? (Loc.T("Хорошо", "Good"), 2) : (Loc.T("Подозрительно высоко", "Suspiciously high"), 3);
        var (kdText, kdLevel) = Kd();
        var (accText, accLevel) = Acc();
        var (hsText, hsLevel) = Hs();
        return new()
        {
            new(Loc.T("Убийства к смертям", "Kills to deaths"), kd, 3, kd.ToString("0.00"), kdText, kdLevel, Loc.T($"{Kills(p):N0} убийств, {Deaths(p):N0} смертей", $"{Kills(p):N0} kills, {Deaths(p):N0} deaths")),
            new(Loc.T("Общая точность", "Overall accuracy"), acc, 60, $"{acc:0}%", accText, accLevel, Loc.T($"{PlayerHits(p):N0} попаданий по игрокам из {ShotsFired(p):N0} выстрелов", $"{PlayerHits(p):N0} player hits out of {ShotsFired(p):N0} shots")),
            new(Loc.T("Точность в голову", "Headshot accuracy"), hs, 60, $"{hs:0}%", hsText, hsLevel, Loc.T($"{Headshots(p):N0} из {PlayerHits(p):N0} попаданий по игрокам", $"{Headshots(p):N0} of {PlayerHits(p):N0} player hits")),
        };
    }

    public static List<ResourceValue> Resources(PlayerProfile p)
    {
        double h = Hours(p);
        ResourceValue R(string title, double amount, double typical) => new(title, amount, amount / h, Part(amount / h, typical * 2));
        return new List<ResourceValue>
        {
            R(Loc.T("Дерево", "Wood"), S(p, "harvested_wood", "harvest.wood"), 600),
            R(Loc.T("Камень", "Stone"), S(p, "harvested_stones", "harvest.stones"), 400),
            R(Loc.T("Мет. руда", "Metal ore"), S(p, "acquired_metal.ore", "harvest.metal_ore"), 800),
            R(Loc.T("Серная руда", "Sulfur ore"), S(p, "harvest.sulfur_ore"), 400),
            R(Loc.T("Скрап", "Scrap"), S(p, "acquired_scrap"), 60),
            R(Loc.T("Топливо", "Low grade fuel"), S(p, "acquired_lowgradefuel"), 40),
            R(Loc.T("Ткань", "Cloth"), S(p, "harvested_cloth", "harvest.cloth"), 20),
            R(Loc.T("Кожа", "Leather"), S(p, "harvested_leather"), 8),
        }.Where(r => r.Amount > 0).ToList();
    }

    /// <summary>A rough 0–100 «should I worry about this player» score from bans, account age and odd stats.</summary>
    public static RiskResult Risk(PlayerProfile p)
    {
        int score = 0;
        var why = new List<string>();
        void Add(int points, string reason) { score += points; why.Add($"+{points}: {reason}"); }

        if (p.GameBans > 0) Add(Math.Min(60, 45 + 10 * (p.GameBans - 1)), Loc.T($"игровых банов: {p.GameBans} (в Rust это бан EAC)", $"game bans: {p.GameBans} (in Rust this is an EAC ban)"));
        if (p.VacBans > 0) Add(Math.Min(40, 25 + 10 * (p.VacBans - 1)), Loc.T($"VAC-банов: {p.VacBans}", $"VAC bans: {p.VacBans}"));
        if ((p.GameBans > 0 || p.VacBans > 0) && p.DaysSinceLastBan < 365) Add(10, Loc.T($"последний бан {p.DaysSinceLastBan} дн. назад", $"last ban {p.DaysSinceLastBan} days ago"));
        if (p.CommunityBanned) Add(10, Loc.T("бан в сообществе Steam", "Steam community ban"));
        if (p.Created is { } created)
        {
            var age = DateTime.Now - created;
            if (age.TotalDays < 30) Add(20, Loc.T($"аккаунту {age.TotalDays:0} дн.", $"account is {age.TotalDays:0} days old"));
            else if (age.TotalDays < 180) Add(8, Loc.T($"аккаунту {age.TotalDays / 30:0} мес.", $"account is {age.TotalDays / 30:0} months old"));
        }
        if (!p.IsPublic) Add(10, Loc.T("профиль закрыт", "profile is private"));
        else if (p.Stats.Count == 0) Add(8, Loc.T("статистика Rust скрыта", "Rust stats are hidden"));

        if (p.Stats.Count > 0)
        {
            double hs = PlayerHits(p) > 200 ? Headshots(p) / PlayerHits(p) : 0;
            if (hs > 0.55) Add(20, Loc.T($"{hs:P0} попаданий в голову", $"{hs:P0} headshots"));
            else if (hs > 0.45) Add(10, Loc.T($"{hs:P0} попаданий в голову", $"{hs:P0} headshots"));
            double kd = Deaths(p) > 0 ? Kills(p) / Deaths(p) : 0;
            if (kd > 4 && Kills(p) > 100) Add(15, $"K/D {kd:0.0}");
            if (p.RustHours is < 50 && Kills(p) > 100) Add(10, Loc.T($"{Kills(p):N0} убийств за {p.RustHours:0} ч", $"{Kills(p):N0} kills in {p.RustHours:0} h"));
            foreach (var sign in KdCheck.Analyze(p).Where(s => s.Suspicious).Take(2)) Add(8, sign.Title.ToLowerInvariant());
        }
        score = Math.Clamp(score, 0, 100);
        if (why.Count == 0) why.Add(Loc.T("банов нет, статистика без странностей", "no bans, nothing odd in the stats"));
        return score < 20 ? new(score, Loc.T("Игрок надёжный", "Trustworthy player"), 2, why)
            : score < 50 ? new(score, Loc.T("Есть вопросы", "Some doubts"), 1, why)
            : new(score, Loc.T("Подозрительный", "Suspicious"), 0, why);
    }

    // ---- activity from ScrapTune's own sessions ---------------------------------------------------

    static readonly (string Mode, Regex Pattern)[] Modes =
    {
        ("BedWars", new(@"bed\s*wars", RegexOptions.IgnoreCase)),
        ("FFA", new(@"\bffa\b", RegexOptions.IgnoreCase)),
        ("Arena", new(@"\barena", RegexOptions.IgnoreCase)),
        ("1v1", new(@"\b1v1\b|\b1vs1\b", RegexOptions.IgnoreCase)),
        ("Aim Train", new(@"aim\s*train|\baim\b|training|ukn|\btrain\b", RegexOptions.IgnoreCase)),
        ("Minicopter", new(@"copter|kopter", RegexOptions.IgnoreCase)),
        ("Creative", new(@"creative|sandbox|build\s*server", RegexOptions.IgnoreCase)),
        ("Battlefield", new(@"battlefield|\bbf\b|combat\s*tag", RegexOptions.IgnoreCase)),
    };

    /// <summary>Training and minigame servers (aim train, bedwars, arenas…) by their name; null for normal survival servers.</summary>
    public static string? ModeOf(string serverName) => Modes.FirstOrDefault(m => m.Pattern.IsMatch(serverName)).Mode;

    public static ActivityReport? Activity(string steamId)
    {
        var sessions = PlayerSessions.Of(steamId);
        if (sessions.Count == 0) return null;

        var byDay = new Dictionary<DateTime, double>();
        var byWeekday = new double[7];
        var byHour = new double[24];
        foreach (var s in sessions)
        {
            // Split each session over local calendar days and hours.
            var start = s.StartUtc.ToLocalTime();
            var end = start + s.Length;
            for (var t = start; t < end;)
            {
                var next = new DateTime(t.Year, t.Month, t.Day, t.Hour, 0, 0).AddHours(1);
                var until = next < end ? next : end;
                double hours = (until - t).TotalHours;
                byDay[t.Date] = byDay.GetValueOrDefault(t.Date) + hours;
                byWeekday[((int)t.DayOfWeek + 6) % 7] += hours;
                byHour[t.Hour] += hours;
                t = until;
            }
        }

        string[] names = { Loc.T("понедельник", "Monday"), Loc.T("вторник", "Tuesday"), Loc.T("среда", "Wednesday"), Loc.T("четверг", "Thursday"), Loc.T("пятница", "Friday"), Loc.T("суббота", "Saturday"), Loc.T("воскресенье", "Sunday") };
        var order = Enumerable.Range(0, 7).OrderByDescending(i => byWeekday[i]).ToList();
        string Days(IEnumerable<int> days) => string.Join(", ", days.OrderBy(i => i).Select(i => names[i]));
        var busy = order.Take(2).Where(i => byWeekday[i] > 0).ToList();
        var quiet = order.AsEnumerable().Reverse().Take(2).ToList();

        // The busiest four-hour window of the day.
        int bestHour = Enumerable.Range(0, 24).MaxBy(hh => Enumerable.Range(0, 4).Sum(k => byHour[(hh + k) % 24]));
        string usual = byHour.Sum() > 0 ? $"{bestHour:00}:00–{(bestHour + 4) % 24:00}:00" : "";

        var servers = sessions.Where(s => s.Server.Length > 0).GroupBy(s => s.Server).Select(g =>
        {
            var name = g.Select(s => s.ServerName).LastOrDefault(n => n.Length > 0 && n != g.Key) ?? g.Key;
            return new ServerHours(g.Key, name, TimeSpan.FromTicks(g.Sum(s => s.Length.Ticks)),
                g.Min(s => s.StartUtc).ToLocalTime(), g.Max(s => s.LastSeenUtc).ToLocalTime(), ModeOf(name), g.OrderBy(s => s.StartUtc).ToList());
        }).OrderByDescending(s => s.Played).ToList();

        var peak = byDay.Count > 0 ? byDay.MaxBy(d => d.Value) : default;
        return new ActivityReport
        {
            HoursByDay = byDay,
            Peak = byDay.Count > 0 ? (peak.Key, peak.Value) : null,
            BusyDays = busy.Count > 0 ? Days(busy) : "",
            QuietDays = Days(quiet),
            UsualHours = usual,
            InRust = TimeSpan.FromTicks(sessions.Sum(s => s.Length.Ticks)),
            OnServers = TimeSpan.FromTicks(servers.Sum(s => s.Played.Ticks)),
            Servers = servers,
            Since = sessions.Min(s => s.StartUtc).ToLocalTime(),
        };
    }

    public static string FormatHours(TimeSpan t) =>
        t.TotalHours >= 1 ? Loc.T($"{t.TotalHours:0} ч", $"{t.TotalHours:0} h") : Loc.T($"{Math.Max(1, t.TotalMinutes):0} мин", $"{Math.Max(1, t.TotalMinutes):0} min");
}
