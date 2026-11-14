using RustPlusApi;
using RustPlusContracts;

namespace ScrapTune.Core;

public enum BotRole { Everyone, Moderator, Admin, Owner }

public sealed class Reminder
{
    public Guid ServerId { get; set; }
    public string Text { get; set; } = "";
    public DateTime DueUtc { get; set; }
    public string By { get; set; } = "";
}

public sealed record BotCommand(string Name, BotRole Role, string Ru, string En, string Usage = "");

/// <summary>The team chat bot: the fixed command set, who may use what, the call sign, the reply language and reminders.</summary>
public static partial class RustPlusService
{
    public static readonly char[] Prefixes = { '!', '.', '?', '#', '$' };

    public static readonly IReadOnlyList<BotCommand> BotCommands = new BotCommand[]
    {
        new("help", BotRole.Everyone, "Список доступных команд бота.", "List of the bot's commands.", "[команда]"),
        new("prefix", BotRole.Owner, "Сменить знак вызова команд: ! . ? # $", "Change the command sign: ! . ? # $", "<знак>"),
        new("lang", BotRole.Owner, "Язык ответов бота и уведомлений в чат: ru или en.", "Language of replies and chat notifications: ru or en.", "ru|en"),
        new("mute", BotRole.Moderator, "Отключить автоматические уведомления в командном чате.", "Turn off automatic notifications in team chat."),
        new("unmute", BotRole.Moderator, "Снова включить автоматические уведомления в командном чате.", "Turn automatic team chat notifications back on."),
        new("pop", BotRole.Everyone, "Онлайн сервера: сколько игроков и сколько в очереди.", "Server population: players and queue."),
        new("time", BotRole.Everyone, "Текущее игровое время и фаза суток (день/ночь).", "In-game time and day/night phase."),
        new("wipe", BotRole.Everyone, "Дата и время последнего вайпа сервера.", "Date and time of the last server wipe."),
        new("seed", BotRole.Everyone, "Сид и размер карты + ссылка на rustmaps.", "Map seed and size with a rustmaps link."),
        new("online", BotRole.Everyone, "Список тиммейтов, которые сейчас в сети.", "Teammates who are online now."),
        new("alive", BotRole.Everyone, "Кто из команды жив, а кто мёртв.", "Who in the team is alive and who is dead."),
        new("steamid", BotRole.Everyone, "Ваш Steam ID; с ником — Steam ID тиммейта.", "Your Steam ID; with a name, a teammate's.", "[ник]"),
        new("prox", BotRole.Everyone, "Расстояние и направление до тиммейтов.", "Distance and direction to teammates."),
        new("afk", BotRole.Everyone, "Кто из команды в сети, но давно не двигается.", "Teammates online but not moving for a while."),
        new("leader", BotRole.Owner, "Передать лидерство в команде указанному игроку.", "Give team leadership to a player.", "<ник>"),
        new("takeleader", BotRole.Admin, "Забрать лидерство в команде себе, если лидер разрешил.", "Take team leadership yourself."),
        new("timer", BotRole.Everyone, "Поставить/посмотреть таймеры-напоминания.", "Set or list reminder timers.", "[время текст | del N]"),
        new("devices", BotRole.Everyone, "Список привязанных умных устройств и их состояние.", "Paired smart devices and their state."),
        new("toggle", BotRole.Everyone, "Переключить устройство по его имени (!<имя устройства>).", "Toggle a device by name (!<device name>).", "<имя>"),
        new("on", BotRole.Everyone, "Включить устройство по его имени или команде.", "Turn on a device or a command's devices.", "<имя>"),
        new("off", BotRole.Everyone, "Выключить устройство по его имени или команде.", "Turn off a device or a command's devices.", "<имя>"),
        new("remove", BotRole.Admin, "Удалить привязанное устройство по entity_id.", "Remove a paired device by entity_id.", "<entity_id>"),
        new("pair", BotRole.Admin, "Подключить новое устройство после Pair в игре.", "Show devices just paired in game."),
        new("rename", BotRole.Admin, "Переименовать устройство по entity_id.", "Rename a device by entity_id.", "<entity_id> <имя>"),
        new("events", BotRole.Everyone, "Что сейчас на карте: карго, вертолёт, чинук, вышки, обломки.", "What is on the map now: cargo, heli, chinook, rigs, wrecks."),
        new("craft", BotRole.Everyone, "Стоимость и время крафта предмета.", "Craft cost and time of an item.", "<предмет>"),
        new("recycle", BotRole.Everyone, "Что выходит из предмета при переработке.", "What an item gives when recycled.", "<предмет>"),
        new("item", BotRole.Everyone, "Информация о предмете по его названию.", "Information about an item by name.", "<предмет>"),
        new("decay", BotRole.Everyone, "За сколько гниёт постройка или предмет на базе.", "How long a building block or deployable takes to decay.", "<что>"),
        new("spy", BotRole.Everyone, "Следить за игроком по SteamID64 или ссылке на профиль.", "Track a player by SteamID64 or profile link.", "<id|ссылка>"),
        new("spydel", BotRole.Everyone, "Убрать игрока из отслеживаемых по номеру или нику.", "Stop tracking a player by number or name.", "<№|ник>"),
        new("spylist", BotRole.Everyone, "Список отслеживаемых игроков и где они сейчас.", "Tracked players and where they are now."),
        new("enemies", BotRole.Everyone, "Отслеживаемые игроки: кто онлайн и когда видели остальных.", "Tracked players: who is online, when others were seen."),
        new("spygroupadd", BotRole.Everyone, "Добавить игрока в группу отслеживаемых; группа создаётся сама.", "Add a player to a tracking group (created on the fly).", "<группа> <№|ник|id>"),
        new("spygroupdel", BotRole.Everyone, "Удалить группу или убрать из неё игрока.", "Delete a group or remove a player from it.", "<группа> [№|ник]"),
        new("spygrouplist", BotRole.Everyone, "Группы отслеживаемых или игроки выбранной группы.", "Tracking groups, or the players of one group.", "[группа]"),
        new("find", BotRole.Everyone, "Найти игрока по SteamID64, ссылке на профиль или нику среди отслеживаемых и команды.", "Find a player by SteamID64, profile link, or name among tracked players and the team.", "<ник|id|ссылка>"),
        new("findid", BotRole.Everyone, "Карточка игрока по его SteamID64.", "Player card by SteamID64.", "<SteamID64>"),
        new("cfind", BotRole.Everyone, "Подробнее об игроке из списка !find по номеру.", "More about a player from the last !find list.", "<№>"),
        new("cspy", BotRole.Everyone, "Следить за игроком из последнего поиска !find.", "Track a player from the last !find.", "<№>"),
    };

    /// <summary>Russian words people already use → the command they mean.</summary>
    static readonly Dictionary<string, string> BotAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["помощь"] = "help", ["команды"] = "help", ["commands"] = "help", ["онлайн"] = "online", ["список"] = "devices", ["list"] = "devices", ["устройства"] = "devices",
        ["сервер"] = "pop", ["очередь"] = "pop", ["server"] = "pop", ["queue"] = "pop", ["время"] = "time", ["вайп"] = "wipe", ["сид"] = "seed",
        ["вкл"] = "on", ["выкл"] = "off", ["живые"] = "alive", ["афк"] = "afk", ["таймер"] = "timer", ["события"] = "events", ["ивенты"] = "events",
        ["крафт"] = "craft", ["переработка"] = "recycle", ["предмет"] = "item", ["гниение"] = "decay", ["лидер"] = "leader",
    };

    static readonly Dictionary<ulong, (float X, float Y, DateTime MovedUtc)> LastMoved = new();
    static ulong _leaderId;
    static List<(string SteamId, string Name)> _lastFind = new();

    public static bool English => Data.Lang == "en";
    static string L(string ru, string en) => English ? en : ru;

    static readonly (string Ru, string En)[] UsageWords =
    {
        ("команда", "command"), ("знак", "sign"), ("ник", "name"), ("время", "time"), ("текст", "text"), ("имя", "name"),
        ("предмет", "item"), ("что", "what"), ("ссылка", "link"), ("группа", "group"), ("№", "#"),
    };

    /// <summary>The argument hint of a bot command ("&lt;предмет&gt;") in the chat language.</summary>
    static string UsageText(string usage) => !English ? usage : UsageWords.Aggregate(usage, (s, w) => s.Replace(w.Ru, w.En));

    public static BotRole RoleOf(ulong steamId) =>
        steamId == MyId ? BotRole.Owner
        : Data.Roles.TryGetValue(steamId, out var role) ? role
        : BotRole.Everyone;

    public static void SetRole(ulong steamId, BotRole role)
    {
        lock (Gate)
        {
            if (role is BotRole.Moderator or BotRole.Admin) Data.Roles[steamId] = role;
            else Data.Roles.Remove(steamId);
        }
        Save();
    }

    static string RoleName(BotRole role) => role switch
    {
        BotRole.Owner => L("владельца", "the owner"), BotRole.Admin => L("админа", "an admin"), BotRole.Moderator => L("модератора", "a moderator"), _ => "",
    };

    static void TrackMovement(IEnumerable<TeamMemberState> team, ulong leader)
    {
        _leaderId = leader;
        lock (Gate)
        {
            foreach (var m in team)
            {
                if (!LastMoved.TryGetValue(m.SteamId, out var last) || Distance(last.X, last.Y, m.X, m.Y) > 2 || !m.Online)
                    LastMoved[m.SteamId] = (m.X, m.Y, DateTime.UtcNow);
            }
        }
    }

    /// <summary>The fixed bot commands. Null when the word isn't one of them (custom commands and device names come next).</summary>
    static async Task<(bool Handled, string? Reply)> RunBotAsync(RustPlus client, ulong authorId, string? author, string verb, string arg)
    {
        if (BotAliases.TryGetValue(verb, out var mapped)) verb = mapped;
        var command = BotCommands.FirstOrDefault(c => c.Name == verb);
        if (command == null) return (false, null);
        if (RoleOf(authorId) < command.Role)
            return (true, L($"!{verb} — только для {RoleName(command.Role)}", $"!{verb} is only for {RoleName(command.Role)}"));

        var p = Data.Prefix;
        switch (verb)
        {
            case "help": return (true, HelpReply(arg));
            case "prefix":
                if (arg.Length != 1 || !Prefixes.Contains(arg[0])) return (true, L("знак один из: ! . ? # $", "the sign is one of: ! . ? # $"));
                Data.Prefix = arg;
                Save();
                return (true, L($"знак команд теперь «{arg}», например {arg}help", $"commands now start with \"{arg}\", e.g. {arg}help"));
            case "lang":
                var lang = arg.Trim().ToLowerInvariant();
                if (lang is not ("ru" or "en")) return (true, L($"язык: {Data.Lang}. Сменить: {p}lang ru или {p}lang en", $"language: {Data.Lang}. Change: {p}lang ru or {p}lang en"));
                Data.Lang = lang;
                Save();
                return (true, L("язык ответов: русский", "reply language: English"));
            case "mute":
                Data.ChatMuted = true;
                Save();
                return (true, L($"уведомления в чат выключены. Вернуть: {p}unmute", $"chat notifications are off. Turn on: {p}unmute"));
            case "unmute":
                Data.ChatMuted = false;
                Save();
                return (true, L("уведомления в чат включены", "chat notifications are on"));
            case "pop": return (true, await ServerTextAsync(client));
            case "time": return (true, await TimeTextAsync(client));
            case "wipe": return (true, await WipeTextAsync(client));
            case "seed": return (true, await SeedTextAsync(client));
            case "online":
                var online = Team.Where(t => t.Online).Select(t => t.Name).ToList();
                return (true, online.Count == 0 ? L("в сети никого", "nobody is online") : L($"в сети ({online.Count}): ", $"online ({online.Count}): ") + string.Join(", ", online));
            case "alive":
                var alive = Team.Where(t => t.Alive).Select(t => t.Name).ToList();
                var dead = Team.Where(t => !t.Alive).Select(t => t.Name).ToList();
                return (true, L("живы: ", "alive: ") + (alive.Count > 0 ? string.Join(", ", alive) : "—") + L("; мертвы: ", "; dead: ") + (dead.Count > 0 ? string.Join(", ", dead) : "—"));
            case "steamid":
                if (arg.Length == 0) return (true, $"{author}: {authorId}");
                return (true, FindMember(arg) is { } who ? $"{who.Name}: {who.SteamId}" : L($"в команде нет «{arg}»", $"no \"{arg}\" in the team"));
            case "prox": return (true, ProxReply(authorId));
            case "afk": return (true, AfkReply());
            case "leader":
                if (FindMember(arg) is not { } next) return (true, L($"кому? {p}leader <ник тиммейта>", $"to whom? {p}leader <teammate name>"));
                return (true, await PromoteAsync(client, next));
            case "takeleader":
                if (Team.FirstOrDefault(t => t.SteamId == authorId) is not { } self) return (true, L("вас нет в команде", "you are not in the team"));
                return (true, await PromoteAsync(client, self));
            case "timer": return (true, TimerReply(arg, author ?? ""));
            case "devices": return (true, DevicesReply());
            case "toggle":
                if (FindCommand(arg) is { Action: not CommandAction.Text } toggleGroup)
                {
                    if (!Allowed(toggleGroup, authorId)) return (true, Denied(toggleGroup));
                    bool anyOn = SwitchesOf(toggleGroup.ServerId).Any(d => toggleGroup.Devices.Contains(d.EntityId) && d.IsOn == true);
                    return (true, await SetGroupAsync(toggleGroup, !anyOn, null));
                }
                return (true, FindSwitch(arg) is { } sw ? await SetOneAsync(sw, sw.IsOn != true) : L($"нет устройства «{arg}». Список: {p}devices", $"no device \"{arg}\". List: {p}devices"));
            case "on" or "off":
                bool on = verb == "on";
                if (FindCommand(arg) is { Action: not CommandAction.Text } group)
                    return (true, Allowed(group, authorId) ? await SetGroupAsync(group, on, null) : Denied(group));
                return (true, FindSwitch(arg) is { } device ? await SetOneAsync(device, on) : L($"нет устройства «{arg}». Список: {p}devices", $"no device \"{arg}\". List: {p}devices"));
            case "remove":
                if (FindDevice(arg) is not { } gone) return (true, L($"нет устройства с id «{arg}». Список с id: {p}devices", $"no device with id \"{arg}\". List with ids: {p}devices"));
                lock (Gate) Data.Devices.Remove(gone);
                Save();
                return (true, L($"устройство «{gone.Name}» ({gone.EntityId}) удалено", $"device \"{gone.Name}\" ({gone.EntityId}) removed"));
            case "pair":
                var fresh = Data.Devices.Where(d => d.ServerId == _clientServer && d.PairedUtc > DateTime.UtcNow.AddMinutes(-15)).ToList();
                return (true, fresh.Count > 0
                    ? L("привязаны: ", "paired: ") + string.Join("; ", fresh.Select(d => $"{d.Name} (id {d.EntityId}, {d.Kind})"))
                    : L("новых устройств нет. В игре посмотрите на устройство, удерживайте E → Pair — оно появится само", "no new devices. In game look at a device, hold E → Pair, and it shows up by itself"));
            case "rename":
                var parts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length < 2 || FindDevice(parts[0]) is not { } renamed) return (true, L($"так: {p}rename <entity_id> <новое имя>", $"usage: {p}rename <entity_id> <new name>"));
                var old = renamed.Name;
                renamed.Name = parts[1];
                Save();
                return (true, L($"«{old}» теперь «{renamed.Name}»", $"\"{old}\" is now \"{renamed.Name}\""));
            case "events": return (true, RemovedChatText());
            case "craft" or "recycle" or "item" or "decay": return (true, await GameDataReplyAsync(verb, arg));
            case "spy" or "spydel" or "spylist" or "enemies" or "spygroupadd" or "spygroupdel" or "spygrouplist" or "find" or "findid" or "cfind" or "cspy":
                return (true, await SpyReplyAsync(verb, arg));
        }
        return (false, null);
    }

    static string HelpReply(string arg)
    {
        var p = Data.Prefix;
        arg = arg.TrimStart(Prefixes).ToLowerInvariant();
        if (BotAliases.TryGetValue(arg, out var mapped)) arg = mapped;
        if (BotCommands.FirstOrDefault(c => c.Name == arg) is { } one)
            return $"{p}{one.Name}{(one.Usage.Length > 0 ? " " + UsageText(one.Usage) : "")} — {(English ? one.En : one.Ru)}";
        string Names(BotRole role) => string.Join(" ", BotCommands.Where(c => c.Role == role).Select(c => p + c.Name));
        var own = CommandsFor(_clientServer).Select(c => p + c.Name).ToList();
        return L($"Команды: {Names(BotRole.Everyone)} {p}cargo {p}heli {p}rig {p}upkeep {p}shop; модератор: {Names(BotRole.Moderator)}; админ: {Names(BotRole.Admin)}; владелец: {Names(BotRole.Owner)}",
                 $"Commands: {Names(BotRole.Everyone)} {p}cargo {p}heli {p}rig {p}upkeep {p}shop; moderator: {Names(BotRole.Moderator)}; admin: {Names(BotRole.Admin)}; owner: {Names(BotRole.Owner)}")
            + (own.Count > 0 ? L("; свои: ", "; custom: ") + string.Join(" ", own) : "")
            + L($". Подробнее: {p}help <команда>", $". Details: {p}help <command>");
    }

    static TeamMemberState? FindMember(string name)
    {
        name = name.Trim();
        if (name.Length == 0) return null;
        var team = Team;
        return team.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? team.FirstOrDefault(t => t.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
            ?? team.FirstOrDefault(t => t.SteamId.ToString() == name);
    }

    static PairedDevice? FindDevice(string idOrName)
    {
        idOrName = idOrName.Trim();
        var devices = Data.Devices.Where(d => d.ServerId == _clientServer).ToList();
        return (uint.TryParse(idOrName, out var id) ? devices.FirstOrDefault(d => d.EntityId == id) : null)
            ?? devices.FirstOrDefault(d => d.Name.Equals(idOrName, StringComparison.OrdinalIgnoreCase));
    }

    static string Compass(double dx, double dy)
    {
        // World Y grows to the north, X to the east.
        double angle = (Math.Atan2(dx, dy) * 180 / Math.PI + 360) % 360;
        string[] ru = { "С", "СВ", "В", "ЮВ", "Ю", "ЮЗ", "З", "СЗ" }, en = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
        int i = (int)Math.Round(angle / 45) % 8;
        return English ? en[i] : ru[i];
    }

    static string ProxReply(ulong authorId)
    {
        var team = Team;
        if (team.FirstOrDefault(t => t.SteamId == authorId) is not { } me) return L("вас нет в команде", "you are not in the team");
        var others = team.Where(t => t.SteamId != authorId && t.Online).ToList();
        if (others.Count == 0) return L("других тиммейтов в сети нет", "no other teammates online");
        return string.Join("; ", others.OrderBy(t => Distance(me.X, me.Y, t.X, t.Y)).Select(t =>
        {
            double d = Distance(me.X, me.Y, t.X, t.Y);
            return $"{t.Name}: {d:0} {L("м", "m")} {Compass(t.X - me.X, t.Y - me.Y)} ({t.Grid})";
        }));
    }

    static string AfkReply()
    {
        var now = DateTime.UtcNow;
        List<string> idle;
        lock (Gate)
            idle = Team.Where(t => t.Online && LastMoved.TryGetValue(t.SteamId, out var m) && now - m.MovedUtc > TimeSpan.FromMinutes(5))
                .Select(t => $"{t.Name} {FormatDuration(now - LastMoved[t.SteamId].MovedUtc, English)}").ToList();
        return idle.Count == 0 ? L("никто не стоит на месте дольше 5 минут", "nobody has been still for over 5 minutes") : "AFK: " + string.Join(", ", idle);
    }

    static async Task<string> PromoteAsync(RustPlus client, TeamMemberState member)
    {
        if (_leaderId != 0 && _leaderId != MyId)
            return L("передать лидерство может только лидер команды, а сейчас это не владелец ScrapTune", "only the team leader can pass leadership, and that isn't the ScrapTune owner now");
        var r = await client.SendRequestAsync(new AppRequest { PromoteToLeader = new AppPromoteToLeader { SteamId = member.SteamId } });
        return r.Response?.Error is { } error
            ? L($"не получилось: {error.Error}", $"failed: {error.Error}")
            : L($"лидер команды теперь {member.Name}", $"{member.Name} is now the team leader");
    }

    static string DevicesReply()
    {
        var devices = Data.Devices.Where(d => d.ServerId == _clientServer).ToList();
        if (devices.Count == 0) return L("привязанных устройств нет", "no paired devices");
        return string.Join("; ", devices.Select(d => d.Type switch
        {
            1 => $"{d.Name} [{d.EntityId}]: {(d.IsOn == true ? L("вкл", "on") : L("выкл", "off"))}",
            2 => $"{d.Name} [{d.EntityId}]: {L("сигнализация", "alarm")}{(d.IsOn == true ? L(", сработала", ", triggered") : "")}",
            _ => $"{d.Name} [{d.EntityId}]: {(d.IsCupboard ? UpkeepText(d) : L("хранилище", "storage"))}",
        }));
    }

    /// <summary>Chat reply for commands whose data Facepunch removed from Rust+ (6 August 2026).</summary>
    static string RemovedChatText() => L("Facepunch с 6 августа 2026 не передаёт в Rust+ магазины, карго, вертолёт и вышки", "Since 6 Aug 2026 Facepunch no longer sends shops, cargo, heli or rigs to Rust+");

    static string EventsReply()
    {
        var now = DateTime.UtcNow;
        var parts = new List<string> { MapText(L("карго", "cargo"), Cargo, _cargoGone, L("уплыло", "left")), MapText(L("вертолёт", "heli"), Heli, _heliGone, L("улетел или сбит", "left or shot down")) };
        var points = Points;
        var chinooks = points.Where(x => x.Type == AppMarkerType.Ch47).Select(x => Grid(x.X, x.Y)).ToList();
        if (chinooks.Count > 0) parts.Add(L("чинук: ", "chinook: ") + string.Join(", ", chinooks));
        var wrecks = points.Where(x => x.Type == AppMarkerType.Explosion).Select(x => Grid(x.X, x.Y)).ToList();
        if (wrecks.Count > 0) parts.Add(L("обломки: ", "wrecks: ") + string.Join(", ", wrecks));
        var crates = points.Where(x => x.Type == AppMarkerType.Crate).Select(x => Grid(x.X, x.Y)).ToList();
        if (crates.Count > 0) parts.Add(L("ящики: ", "crates: ") + string.Join(", ", crates));
        List<RigEvent> rigs;
        lock (Gate) rigs = Rigs.Where(r => now - r.At < TimeSpan.FromMinutes(30)).ToList();
        if (rigs.Count > 0) parts.Add(RigText());
        return string.Join("; ", parts);
    }

    static async Task<string> SeedTextAsync(RustPlus client)
    {
        var r = await client.GetInfoAsync();
        if (!r.IsSuccess || r.Data is not { } info || info.Seed is not { } seed) return L("не удалось узнать сид", "couldn't get the seed");
        return L($"сид {seed}, размер {info.MapSize} · https://rustmaps.com/map/{info.MapSize}_{seed}", $"seed {seed}, size {info.MapSize} · https://rustmaps.com/map/{info.MapSize}_{seed}");
    }

    // ---- reminders ----------------------------------------------------------------------------------

    static string TimerReply(string arg, string author)
    {
        var p = Data.Prefix;
        var mine = Data.Reminders.Where(r => r.ServerId == _clientServer).OrderBy(r => r.DueUtc).ToList();
        if (arg.Length == 0)
            return mine.Count == 0
                ? L($"таймеров нет. Поставить: {p}timer 15 печки (минуты; можно 2ч, 30с)", $"no timers. Set one: {p}timer 15 furnaces (minutes; 2h and 30s work too)")
                : string.Join("; ", mine.Select((r, i) => $"{i + 1}) {r.Text} — {L("через", "in")} {FormatDuration(r.DueUtc > DateTime.UtcNow ? r.DueUtc - DateTime.UtcNow : TimeSpan.Zero, English)}"));

        var parts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts[0].ToLowerInvariant() is "del" or "remove" or "удалить" or "стоп")
        {
            if (parts.Length < 2 || !int.TryParse(parts[1], out var n) || n < 1 || n > mine.Count) return L($"какой? {p}timer del <номер из списка>", $"which one? {p}timer del <number from the list>");
            lock (Gate) Data.Reminders.Remove(mine[n - 1]);
            Save();
            return L($"таймер «{mine[n - 1].Text}» удалён", $"timer \"{mine[n - 1].Text}\" removed");
        }
        if (ParseDuration(parts[0]) is not { } wait) return L($"не понял время «{parts[0]}». Пример: {p}timer 15 печки", $"can't read the time \"{parts[0]}\". Example: {p}timer 15 furnaces");
        if (mine.Count >= 20) return L("уже 20 таймеров, удалите лишние", "20 timers already, remove some");
        var text = parts.Length > 1 ? parts[1] : L("таймер", "timer");
        lock (Gate) Data.Reminders.Add(new Reminder { ServerId = _clientServer, Text = text, DueUtc = DateTime.UtcNow + wait, By = author });
        Save();
        _ = Task.Delay(wait + TimeSpan.FromSeconds(1)).ContinueWith(_ => ProcessRemindersAsync());
        return L($"напомню через {FormatDuration(wait, false)}: {text}", $"will remind in {FormatDuration(wait, true)}: {text}");
    }

    static async Task ProcessRemindersAsync()
    {
        if (_client == null || !ServerConnected) return;
        List<Reminder> due;
        lock (Gate)
        {
            due = Data.Reminders.Where(r => r.ServerId == _clientServer && r.DueUtc <= DateTime.UtcNow).ToList();
            foreach (var r in due) Data.Reminders.Remove(r);
        }
        if (due.Count == 0) return;
        Save();
        foreach (var r in due)
        {
            await SendTeamAsync(L($"Напоминание: {r.Text}", $"Reminder: {r.Text}") + (r.By.Length > 0 ? $" ({r.By})" : ""));
            Journal(Loc.T($"Напоминание: {r.Text}", $"Reminder: {r.Text}"), false);
            Tray.Notify(Loc.T("Rust+ · напоминание", "Rust+ · reminder"), r.Text);
        }
    }

    // ---- item data ----------------------------------------------------------------------------------

    static async Task<string> GameDataReplyAsync(string verb, string arg)
    {
        var p = Data.Prefix;
        if (arg.Length == 0) return L($"что именно? Пример: {p}{verb} калаш", $"which one? Example: {p}{verb} ak");
        await RustItems.EnsureLoadedAsync();
        await RustGameData.EnsureLoadedAsync();
        if (verb == "decay")
            return RustGameData.Decay(arg, English) ?? L($"не знаю, как гниёт «{arg}». Примеры: {p}decay камень, {p}decay metal wall", $"no decay data for \"{arg}\". Examples: {p}decay stone, {p}decay metal wall");

        var ids = RustItems.Find(arg);
        if (ids.Count == 0) return L($"не знаю предмет «{arg}»", $"unknown item \"{arg}\"");
        if (verb == "item")
        {
            var (name, shortName, description) = RustItems.Info(ids[0]);
            var more = ids.Count > 1 ? L($" · ещё подходит: {string.Join(", ", ids.Skip(1).Take(4).Select(RustItems.Name))}", $" · also: {string.Join(", ", ids.Skip(1).Take(4).Select(RustItems.Name))}") : "";
            return $"{name} ({shortName}, id {ids[0]})" + (description.Length > 0 ? $": {(description.Length > 150 ? description[..150] + "…" : description)}" : "") + more;
        }
        foreach (var id in ids.Take(8))
            if ((verb == "craft" ? RustGameData.Craft(id, English) : RustGameData.Recycle(id, English)) is { } text) return text;
        return verb == "craft"
            ? L($"«{RustItems.Name(ids[0])}» не крафтится", $"\"{RustItems.Name(ids[0])}\" can't be crafted")
            : L($"«{RustItems.Name(ids[0])}» не перерабатывается", $"\"{RustItems.Name(ids[0])}\" can't be recycled");
    }

    // ---- tracking from chat -------------------------------------------------------------------------

    static string Whereabouts(TrackedPlayer t) =>
        t.InRust == true && !string.IsNullOrEmpty(t.ServerName) ? L($"на сервере {t.ServerName}", $"on {t.ServerName}")
        : t.InRust == true ? L("в Rust", "in Rust")
        : t.PersonaState > 0 ? L("в Steam, не в Rust", "in Steam, not in Rust")
        : t.LastLogoff is { } seen ? L($"не в сети, был {RustServer.Ago(DateTime.Now - seen)} назад", $"offline, seen {FormatDuration(DateTime.Now - seen, true)} ago")
        : L("не в сети", "offline");

    static TrackedPlayer? PickTracked(string numberOrName, List<TrackedPlayer> list)
    {
        numberOrName = numberOrName.Trim();
        if (int.TryParse(numberOrName, out var n) && n >= 1 && n <= list.Count) return list[n - 1];
        return list.FirstOrDefault(t => t.Name.Equals(numberOrName, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(t => t.Name.Contains(numberOrName, StringComparison.OrdinalIgnoreCase))
            ?? list.FirstOrDefault(t => t.SteamId == numberOrName);
    }

    static async Task<(string SteamId, string Name)?> ResolvePlayerAsync(string input)
    {
        if (Settings.Current.SteamApiKey is not { } key) return null;
        var api = new SteamApi(key);
        if (await api.ResolveAsync(input) is not { } id) return null;
        var profile = await api.LoadAsync(id);
        return (id, profile.Name);
    }

    static async Task<string> SpyReplyAsync(string verb, string arg)
    {
        var p = Data.Prefix;
        var tracked = PlayerTracker.Data.Players.ToList();
        string NoKey() => L("нужен ключ Steam API в ScrapTune (раздел «Статистика»)", "a Steam API key is needed in ScrapTune (Statistics page)");
        string Numbered(IEnumerable<TrackedPlayer> players) => string.Join("; ", players.Select(t => $"{tracked.IndexOf(t) + 1}) {t.Name} — {Whereabouts(t)}"));

        switch (verb)
        {
            case "spylist":
                return tracked.Count == 0 ? L($"никого не отслеживаем. Добавить: {p}spy <SteamID64 или ссылка>", $"nobody is tracked. Add: {p}spy <SteamID64 or link>") : Numbered(tracked);
            case "enemies":
                if (tracked.Count == 0) return L("никого не отслеживаем", "nobody is tracked");
                var on = tracked.Where(t => t.InRust == true).ToList();
                var off = tracked.Where(t => t.InRust != true).ToList();
                return L($"в Rust ({on.Count}): ", $"in Rust ({on.Count}): ") + (on.Count > 0 ? Numbered(on) : "—")
                    + (off.Count > 0 ? L("; остальные: ", "; others: ") + Numbered(off) : "");
            case "spy" or "cspy":
                {
                    (string SteamId, string Name)? player;
                    if (verb == "cspy")
                    {
                        if (!int.TryParse(arg, out var n) || n < 1 || n > _lastFind.Count) return L($"сначала {p}find, потом {p}cspy <номер>", $"first {p}find, then {p}cspy <number>");
                        player = _lastFind[n - 1];
                    }
                    else
                    {
                        if (arg.Length == 0) return L($"кого? {p}spy <SteamID64 или ссылка на профиль>", $"who? {p}spy <SteamID64 or profile link>");
                        if (Settings.Current.SteamApiKey == null) return NoKey();
                        player = await ResolvePlayerAsync(arg);
                        if (player == null) return L("профиль не найден: нужен SteamID64 или ссылка на профиль Steam", "profile not found: a SteamID64 or Steam profile link is needed");
                    }
                    if (tracked.Any(t => t.SteamId == player.Value.SteamId)) return L($"{player.Value.Name} уже отслеживается", $"{player.Value.Name} is already tracked");
                    PlayerTracker.Add(new[] { player.Value }, "");
                    _ = PlayerTracker.PollAsync(CancellationToken.None);
                    return L($"слежу за {player.Value.Name}", $"now tracking {player.Value.Name}");
                }
            case "spydel":
                if (PickTracked(arg, tracked) is not { } gone) return L($"кого убрать? {p}spydel <номер из {p}spylist или ник>", $"who? {p}spydel <number from {p}spylist or name>");
                PlayerTracker.Remove(gone.SteamId);
                return L($"{gone.Name} больше не отслеживается", $"{gone.Name} is no longer tracked");
            case "spygroupadd":
                {
                    var parts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (parts.Length < 2) return L($"так: {p}spygroupadd <группа> <номер, ник или SteamID64>", $"usage: {p}spygroupadd <group> <number, name or SteamID64>");
                    var target = PickTracked(parts[1], tracked);
                    if (target == null)
                    {
                        if (Settings.Current.SteamApiKey == null) return NoKey();
                        if (await ResolvePlayerAsync(parts[1]) is not { } found) return L($"не нашёл игрока «{parts[1]}»", $"player \"{parts[1]}\" not found");
                        PlayerTracker.Add(new[] { found }, parts[0]);
                        _ = PlayerTracker.PollAsync(CancellationToken.None);
                        return L($"{found.Name} добавлен в слежку, группа «{parts[0]}»", $"{found.Name} is tracked now, group \"{parts[0]}\"");
                    }
                    target.Group = parts[0];
                    PlayerTracker.Save();
                    return L($"{target.Name} теперь в группе «{parts[0]}»", $"{target.Name} is now in group \"{parts[0]}\"");
                }
            case "spygroupdel":
                {
                    var parts = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (parts.Length == 0) return L($"так: {p}spygroupdel <группа> [номер или ник]", $"usage: {p}spygroupdel <group> [number or name]");
                    var members = tracked.Where(t => t.Group.Equals(parts[0], StringComparison.OrdinalIgnoreCase)).ToList();
                    if (members.Count == 0) return L($"группы «{parts[0]}» нет", $"no group \"{parts[0]}\"");
                    if (parts.Length == 2)
                    {
                        var one = PickTracked(parts[1], members);
                        if (one == null && PickTracked(parts[1], tracked) is { } other && members.Contains(other)) one = other;
                        if (one == null) return L($"в группе «{parts[0]}» нет «{parts[1]}»", $"no \"{parts[1]}\" in group \"{parts[0]}\"");
                        one.Group = "";
                        PlayerTracker.Save();
                        return L($"{one.Name} убран из группы «{parts[0]}»", $"{one.Name} removed from group \"{parts[0]}\"");
                    }
                    foreach (var m in members) m.Group = "";
                    PlayerTracker.Save();
                    return L($"группа «{parts[0]}» удалена, игроки остались в слежке ({members.Count})", $"group \"{parts[0]}\" deleted, its {members.Count} players stay tracked");
                }
            case "spygrouplist":
                {
                    if (arg.Length > 0)
                    {
                        var members = tracked.Where(t => t.Group.Equals(arg.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
                        return members.Count == 0 ? L($"группы «{arg}» нет", $"no group \"{arg}\"") : $"{arg}: " + Numbered(members);
                    }
                    var groups = tracked.Where(t => t.Group.Length > 0).GroupBy(t => t.Group).Select(g => $"{g.Key} ({g.Count()})").ToList();
                    return groups.Count == 0 ? L($"групп нет. Создать: {p}spygroupadd <группа> <игрок>", $"no groups. Create: {p}spygroupadd <group> <player>") : string.Join(", ", groups);
                }
            case "find" or "findid":
                {
                    if (arg.Length == 0) return L($"кого? {p}find <SteamID64, ссылка или ник>", $"who? {p}find <SteamID64, link or name>");
                    var hits = new List<(string SteamId, string Name)>();
                    hits.AddRange(tracked.Where(t => t.Name.Contains(arg, StringComparison.OrdinalIgnoreCase)).Select(t => (t.SteamId, t.Name)));
                    hits.AddRange(Team.Where(t => t.Name.Contains(arg, StringComparison.OrdinalIgnoreCase)).Select(t => (t.SteamId.ToString(), t.Name)));
                    if (hits.Count == 0 || verb == "findid")
                    {
                        if (Settings.Current.SteamApiKey == null) return NoKey();
                        if (await ResolvePlayerAsync(arg) is { } found) hits.Insert(0, found);
                    }
                    _lastFind = hits.DistinctBy(h => h.SteamId).Take(8).ToList();
                    if (_lastFind.Count == 0)
                        return L("не найден. По нику ищу только среди отслеживаемых и тиммейтов; любого игрока — по SteamID64 или ссылке на профиль (поиск BattleMetrics стал платным)",
                                 "not found. Names are searched among tracked players and teammates only; any player works by SteamID64 or profile link (BattleMetrics search became paid)");
                    if (verb == "findid") return await CardAsync(_lastFind[0].SteamId);
                    return string.Join("; ", _lastFind.Select((h, i) => $"{i + 1}) {h.Name} — {h.SteamId}")) + L($". Подробнее: {p}cfind <№>, следить: {p}cspy <№>", $". Details: {p}cfind <#>, track: {p}cspy <#>");
                }
            case "cfind":
                if (!int.TryParse(arg, out var number) || number < 1 || number > _lastFind.Count) return L($"сначала {p}find, потом {p}cfind <номер>", $"first {p}find, then {p}cfind <number>");
                return await CardAsync(_lastFind[number - 1].SteamId);
        }
        return "";
    }

    /// <summary>One line about a player from Steam: hours, K/D, accuracy, bans and the risk score.</summary>
    static async Task<string> CardAsync(string steamId)
    {
        if (Settings.Current.SteamApiKey is not { } key) return L("нужен ключ Steam API в ScrapTune", "a Steam API key is needed in ScrapTune");
        var p = await new SteamApi(key).LoadAsync(steamId);
        var risk = PlayerAnalysis.Risk(p);
        var parts = new List<string> { $"{p.Name} ({steamId})" };
        if (!p.IsPublic) parts.Add(L("профиль закрыт", "private profile"));
        if (p.RustHours is { } hours) parts.Add(L($"Rust {hours:0} ч", $"Rust {hours:0} h"));
        if (p.Stats.Count > 0)
        {
            double deaths = PlayerAnalysis.Deaths(p), hits = PlayerAnalysis.PlayerHits(p);
            if (deaths > 0) parts.Add($"K/D {PlayerAnalysis.Kills(p) / deaths:0.00}");
            parts.Add(L($"точность {PlayerAnalysis.Accuracy(p):P0}", $"accuracy {PlayerAnalysis.Accuracy(p):P0}"));
            if (hits > 0) parts.Add(L($"в голову {PlayerAnalysis.Headshots(p) / hits:P0}", $"headshots {PlayerAnalysis.Headshots(p) / hits:P0}"));
        }
        parts.Add(p.VacBans + p.GameBans > 0 ? L($"банов: VAC {p.VacBans}, игровых {p.GameBans}", $"bans: VAC {p.VacBans}, game {p.GameBans}") : L("банов нет", "no bans"));
        if (p.Created is { } created) parts.Add(L($"аккаунт с {created:yyyy}", $"account since {created:yyyy}"));
        if (p.ServerName != null) parts.Add(L($"сейчас на {p.ServerName}", $"now on {p.ServerName}"));
        parts.Add(L($"риск {risk.Score}", $"risk {risk.Score}"));
        return string.Join(", ", parts);
    }
}
