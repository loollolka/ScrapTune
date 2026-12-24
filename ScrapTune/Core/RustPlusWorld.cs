using RustPlusApi;
using RustPlusContracts;

namespace ScrapTune.Core;

public enum AutoTrigger { Alarm, Night }

/// <summary>«When this alarm goes off, run !база» or «at night switch !свет on, in the morning off».</summary>
public sealed class AutoRule
{
    public Guid ServerId { get; set; }
    public AutoTrigger Trigger { get; set; }
    public ulong AlarmId { get; set; }
    public string Command { get; set; } = "";
}

public sealed record MapImage(byte[] Jpg, int Width, int Height, int Ocean, int WorldSize);

public sealed record MapPoint(AppMarkerType Type, float X, float Y, string Name);

public sealed record ShopOrder(int ItemId, int Quantity, int CurrencyId, int Cost, int Stock, bool Blueprint);

public sealed record Shop(string Name, float X, float Y, bool OutOfStock, List<ShopOrder> Orders);

public sealed record ShopHit(string Item, int Quantity, string Currency, int Cost, int Stock, string Grid, string Shop, bool Blueprint)
{
    public string Text => Loc.T($"{Item}{(Blueprint ? " (чертёж)" : "")} ×{Quantity} за {Cost} {Currency} · {Grid} «{Shop}» · есть {Stock}", $"{Item}{(Blueprint ? " (blueprint)" : "")} ×{Quantity} for {Cost} {Currency} · {Grid} “{Shop}” · {Stock} in stock");
    public string TextEn => $"{Item}{(Blueprint ? " (blueprint)" : "")} x{Quantity} for {Cost} {Currency} · {Grid} \"{Shop}\" · {Stock} in stock";
}

public sealed record ChatLine(DateTime Time, string Name, string Message, bool Mine)
{
    public string Header => $"{Time.ToLocalTime():t}  {Name}";
}

public static partial class RustPlusService
{
    static int _mapSize;
    static List<(string Name, float X, float Y)> _monuments = new();
    static MapImage? _map;
    static List<MapPoint> _points = new();
    static List<Shop> _shops = new();
    static readonly List<ChatLine> Chat = new();

    static readonly HashSet<ulong> SeenCh47 = new(), SeenExplosions = new();
    // Cargo and heli currently on the map; «Exact» is false for ones already there when ScrapTune connected.
    static readonly Dictionary<ulong, MapThing> Cargo = new(), Heli = new();
    static DateTime? _cargoGone, _heliGone;
    static (float X, float Y)? _heliLastPos;
    static readonly List<RigEvent> Rigs = new();
    static bool _markersSeen;
    static DateTime _connectedAt;
    static bool? _isDay;
    static readonly Dictionary<AutoRule, DateTime> LastRuleRun = new();

    public static MapImage? Map => _map;
    public static IReadOnlyList<MapPoint> Points { get { lock (Gate) return _points.ToList(); } }
    public static IReadOnlyList<Shop> Shops { get { lock (Gate) return _shops.ToList(); } }
    public static IReadOnlyList<ChatLine> ChatLines { get { lock (Gate) return Chat.ToList(); } }

    static void ResetWorld()
    {
        lock (Gate)
        {
            SeenCh47.Clear(); SeenExplosions.Clear(); Cargo.Clear(); Heli.Clear(); Rigs.Clear(); TimeSamples.Clear(); Chat.Clear();
            _points = new(); _shops = new();
            _cargoGone = _heliGone = null; _heliLastPos = null; _markersSeen = false; _isDay = null;
            _connectedAt = DateTime.UtcNow; _team.Clear(); _map = null;
        }
    }

    static void SetMap(RustPlusApi.Data.ServerMap m)
    {
        _monuments = m.Monuments?.Where(x => x.X != null && x.Y != null).Select(x => (x.Name ?? "", x.X!.Value, x.Y!.Value)).ToList() ?? new();
        if (m.JpgImage is { Length: > 0 } jpg && m.Width is { } w && m.Height is { } h)
            _map = new MapImage(jpg, (int)w, (int)h, m.OceanMargin ?? 0, _mapSize);
    }

    /// <summary>World position to a pixel on the map picture (the picture has an ocean border around the island).</summary>
    public static (double X, double Y) ToPixel(MapImage map, float x, float y)
    {
        double size = map.WorldSize > 0 ? map.WorldSize : 1;
        double px = map.Ocean + x / size * (map.Width - 2 * map.Ocean);
        double py = map.Height - (map.Ocean + y / size * (map.Height - 2 * map.Ocean));
        return (px, py);
    }

    // ---- map markers ------------------------------------------------------------------------------

    static void UpdateMarkers(IList<AppMarker> markers)
    {
        // The first look after connecting only learns what is already on the map: no "just appeared" alerts for it.
        bool first;
        lock (Gate) { first = !_markersSeen; _markersSeen = true; }
        var now = DateTime.UtcNow;
        List<AppMarker> Of(AppMarkerType t) => markers.Where(m => m.Type == t).ToList();

        foreach (var ch47 in Of(AppMarkerType.Ch47))
        {
            lock (Gate) if (!SeenCh47.Add(ch47.Id)) continue;
            if (first) continue;
            var rig = _monuments
                .Where(mo => mo.Name.Contains("oil_rig", StringComparison.OrdinalIgnoreCase))
                .Select(mo => (mo.Name, Dist: Distance(mo.X, mo.Y, ch47.X, ch47.Y)))
                .Where(r => r.Dist < 600).OrderBy(r => r.Dist).FirstOrDefault();
            if (rig.Name == null) continue;
            var which = rig.Name.Contains("large", StringComparison.OrdinalIgnoreCase) ? "Большая нефтевышка" : "Малая нефтевышка";
            lock (Gate)
            {
                Rigs.Add(new RigEvent(which, Grid(ch47.X, ch47.Y), now));
                if (Rigs.Count > 20) Rigs.RemoveAt(0);
            }
            Emit(RustEvent.OilRig, $"{which} активирована · квадрат {Grid(ch47.X, ch47.Y)}. Ящик откроется через 15 минут.",
                english: $"{(which.StartsWith("Большая") ? "Large oil rig" : "Small oil rig")} activated · grid {Grid(ch47.X, ch47.Y)}. The crate unlocks in 15 minutes.");
        }

        var newCargo = Track(Cargo, Of(AppMarkerType.CargoShip), first, now, out var cargoLeft);
        foreach (var c in newCargo) Emit(RustEvent.Cargo, $"На карте появился карго-корабль · квадрат {Grid(c.X ?? 0, c.Y ?? 0)}", english: $"Cargo ship is on the map · grid {Grid(c.X ?? 0, c.Y ?? 0)}");
        if (cargoLeft.Count > 0) _cargoGone = now;

        var newHeli = Track(Heli, Of(AppMarkerType.PatrolHelicopter), first, now, out var heliLeft);
        foreach (var h in newHeli) Emit(RustEvent.Heli, $"Прилетел патрульный вертолёт · квадрат {Grid(h.X ?? 0, h.Y ?? 0)}", english: $"Patrol helicopter arrived · grid {Grid(h.X ?? 0, h.Y ?? 0)}");
        if (heliLeft.Count > 0)
        {
            _heliGone = now;
            if (heliLeft[^1] is { X: { } hx, Y: { } hy }) _heliLastPos = (hx, hy);
        }

        // A wreck marker appears where the patrol heli or Bradley was destroyed.
        foreach (var boom in Of(AppMarkerType.Explosion))
        {
            lock (Gate) if (!SeenExplosions.Add(boom.Id)) continue;
            if (first) continue;
            var grid = Grid(boom.X, boom.Y);
            bool heliDown = _heliGone is { } gone && now - gone < TimeSpan.FromMinutes(2)
                && _heliLastPos is { } last && Distance(last.X, last.Y, boom.X, boom.Y) < 500;
            bool nearLaunch = _monuments.Any(mo => mo.Name.Contains("launch", StringComparison.OrdinalIgnoreCase) && Distance(mo.X, mo.Y, boom.X, boom.Y) < 700);
            Emit(RustEvent.Explosion, heliDown ? $"Патрульный вертолёт сбит · квадрат {grid}"
                : nearLaunch ? $"Брэдли уничтожен · квадрат {grid}"
                : $"Уничтожен вертолёт или Брэдли · квадрат {grid}",
                english: heliDown ? $"Patrol helicopter shot down · grid {grid}" : nearLaunch ? $"Bradley destroyed · grid {grid}" : $"Heli or Bradley destroyed · grid {grid}");
        }

        var shops = Of(AppMarkerType.VendingMachine).Select(v => new Shop(
            string.IsNullOrWhiteSpace(v.Name) ? Loc.T("Магазин", "Shop") : v.Name.Trim(), v.X, v.Y, v.OutOfStock,
            v.SellOrders.Select(o => new ShopOrder(o.ItemId, o.Quantity, o.CurrencyId, o.CostPerItem, o.AmountInStock, o.ItemIsBlueprint)).ToList())).ToList();
        var points = markers.Where(m => m.Type != AppMarkerType.Player && m.Type != AppMarkerType.GenericRadius)
            .Select(m => new MapPoint(m.Type, m.X, m.Y, m.Name ?? "")).ToList();
        lock (Gate)
        {
            _shops = shops;
            _points = points;
        }
    }

    static double Distance(float ax, float ay, float bx, float by) => Math.Sqrt(Math.Pow(ax - bx, 2) + Math.Pow(ay - by, 2));

    /// <summary>Updates what is on the map now; returns what just appeared, and in <paramref name="left"/> what disappeared.</summary>
    static List<MapThing> Track(Dictionary<ulong, MapThing> known, List<AppMarker> current, bool first, DateTime now, out List<MapThing> left)
    {
        var appeared = new List<MapThing>();
        left = new List<MapThing>();
        lock (Gate)
        {
            foreach (var m in current)
            {
                if (!known.TryGetValue(m.Id, out var thing))
                {
                    known[m.Id] = thing = new MapThing { Since = now, Exact = !first };
                    if (!first) appeared.Add(thing);
                }
                thing.X = m.X;
                thing.Y = m.Y;
            }
            foreach (var id in known.Keys.Where(k => current.All(m => m.Id != k)).ToList())
            {
                left.Add(known[id]);
                known.Remove(id);
            }
        }
        return appeared;
    }

    // ---- vending machines ---------------------------------------------------------------------------

    /// <summary>Offers that sell what the query names, cheapest first.</summary>
    public static List<ShopHit> SearchShops(string query)
    {
        var ids = RustItems.Find(query);
        if (ids.Count == 0) return new();
        return Shops
            .SelectMany(s => s.Orders.Where(o => ids.Contains(o.ItemId) && o.Stock > 0).Select(o => (s, o)))
            .OrderBy(p => p.o.CurrencyId).ThenBy(p => p.o.Quantity > 0 ? (double)p.o.Cost / p.o.Quantity : p.o.Cost)
            .Select(p => new ShopHit(RustItems.Name(p.o.ItemId), p.o.Quantity, RustItems.Name(p.o.CurrencyId), p.o.Cost, p.o.Stock, Grid(p.s.X, p.s.Y), p.s.Name, p.o.Blueprint))
            .ToList();
    }

    // ---- team chat ----------------------------------------------------------------------------------

    static async Task LoadChatHistoryAsync(RustPlus client)
    {
        var r = await client.GetTeamChatAsync();
        if (!r.IsSuccess || r.Data?.Messages is not { } messages) return;
        var me = MyId;
        lock (Gate)
        {
            Chat.Clear();
            Chat.AddRange(messages.Select(m => new ChatLine(m.Time, m.Name ?? "", m.Message ?? "", m.SteamId == me)).TakeLast(100));
        }
    }

    static async Task OnTeamMessageAsync(ulong authorId, string? author, string? text, DateTime time)
    {
        bool mine = authorId == MyId;
        lock (Gate)
        {
            Chat.Add(new ChatLine(time == default ? DateTime.UtcNow : time, author ?? "", text ?? "", mine));
            if (Chat.Count > 100) Chat.RemoveAt(0);
        }
        Changed?.Invoke();
        // Someone else wrote while the user is away from the game: worth a Windows notification.
        if (!mine && !string.IsNullOrWhiteSpace(text) && !text.StartsWith("[ScrapTune]") && !RustGame.IsRunning)
            Emit(RustEvent.TeamChat, text, Loc.T($"Чат команды · {author}", $"Team chat · {author}"), journal: false);
        await OnTeamChatAsync(authorId, author, text);
    }

    /// <summary>Sends a message to the team chat as the user.</summary>
    public static async Task<bool> SendChatAsync(string text)
    {
        if (_client is not { } client || !ServerConnected || string.IsNullOrWhiteSpace(text)) return false;
        var r = await client.SendTeamMessageAsync(text.Trim());
        return r.IsSuccess;
    }

    // ---- automation ---------------------------------------------------------------------------------

    public static List<AutoRule> RulesFor(Guid? server) => Data.Automations.Where(r => r.ServerId == server).ToList();

    public static void SaveRule(AutoRule rule)
    {
        lock (Gate) if (!Data.Automations.Contains(rule)) Data.Automations.Add(rule);
        Save();
    }

    public static void RemoveRule(AutoRule rule)
    {
        lock (Gate) Data.Automations.Remove(rule);
        Save();
    }

    public static string Describe(AutoRule r)
    {
        var alarm = Data.Devices.FirstOrDefault(d => d.ServerId == r.ServerId && d.EntityId == r.AlarmId)?.Name ?? Loc.T("нет сигнализации", "no alarm");
        return r.Trigger == AutoTrigger.Alarm
            ? Loc.T($"Когда сработает «{alarm}» → !{r.Command}", $"When “{alarm}” fires → !{r.Command}")
            : Loc.T($"С наступлением ночи включать, утром выключать → !{r.Command}", $"At nightfall turn on, in the morning turn off → !{r.Command}");
    }

    /// <summary>Push alarms carry only the alarm's name, so they are matched to a paired alarm by it.</summary>
    static void OnPushAlarm(string? title, string? message)
    {
        title ??= Loc.T("Смарт-сигнализация", "Smart alarm");
        Emit(RustEvent.Alarm, string.IsNullOrWhiteSpace(message) ? $"Сработала «{title}»" : $"{title}: {message}", Loc.T($"Тревога: {title}", $"Alarm: {title}"),
            english: string.IsNullOrWhiteSpace(message) ? $"“{title}” triggered" : $"{title}: {message}");
        if (Data.Devices.FirstOrDefault(d => d.ServerId == _clientServer && d.Type == 2 && d.Name.Equals(title, StringComparison.OrdinalIgnoreCase)) is { } alarm)
            _ = RunAlarmRulesAsync(alarm);
    }

    static async Task RunAlarmRulesAsync(PairedDevice alarm)
    {
        foreach (var rule in Data.Automations.Where(r => r.ServerId == _clientServer && r.Trigger == AutoTrigger.Alarm && r.AlarmId == alarm.EntityId).ToList())
        {
            // The live connection and the push both report the same alarm; run once.
            lock (Gate)
            {
                if (LastRuleRun.TryGetValue(rule, out var last) && DateTime.UtcNow - last < TimeSpan.FromMinutes(1)) continue;
                LastRuleRun[rule] = DateTime.UtcNow;
            }
            if (FindCommand(rule.Command) is not { } command) continue;
            var result = await RunCustomAsync(command, "");
            if (result != null) Emit(RustEvent.Automation, $"тревога «{alarm.Name}»: {result}", english: $"alarm \"{alarm.Name}\": {result}");
        }
    }

    static void OnDayPhase(bool day)
    {
        bool? before;
        lock (Gate) { before = _isDay; _isDay = day; }
        if (before is { } was && was != day) _ = RunNightRulesAsync(night: !day);
    }

    static async Task RunNightRulesAsync(bool night)
    {
        foreach (var rule in Data.Automations.Where(r => r.ServerId == _clientServer && r.Trigger == AutoTrigger.Night).ToList())
        {
            if (FindCommand(rule.Command) is not { Action: not CommandAction.Text } command) continue;
            var result = await SetGroupAsync(command, night, null);
            Emit(RustEvent.Automation, (night ? "стемнело: " : "рассвело: ") + result, english: (night ? "night fell: " : "day broke: ") + result);
        }
    }
}
