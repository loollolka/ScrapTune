using System.Globalization;
using System.Text.RegularExpressions;
using RustPlusApi;

namespace ScrapTune.Core;

public enum CommandAction { On, Off, Toggle, Timed, Text }

/// <summary>A team chat command the user made: «!база» switches a group of devices, «!код» answers with text.</summary>
public sealed class CustomCommand
{
    public Guid ServerId { get; set; }
    public string Name { get; set; } = "";
    public CommandAction Action { get; set; }
    public List<uint> Devices { get; set; } = new();
    /// <summary>For <see cref="CommandAction.Timed"/>: how long the devices stay on unless the chat names another time.</summary>
    public int Seconds { get; set; } = 600;
    public string Text { get; set; } = "";
    public bool OnlyMe { get; set; }
}

/// <summary>A switch to turn off later. Kept on disk so a switch left on when ScrapTune closed is turned off on the next start.</summary>
public sealed class SwitchTimer
{
    public Guid ServerId { get; set; }
    public uint EntityId { get; set; }
    public DateTime OffAtUtc { get; set; }
    public string Command { get; set; } = "";
}

public sealed class MapThing
{
    public DateTime Since { get; set; }
    public bool Exact { get; set; }
    public float? X { get; set; }
    public float? Y { get; set; }
}

public sealed record RigEvent(string Which, string Grid, DateTime At);

public static partial class RustPlusService
{
    /// <summary>Extra information commands outside the fixed bot list, with their Russian names.</summary>
    static readonly Dictionary<string, string> ExtraAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["карго"] = "cargo", ["вышка"] = "rig", ["вышки"] = "rig", ["oil"] = "rig", ["oilrig"] = "rig",
        ["верт"] = "heli", ["вертолёт"] = "heli", ["вертолет"] = "heli", ["helicopter"] = "heli",
        ["апкип"] = "upkeep", ["шкаф"] = "upkeep", ["tc"] = "upkeep", ["магазин"] = "shop", ["найти"] = "shop",
    };

    static readonly string[] ExtraCommands = { "cargo", "rig", "heli", "upkeep", "shop" };

    /// <summary>Words taken by the bot's own commands; custom commands can't use them.</summary>
    public static bool IsBuiltInWord(string word) =>
        BotCommands.Any(c => c.Name.Equals(word, StringComparison.OrdinalIgnoreCase)) || BotAliases.ContainsKey(word)
        || ExtraCommands.Contains(word, StringComparer.OrdinalIgnoreCase) || ExtraAliases.ContainsKey(word);

    const int ChatChunk = 120; // Rust cuts long team chat messages
    static readonly SemaphoreSlim TimerGate = new(1, 1);
    static readonly List<(DateTime At, float Time, bool Day)> TimeSamples = new();

    public static List<CustomCommand> CommandsFor(Guid? server) => Data.Commands.Where(c => c.ServerId == server).OrderBy(c => c.Name).ToList();

    public static List<PairedDevice> SwitchesOf(Guid? server) => Data.Devices.Where(d => d.ServerId == server && d.Type == 1).ToList();

    public static void RemoveCommand(CustomCommand c)
    {
        lock (Gate) Data.Commands.Remove(c);
        Save();
    }

    public static void SaveCommand(CustomCommand c)
    {
        lock (Gate) if (!Data.Commands.Contains(c)) Data.Commands.Add(c);
        Save();
    }

    /// <summary>Why the command can't be saved, or null when it is fine.</summary>
    public static string? Validate(CustomCommand c, CustomCommand? original)
    {
        if (c.Name.Length == 0) return Loc.T("Впишите слово команды, например «база».", "Enter the command word, for example “base”.");
        if (c.Name.Any(char.IsWhiteSpace)) return Loc.T("В слове команды не должно быть пробелов.", "The command word must not contain spaces.");
        if (c.Name.Length > 24) return Loc.T("Слово команды длиннее 24 символов.", "The command word is longer than 24 characters.");
        if (IsBuiltInWord(c.Name)) return Loc.T($"«{c.Name}» уже есть среди встроенных команд.", $"“{c.Name}” is already a built-in command.");
        if (Data.Commands.Any(x => x != original && x.ServerId == c.ServerId && x.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)))
            return Loc.T($"Команда «{c.Name}» уже есть.", $"The command “{c.Name}” already exists.");
        if (c.Action != CommandAction.Text && c.Devices.Count == 0) return Loc.T("Отметьте хотя бы одно устройство.", "Tick at least one device.");
        if (c.Action == CommandAction.Timed && c.Seconds is < 5 or > 86400) return Loc.T("Время — от 5 секунд до 24 часов.", "Time must be from 5 seconds to 24 hours.");
        if (c.Action == CommandAction.Text && string.IsNullOrWhiteSpace(c.Text)) return Loc.T("Впишите текст ответа.", "Enter the reply text.");
        return null;
    }

    public static string Describe(CustomCommand c)
    {
        var all = SwitchesOf(c.ServerId);
        var names = c.Devices.Select(id => all.FirstOrDefault(d => d.EntityId == id)?.Name ?? Loc.T("нет устройства", "no device")).ToList();
        var list = string.Join(", ", names);
        var what = c.Action switch
        {
            CommandAction.On => Loc.T($"включает: {list}", $"turns on: {list}"),
            CommandAction.Off => Loc.T($"выключает: {list}", $"turns off: {list}"),
            CommandAction.Toggle => Loc.T($"переключает: {list}", $"toggles: {list}"),
            CommandAction.Timed => Loc.T($"включает на {FormatDuration(TimeSpan.FromSeconds(c.Seconds))}: {list}", $"turns on for {FormatDuration(TimeSpan.FromSeconds(c.Seconds), Loc.En)}: {list}"),
            _ => Loc.T($"отвечает: «{(c.Text.Length > 60 ? c.Text[..60] + "…" : c.Text)}»", $"replies: “{(c.Text.Length > 60 ? c.Text[..60] + "…" : c.Text)}”"),
        };
        return what + (c.OnlyMe ? Loc.T(" · только вы", " · only you") : Loc.T(" · вся команда", " · whole team"));
    }

    // ---- team chat ----------------------------------------------------------------------------------

    static async Task OnTeamChatAsync(ulong authorId, string? author, string? text)
    {
        var prefix = Data.Prefix is { Length: 1 } sign ? sign : "!";
        if (!Data.ChatCommands || _client is not { } client || string.IsNullOrWhiteSpace(text) || !text.StartsWith(prefix)) return;
        var body = text[1..].Trim();
        if (body.Length == 0) return;
        var space = body.IndexOf(' ');
        var verb = (space < 0 ? body : body[..space]).ToLowerInvariant();
        var arg = space < 0 ? "" : body[(space + 1)..].Trim();

        string? reply;
        try { reply = await RunAsync(client, authorId, author, verb, arg, body); }
        catch (Exception e)
        {
            Log.Error("rust+ command", e);
            reply = L("не получилось: ", "failed: ") + e.Message;
        }
        if (reply == null) return;
        await SendTeamAsync(reply);
        Journal(Loc.T($"Команда от {author}: {text} → {reply}", $"Command from {author}: {text} → {reply}"), false);
    }

    /// <summary>The bot's fixed commands first, then the extra information commands, custom commands and device names.</summary>
    static async Task<string?> RunAsync(RustPlus client, ulong authorId, string? author, string verb, string arg, string body)
    {
        var (handled, botReply) = await RunBotAsync(client, authorId, author, verb, arg);
        if (handled) return botReply;

        if (ExtraAliases.TryGetValue(verb, out var extra)) verb = extra;
        switch (verb)
        {
            case "cargo": return MapText(L("карго", "cargo"), Cargo, _cargoGone, L("уплыло", "left"));
            case "heli": return MapText(L("вертолёт", "heli"), Heli, _heliGone, L("улетел или сбит", "left or shot down"));
            case "rig": return RigText();
            case "upkeep": return UpkeepReply();
            case "shop": return arg.Length == 0 ? L($"что найти? {Data.Prefix}shop калаш", $"find what? {Data.Prefix}shop ak") : ShopReply(arg);
        }
        if (FindCommand(verb) is { } command)
            return Allowed(command, authorId) ? await RunCustomAsync(command, arg) : Denied(command);
        if (FindSwitch(body) is { } toggle) return await SetOneAsync(toggle, toggle.IsOn != true);
        if (FindStorage(body) is { } storage) return StorageReply(storage);
        return null;
    }

    static PairedDevice? FindStorage(string name) =>
        Data.Devices.FirstOrDefault(d => d.ServerId == _clientServer && d.Type == 3 && d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    static string UpkeepReply()
    {
        var cupboards = Data.Devices.Where(d => d.ServerId == _clientServer && d.IsCupboard).ToList();
        if (cupboards.Count == 0)
            return L("нет мониторов на шкафах: поставьте монитор хранилища на шкаф и привяжите его", "no TC monitors: put a storage monitor on the tool cupboard and pair it");
        return string.Join("; ", cupboards.Select(d => $"{d.Name}: {UpkeepChat(d)}"));
    }

    static string StorageReply(PairedDevice d)
    {
        var items = StorageSummary(d, 8);
        var head = d.IsCupboard ? $"{d.Name} ({UpkeepChat(d)})" : d.Name;
        return items.Length == 0 ? $"{head}: {L("пусто", "empty")}" : $"{head}: {items}";
    }

    /// <summary>«Дерево 12000, Камень 8000…» — the biggest stacks first, same items added up.</summary>
    public static string StorageSummary(PairedDevice d, int top) =>
        string.Join(", ", d.Items.GroupBy(i => (i.Id, i.Blueprint))
            .Select(g => (Name: RustItems.Name(g.Key.Id) + (g.Key.Blueprint ? L(" (чертёж)", " (blueprint)") : ""), Count: g.Sum(i => i.Quantity)))
            .OrderByDescending(x => x.Count).Take(top).Select(x => $"{x.Name} {x.Count:N0}"));

    static string ShopReply(string query)
    {
        if (Shops.Count == 0) return L("на карте нет торговых автоматов игроков", "no player vending machines on the map");
        var hits = SearchShops(query);
        if (hits.Count == 0)
            return RustItems.Find(query).Count == 0 ? L($"не знаю предмет «{query}»", $"unknown item \"{query}\"") : L($"«{query}» никто не продаёт", $"nobody sells \"{query}\"");
        return string.Join("; ", hits.Take(4).Select(h => English ? h.TextEn : h.Text)) + (hits.Count > 4 ? L($"; и ещё {hits.Count - 4}", $"; and {hits.Count - 4} more") : "");
    }

    static CustomCommand? FindCommand(string name) =>
        Data.Commands.FirstOrDefault(c => c.ServerId == _clientServer && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    static PairedDevice? FindSwitch(string name) =>
        SwitchesOf(_clientServer).FirstOrDefault(d => d.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    static bool Allowed(CustomCommand c, ulong authorId) => !c.OnlyMe || authorId == MyId;

    static string Denied(CustomCommand c) =>
        L($"{Data.Prefix}{c.Name} может запускать только владелец ScrapTune", $"{Data.Prefix}{c.Name} is only for the ScrapTune owner");

    static async Task<string?> RunCustomAsync(CustomCommand c, string arg)
    {
        switch (c.Action)
        {
            case CommandAction.Text:
                return c.Text;
            case CommandAction.On:
                return await SetGroupAsync(c, true, null);
            case CommandAction.Off:
                return await SetGroupAsync(c, false, null);
            case CommandAction.Toggle:
                bool anyOn = SwitchesOf(c.ServerId).Any(d => c.Devices.Contains(d.EntityId) && d.IsOn == true);
                return await SetGroupAsync(c, !anyOn, null);
            default:
                TimeSpan time = TimeSpan.FromSeconds(c.Seconds);
                if (arg.Length > 0)
                {
                    var p = Data.Prefix;
                    if (ParseDuration(arg) is not { } custom)
                        return L($"не понял время «{arg}». Пример: {p}{c.Name} 30, {p}{c.Name} 2ч, {p}{c.Name} 45с", $"can't read the time \"{arg}\". Example: {p}{c.Name} 30, {p}{c.Name} 2h, {p}{c.Name} 45s");
                    time = custom;
                }
                return await SetGroupAsync(c, true, time);
        }
    }

    static async Task<string> SetGroupAsync(CustomCommand c, bool on, TimeSpan? time)
    {
        var devices = SwitchesOf(c.ServerId).Where(d => c.Devices.Contains(d.EntityId)).ToList();
        if (devices.Count == 0) return L($"{c.Name}: устройства не найдены — привяжите их заново", $"{c.Name}: devices not found, pair them again");
        int ok = 0;
        foreach (var d in devices) if (await SetSwitchAsync(d, on)) ok++;
        lock (Gate)
        {
            // A new on or off replaces any pending turn-off for these switches.
            Data.Timers.RemoveAll(t => t.ServerId == c.ServerId && devices.Any(d => d.EntityId == t.EntityId));
            if (on && time is { } span)
                foreach (var d in devices)
                    Data.Timers.Add(new SwitchTimer { ServerId = c.ServerId, EntityId = d.EntityId, OffAtUtc = DateTime.UtcNow + span, Command = c.Name });
        }
        Save();
        if (on && time is { } wait) ScheduleTimers(wait);

        var state = !on ? L("выключено", "off") : time is { } t ? L($"включено на {FormatDuration(t)}", $"on for {FormatDuration(t, true)}") : L("включено", "on");
        return ok == devices.Count ? $"{c.Name}: {state}"
            : ok == 0 ? $"{c.Name}: {L("не удалось переключить", "couldn't switch")}"
            : $"{c.Name}: {state} {ok} {L("из", "of")} {devices.Count}";
    }

    static async Task<string> SetOneAsync(PairedDevice d, bool on)
    {
        lock (Gate) Data.Timers.RemoveAll(t => t.ServerId == d.ServerId && t.EntityId == d.EntityId);
        return await SetSwitchAsync(d, on)
            ? $"{d.Name}: {(on ? L("включено", "on") : L("выключено", "off"))}"
            : $"{d.Name}: {L("не удалось", "failed")}";
    }

    // ---- timers -------------------------------------------------------------------------------------

    static void ScheduleTimers(TimeSpan wait) =>
        _ = Task.Delay(wait + TimeSpan.FromSeconds(1)).ContinueWith(_ => ProcessTimersAsync());

    /// <summary>Turns off switches whose time is up. Runs on every poll, after connecting and when a timer is due.</summary>
    static async Task ProcessTimersAsync()
    {
        if (_client == null || !ServerConnected) return;
        await TimerGate.WaitAsync();
        try
        {
            var now = DateTime.UtcNow;
            List<SwitchTimer> due;
            lock (Gate) due = Data.Timers.Where(t => t.ServerId == _clientServer && t.OffAtUtc <= now).ToList();
            if (due.Count == 0) return;

            var done = new List<string>();
            foreach (var group in due.GroupBy(t => t.Command))
            {
                int off = 0;
                foreach (var t in group)
                {
                    var device = SwitchesOf(t.ServerId).FirstOrDefault(d => d.EntityId == t.EntityId);
                    bool finished = device == null || await SetSwitchAsync(device, false);
                    if (finished && device != null) off++;
                    // A switch that keeps failing (destroyed, server wiped) is given up on after an hour.
                    if (finished || now - t.OffAtUtc > TimeSpan.FromHours(1)) lock (Gate) Data.Timers.Remove(t);
                }
                if (off > 0) done.Add(group.Key);
            }
            Save();
            foreach (var name in done) Emit(RustEvent.Timer, $"{name}: выключено по таймеру", english: $"{name}: turned off by timer");
        }
        catch (Exception e)
        {
            Log.Error("rust+ timers", e);
        }
        finally
        {
            TimerGate.Release();
        }
    }

    /// <summary>«30» or «30м» → minutes, «45с» → seconds, «2ч» or «1,5ч» → hours.</summary>
    public static TimeSpan? ParseDuration(string text)
    {
        var m = Regex.Match(text.Trim().ToLowerInvariant(), @"^(\d+(?:[.,]\d+)?)\s*(с|сек|s|sec|м|мин|m|min|ч|час|часа|часов|h)?$");
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
        var span = m.Groups[2].Value switch
        {
            "с" or "сек" or "s" or "sec" => TimeSpan.FromSeconds(n),
            "ч" or "час" or "часа" or "часов" or "h" => TimeSpan.FromHours(n),
            _ => TimeSpan.FromMinutes(n),
        };
        return span.TotalSeconds is >= 5 and <= 86400 ? span : null;
    }

    public static string FormatDuration(TimeSpan t) => FormatDuration(t, false);

    public static string FormatDuration(TimeSpan t, bool english)
    {
        var (s, m, h, d) = english ? ("s", "min", "h", "d") : ("с", "мин", "ч", "д");
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalSeconds < 60) return $"{(int)Math.Round(t.TotalSeconds)} {s}";
        if (t.TotalMinutes < 60) return t.Seconds == 0 ? $"{(int)t.TotalMinutes} {m}" : $"{(int)t.TotalMinutes} {m} {t.Seconds} {s}";
        if (t.TotalHours < 48) return t.Minutes == 0 ? $"{(int)t.TotalHours} {h}" : $"{(int)t.TotalHours} {h} {t.Minutes} {m}";
        return $"{(int)t.TotalDays} {d} {t.Hours} {h}";
    }

    /// <summary>«5 мин», «3 ч», «2 д» — a rough "how long ago" in the chat's language.</summary>
    static string AgoText(TimeSpan t) => English
        ? (t.TotalMinutes < 60 ? $"{Math.Max(1, (int)t.TotalMinutes)} min" : t.TotalHours < 48 ? $"{(int)t.TotalHours} h" : $"{(int)t.TotalDays} d")
        : RustServer.Ago(t);

    // ---- information commands ------------------------------------------------------------------

    static string MapText(string what, Dictionary<uint, MapThing> things, DateTime? gone, string goneWord)
    {
        var now = DateTime.UtcNow;
        lock (Gate)
        {
            if (things.Count > 0)
                return what + ": " + string.Join("; ", things.Values.Select(t =>
                    L($"квадрат {(t.X is { } x && t.Y is { } y ? Grid(x, y) : "?")}, на карте {(t.Exact ? "" : "не меньше ")}{AgoText(now - t.Since)}",
                      $"grid {(t.X is { } x2 && t.Y is { } y2 ? Grid(x2, y2) : "?")}, on the map {(t.Exact ? "" : "at least ")}{AgoText(now - t.Since)}")));
            return gone is { } g
                ? L($"{what}: сейчас нет, {goneWord} {AgoText(now - g)} назад", $"{what}: not on the map, {goneWord} {AgoText(now - g)} ago")
                : L($"{what}: сейчас нет на карте", $"{what}: not on the map");
        }
    }

    static string RigText()
    {
        var now = DateTime.UtcNow;
        List<RigEvent> recent;
        lock (Gate) recent = Rigs.Where(r => now - r.At < TimeSpan.FromMinutes(45)).GroupBy(r => r.Which).Select(g => g.Last()).ToList();
        if (recent.Count == 0)
            return now - _connectedAt < TimeSpan.FromMinutes(45)
                ? L("активаций вышек не было с момента подключения ScrapTune", "no oil rig activations since ScrapTune connected")
                : L("активаций вышек не было за последние 45 мин", "no oil rig activations in the last 45 min");
        return string.Join("; ", recent.Select(r =>
        {
            var left = r.At + TimeSpan.FromMinutes(15) - now;
            var rig = English ? (r.Which.StartsWith("Большая") ? "Large oil rig" : "Small oil rig") : r.Which;
            var crate = left > TimeSpan.Zero
                ? L($"ящик откроется через ~{FormatDuration(TimeSpan.FromMinutes(Math.Ceiling(left.TotalMinutes)))}", $"crate unlocks in ~{FormatDuration(TimeSpan.FromMinutes(Math.Ceiling(left.TotalMinutes)), true)}")
                : L("ящик уже открылся", "the crate is unlocked");
            return L($"{rig} ({r.Grid}): активирована {AgoText(now - r.At)} назад, {crate}", $"{rig} ({r.Grid}): activated {AgoText(now - r.At)} ago, {crate}");
        }));
    }

    static async Task<string> WipeTextAsync(RustPlus client)
    {
        var r = await client.GetInfoAsync();
        if (!r.IsSuccess || r.Data?.WipeTime is not { } wipe) return L("не удалось узнать время вайпа", "couldn't get the wipe time");
        var local = wipe.Kind == DateTimeKind.Local ? wipe : wipe.ToLocalTime();
        return L($"вайп был {local:dd.MM.yyyy HH:mm} (UTC{local:zzz}), {AgoText(DateTime.Now - local)} назад", $"wiped {local:yyyy-MM-dd HH:mm} (UTC{local:zzz}), {AgoText(DateTime.Now - local)} ago");
    }

    static async Task<string> ServerTextAsync(RustPlus client)
    {
        var r = await client.GetInfoAsync();
        if (!r.IsSuccess || r.Data is not { } info) return L("не удалось узнать онлайн сервера", "couldn't get the server population");
        var queue = info.QueuedPlayerCount is > 0 and var q ? L($", очередь {q}", $", queue {q}") : L(", очереди нет", ", no queue");
        return L($"онлайн {info.PlayerCount}/{info.MaxPlayerCount}{queue}", $"players {info.PlayerCount}/{info.MaxPlayerCount}{queue}");
    }

    static async Task<string> TimeTextAsync(RustPlus client)
    {
        var r = await client.GetTimeAsync();
        if (!r.IsSuccess || r.Data is not { } t) return L("не удалось узнать время", "couldn't get the time");
        SampleTime(t);
        bool day = IsDay(t);
        var clock = $"{(int)t.Time:00}:{(int)(t.Time % 1 * 60):00}";
        double gameHoursLeft = ((day ? t.Sunset : t.Sunrise) - t.Time + 24) % 24;
        var eta = RealMinutesFor(gameHoursLeft, day) is { } minutes
            ? "≈" + FormatDuration(TimeSpan.FromMinutes(Math.Max(1, Math.Round(minutes))), English)
            : L($"{gameHoursLeft:0.#} игровых ч", $"{gameHoursLeft:0.#} game hours");
        return day
            ? L($"сейчас {clock}, день, до ночи {eta}", $"it is {clock}, day, night in {eta}")
            : L($"сейчас {clock}, ночь, до рассвета {eta}", $"it is {clock}, night, sunrise in {eta}");
    }

    static bool IsDay(RustPlusApi.Data.TimeInfo t) => t.Time >= t.Sunrise && t.Time < t.Sunset;

    /// <summary>Remembers the in-game clock so the real time until night can be measured instead of guessed.</summary>
    static void SampleTime(RustPlusApi.Data.TimeInfo t)
    {
        bool day = IsDay(t);
        lock (Gate)
        {
            // Day and night run at different speeds, so only samples from the current part of the day count.
            if (TimeSamples.Count > 0 && TimeSamples[^1].Day != day) TimeSamples.Clear();
            TimeSamples.Add((DateTime.UtcNow, t.Time, day));
            TimeSamples.RemoveAll(s => DateTime.UtcNow - s.At > TimeSpan.FromMinutes(10));
        }
        OnDayPhase(day);
    }

    static double? RealMinutesFor(double gameHours, bool day)
    {
        lock (Gate)
        {
            if (TimeSamples.Count < 2 || TimeSamples[0].Day != day) return null;
            var (a, b) = (TimeSamples[0], TimeSamples[^1]);
            double realMinutes = (b.At - a.At).TotalMinutes;
            double game = (b.Time - a.Time + 24) % 24;
            if (realMinutes < 0.4 || game <= 0) return null;
            return gameHours / (game / realMinutes);
        }
    }

    /// <summary>Sends a reply in pieces short enough for the game chat.</summary>
    static async Task SendTeamAsync(string reply)
    {
        if (_client is not { } client) return;
        foreach (var part in SplitForChat(reply)) await client.SendTeamMessageAsync(part);
    }

    /// <summary>Prefixes the reply and cuts it at «; », «, » or a space so each piece fits the game chat.</summary>
    public static List<string> SplitForChat(string reply)
    {
        const string prefix = "[ScrapTune] ";
        int limit = ChatChunk - prefix.Length;
        var parts = new List<string>();
        var rest = reply.Trim();
        while (rest.Length > limit)
        {
            // Prefer list separators so «Свет: вкл» stays in one piece; a plain space only when no separator is near.
            int cut = Math.Max(rest.LastIndexOf("; ", limit, StringComparison.Ordinal), rest.LastIndexOf(", ", limit, StringComparison.Ordinal));
            if (cut < limit / 2) cut = Math.Max(cut, rest.LastIndexOf(' ', limit));
            if (cut <= 0) cut = limit;
            parts.Add(rest[..cut].TrimEnd(';', ',', ' '));
            rest = rest[cut..].TrimStart(';', ',', ' ');
        }
        if (rest.Length > 0) parts.Add(rest);
        return parts.Select(p => prefix + p).ToList();
    }
}
