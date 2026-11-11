using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScrapTune.Core;

public sealed class PlayerProfile
{
    public string SteamId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Avatar { get; set; } = "";
    public string ProfileUrl { get; set; } = "";
    public bool IsPublic { get; set; }
    public string Status { get; set; } = "";
    public string? CurrentGame { get; set; }
    public DateTime? Created { get; set; }
    public double? RustHours { get; set; }
    public double? RustHours2Weeks { get; set; }
    public bool VacBanned { get; set; }
    public int VacBans { get; set; }
    public int GameBans { get; set; }
    public int DaysSinceLastBan { get; set; }
    public bool CommunityBanned { get; set; }
    public string EconomyBan { get; set; } = "none";
    public Dictionary<string, double> Stats { get; set; } = new();
    /// <summary>Display names from Steam's stats schema for Rust (may be empty).</summary>
    public Dictionary<string, string> StatNames { get; set; } = new();
    public List<FriendInfo> Friends { get; set; } = new();
    public int PersonaState { get; set; }
    public int? SteamLevel { get; set; }
    /// <summary>Server the player is on right now, when Steam shows it (public game details).</summary>
    public string? ServerAddress { get; set; }
    public string? ServerName { get; set; }
    /// <summary>Earlier nicknames from the Steam community profile, newest first.</summary>
    public List<NameAlias> Aliases { get; set; } = new();
}

public sealed record FriendInfo(string SteamId, string Name, string Avatar, DateTime Since);

public sealed record NameAlias(string Name, DateTime? When);

/// <summary>Public Steam Web API. Needs the user's own key from steamcommunity.com/dev/apikey.</summary>
public sealed class SteamApi
{
    const string Base = "https://api.steampowered.com";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    readonly string _key;

    public SteamApi(string key) => _key = key;

    async Task<JsonElement> Get(string path, string query)
    {
        var json = await Http.GetStringAsync($"{Base}/{path}/?key={Uri.EscapeDataString(_key)}&format=json&{query}");
        return JsonDocument.Parse(json).RootElement.Clone();
    }

    /// <summary>Accepts a SteamID64, a profile link (/profiles/… or /id/…) or a custom URL name.</summary>
    public async Task<string?> ResolveAsync(string input)
    {
        input = input.Trim().TrimEnd('/');
        var m = Regex.Match(input, @"(7656\d{13})");
        if (m.Success) return m.Groups[1].Value;
        var vanity = Regex.Match(input, @"/id/([^/?#]+)") is { Success: true } v ? v.Groups[1].Value : input;
        var r = await Get("ISteamUser/ResolveVanityURL/v1", $"vanityurl={Uri.EscapeDataString(vanity)}");
        var resp = r.GetProperty("response");
        return resp.GetProperty("success").GetInt32() == 1 ? resp.GetProperty("steamid").GetString() : null;
    }

    public async Task<PlayerProfile> LoadAsync(string steamId)
    {
        var p = new PlayerProfile { SteamId = steamId };

        var summary = (await Get("ISteamUser/GetPlayerSummaries/v2", $"steamids={steamId}"))
            .GetProperty("response").GetProperty("players").EnumerateArray().FirstOrDefault();
        if (summary.ValueKind != JsonValueKind.Object) throw new InvalidOperationException(Loc.T("Профиль не найден.", "Profile not found."));
        p.Name = Str(summary, "personaname");
        p.Avatar = Str(summary, "avatarfull");
        p.ProfileUrl = Str(summary, "profileurl");
        p.IsPublic = Int(summary, "communityvisibilitystate") == 3;
        p.CurrentGame = summary.TryGetProperty("gameextrainfo", out var g) ? g.GetString() : null;
        p.PersonaState = Int(summary, "personastate");
        p.Status = p.PersonaState switch { 0 => Loc.T("Не в сети", "Offline"), 1 => Loc.T("В сети", "Online"), 2 => Loc.T("Занят", "Busy"), 3 => Loc.T("Нет на месте", "Away"), 4 => Loc.T("Спит", "Snooze"), _ => Loc.T("В сети", "Online") };
        if (summary.TryGetProperty("timecreated", out var tc)) p.Created = DateTimeOffset.FromUnixTimeSeconds(tc.GetInt64()).LocalDateTime;
        if (Str(summary, "gameid") == SteamLocator.RustAppId && Str(summary, "gameserverip") is { Length: > 0 } ip && ip != "0.0.0.0:0")
        {
            p.ServerAddress = ip;
            p.ServerName = ip;
            await Try(async () => { if ((await SteamServers.FindAsync(ip))?.Name is { Length: > 0 } n) p.ServerName = n; });
        }
        await Try(async () => p.Aliases = await AliasesAsync(steamId));

        var ban = (await Get("ISteamUser/GetPlayerBans/v1", $"steamids={steamId}"))
            .GetProperty("players").EnumerateArray().FirstOrDefault();
        if (ban.ValueKind == JsonValueKind.Object)
        {
            p.VacBanned = ban.GetProperty("VACBanned").GetBoolean();
            p.VacBans = ban.GetProperty("NumberOfVACBans").GetInt32();
            p.GameBans = ban.GetProperty("NumberOfGameBans").GetInt32();
            p.DaysSinceLastBan = ban.GetProperty("DaysSinceLastBan").GetInt32();
            p.CommunityBanned = ban.GetProperty("CommunityBanned").GetBoolean();
            p.EconomyBan = ban.GetProperty("EconomyBan").GetString() ?? "none";
        }

        if (!p.IsPublic) return p;

        await Try(async () =>
        {
            var games = (await Get("IPlayerService/GetOwnedGames/v1", $"steamid={steamId}&include_played_free_games=1&appids_filter[0]={SteamLocator.RustAppId}"))
                .GetProperty("response");
            if (games.TryGetProperty("games", out var list))
            {
                var rust = list.EnumerateArray().FirstOrDefault();
                if (rust.ValueKind == JsonValueKind.Object)
                {
                    p.RustHours = Int(rust, "playtime_forever") / 60.0;
                    p.RustHours2Weeks = rust.TryGetProperty("playtime_2weeks", out var w) ? w.GetInt32() / 60.0 : 0;
                }
            }
        });

        await Try(async () =>
        {
            var level = (await Get("IPlayerService/GetSteamLevel/v1", $"steamid={steamId}")).GetProperty("response");
            if (level.TryGetProperty("player_level", out var l)) p.SteamLevel = l.GetInt32();
        });

        await Try(async () =>
        {
            var stats = (await Get("ISteamUserStats/GetUserStatsForGame/v2", $"appid={SteamLocator.RustAppId}&steamid={steamId}"))
                .GetProperty("playerstats");
            if (stats.TryGetProperty("stats", out var list))
                foreach (var s in list.EnumerateArray())
                    p.Stats[Str(s, "name")] = s.GetProperty("value").GetDouble();
        });
        if (p.Stats.Count > 0) p.StatNames = await StatSchemaAsync();

        await Try(async () =>
        {
            var friends = (await Get("ISteamUser/GetFriendList/v1", $"steamid={steamId}&relationship=friend"))
                .GetProperty("friendslist").GetProperty("friends").EnumerateArray()
                .Select(f => (Id: Str(f, "steamid"), Since: DateTimeOffset.FromUnixTimeSeconds(f.GetProperty("friend_since").GetInt64()).LocalDateTime))
                .ToList();
            foreach (var chunk in friends.Chunk(100))
            {
                var players = (await Get("ISteamUser/GetPlayerSummaries/v2", "steamids=" + string.Join(',', chunk.Select(c => c.Id))))
                    .GetProperty("response").GetProperty("players").EnumerateArray();
                foreach (var pl in players)
                {
                    var id = Str(pl, "steamid");
                    p.Friends.Add(new FriendInfo(id, Str(pl, "personaname"), Str(pl, "avatarmedium"), chunk.First(c => c.Id == id).Since));
                }
            }
        });

        return p;
    }

    /// <summary>Earlier nicknames as the Steam profile page lists them («5 Nov, 2026 @ 9:31pm»).</summary>
    static async Task<List<NameAlias>> AliasesAsync(string steamId)
    {
        var json = await Http.GetStringAsync($"https://steamcommunity.com/profiles/{steamId}/ajaxaliases");
        using var doc = JsonDocument.Parse(json);
        var list = new List<NameAlias>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        var en = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        foreach (var a in doc.RootElement.EnumerateArray())
        {
            var name = Str(a, "newname");
            var when = Str(a, "timechanged").Replace("@", "").Replace("  ", " ").Trim();
            DateTime? time = null;
            foreach (var format in new[] { "d MMM, yyyy h:mmtt", "d MMM h:mmtt", "MMM d, yyyy h:mmtt", "MMM d h:mmtt" })
                if (DateTime.TryParseExact(when, format, en, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var t)) { time = t; break; }
            if (name.Length > 0) list.Add(new NameAlias(name, time));
        }
        return list;
    }

    /// <summary>Names of all Rust stats from Steam, cached on disk for a week.</summary>
    async Task<Dictionary<string, string>> StatSchemaAsync()
    {
        var file = Path.Combine(AppPaths.Roaming, "rust-stats-schema.json");
        if (File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromDays(7))
            return JsonStore.Load<Dictionary<string, string>>(file);

        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await Try(async () =>
        {
            var game = (await Get("ISteamUserStats/GetSchemaForGame/v2", $"appid={SteamLocator.RustAppId}&l=russian")).GetProperty("game");
            if (game.TryGetProperty("availableGameStats", out var available) && available.TryGetProperty("stats", out var list))
                foreach (var s in list.EnumerateArray())
                    names[Str(s, "name")] = Str(s, "displayName");
            JsonStore.Save(file, names);
        });
        return names;
    }

    static async Task Try(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { Log.Error("SteamApi", e); }
    }

    static string Str(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ToString() : "";
    static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;
}

public sealed record KdSign(string Title, string Text, bool Suspicious);

/// <summary>Rough signs of a farmed K/D from public Steam stats. Thresholds are deliberately loose.</summary>
public static class KdCheck
{
    public static List<KdSign> Analyze(PlayerProfile p)
    {
        var signs = new List<KdSign>();
        double? Stat(string k) => RustStatNames.Get(p.Stats, k);
        var kills = Stat("kill_player");
        var deaths = Stat("deaths");
        if (kills is not > 0 || deaths is not > 0) return signs;

        double kd = kills.Value / deaths.Value;
        var hours = p.RustHours;
        var hits = (Stat("bullet_hit_player") ?? 0) + (Stat("arrow_hit_player") ?? 0) + (Stat("shotgun_hit_player") ?? 0);
        var fired = Stat("bullet_fired");
        var heads = Stat("headshot");

        if (hours is > 0)
        {
            double perHour = kills.Value / hours.Value;
            signs.Add(perHour > 6
                ? new(Loc.T("Слишком много убийств на час", "Too many kills per hour"), Loc.T($"{perHour:0.0} убийств в час при {hours:0} ч в Rust. У активных игроков обычно 0,5–3.", $"{perHour:0.0} kills per hour over {hours:0} h in Rust. Active players usually have 0.5–3."), true)
                : new(Loc.T("Убийств на час — в норме", "Kills per hour are normal"), Loc.T($"{perHour:0.0} в час при {hours:0} ч в Rust.", $"{perHour:0.0} per hour over {hours:0} h in Rust."), false));
            if (kd >= 3 && hours < 300)
                signs.Add(new(Loc.T("Высокий K/D при малом опыте", "High K/D with little experience"), Loc.T($"K/D {kd:0.00} всего за {hours:0} ч — так бывает, но редко.", $"K/D {kd:0.00} after only {hours:0} h. It happens, but rarely."), true));
        }

        // A real kill usually takes several hits; farmed kills (naked friends, sleepers) need almost none.
        if (hits > 0)
        {
            double hitsPerKill = hits / kills.Value;
            signs.Add(hitsPerKill < 1.5
                ? new(Loc.T("Убийства почти без попаданий", "Kills with almost no hits"), Loc.T($"{hitsPerKill:0.0} попадания по игрокам на одно убийство. Обычно 3 и больше — похоже на фарм K/D.", $"{hitsPerKill:0.0} player hits per kill. Usually it is 3 or more, so this looks like K/D farming."), true)
                : new(Loc.T("Попаданий на убийство — в норме", "Hits per kill are normal"), Loc.T($"{hitsPerKill:0.0} попадания по игрокам на одно убийство.", $"{hitsPerKill:0.0} player hits per kill."), false));
        }

        if (fired is > 1000 && hits > 0)
        {
            double accuracy = Stat("bullet_hit_player") is { } bh ? bh / fired.Value * 100 : 0;
            if (kd >= 2 && accuracy < 3)
                signs.Add(new(Loc.T("Высокий K/D при очень низкой точности", "High K/D with very low accuracy"), Loc.T($"Точность по игрокам {accuracy:0.0}% при K/D {kd:0.00}.", $"Player accuracy {accuracy:0.0}% with K/D {kd:0.00}."), true));
        }

        if (heads is > 0 && Stat("bullet_hit_player") is > 200 and var playerHits)
        {
            double hs = heads.Value / playerHits * 100;
            if (hs > 60) signs.Add(new(Loc.T("Необычно много попаданий в голову", "Unusually many headshots"), Loc.T($"{hs:0}% попаданий в голову. Это скорее повод присмотреться к самому игроку, чем к фарму.", $"{hs:0}% headshots. It is more a reason to look at the player than at farming."), true));
        }
        return signs;
    }
}

/// <summary>
/// Turns raw Rust stat names from Steam ("kill_wolf", "harvest.wood", "item_drop") into a Russian group and title.
/// Exact names first, then word-by-word translation, then Steam's own display name from the schema.
/// </summary>
public static class RustStatNames
{
    public static readonly string Kills = Loc.T("Убийства", "Kills"), Deaths = Loc.T("Смерти", "Deaths"), Harvest = Loc.T("Добыча", "Gathering"), Combat = Loc.T("Стрельба и бой", "Shooting and combat"),
        Fishing = Loc.T("Рыбалка", "Fishing"), Building = Loc.T("Строительство", "Building"), Transport = Loc.T("Транспорт и передвижение", "Transport and travel"), Survival = Loc.T("Выживание", "Survival"),
        Wounds = Loc.T("Ранения", "Wounds"), Music = Loc.T("Музыка", "Music"), Other = Loc.T("Прочее", "Other");

    public static readonly string[] GroupOrder = { Kills, Deaths, Combat, Harvest, Fishing, Building, Transport, Survival, Wounds, Music, Other };

    // Every stat Rust publishes in its Steam schema (151 at the time of writing). The rules below cover new ones.
    static readonly Dictionary<string, (string Group, string Title)> Exact = new(StringComparer.OrdinalIgnoreCase)
    {
        ["kill_player"] = (Kills, Loc.T("Игроки", "Players")),
        ["mlrs_kills"] = (Kills, Loc.T("Из РСЗО (MLRS)", "With MLRS")),
        ["shark_speargun_kills"] = (Kills, Loc.T("Акулы из подводного ружья", "Sharks with a speargun")),
        ["dweller_kills_while_moving"] = (Kills, Loc.T("Жители туннелей на ходу", "Tunnel dwellers while moving")),

        ["deaths"] = (Deaths, Loc.T("Всего смертей", "Total deaths")),

        ["headshot"] = (Combat, Loc.T("Попадания в голову", "Headshots")),
        ["headshots"] = (Combat, Loc.T("Хедшоты (второй счётчик)", "Headshots (second counter)")),
        ["arrows_shot"] = (Combat, Loc.T("Выстрелов из лука и арбалета", "Bow and crossbow shots")),
        ["projectile_fired"] = (Combat, Loc.T("Выпущено снарядов всего", "Projectiles fired in total")),
        ["grenades_thrown"] = (Combat, Loc.T("Брошено гранат", "Grenades thrown")),
        ["grenade_thrown"] = (Combat, Loc.T("Брошено гранат", "Grenades thrown")),
        ["melee_strikes"] = (Combat, Loc.T("Удары в ближнем бою", "Melee strikes")),
        ["melee_thrown"] = (Combat, Loc.T("Брошено оружия ближнего боя", "Melee weapons thrown")),
        ["rocket_fired"] = (Combat, Loc.T("Выпущено ракет", "Rockets fired")),
        ["scope_zoom_changed"] = (Combat, Loc.T("Переключений кратности прицела", "Scope zoom changes")),

        ["acquired_lowgradefuel"] = (Harvest, Loc.T("Получено низкосортного топлива", "Low grade fuel acquired")),
        ["acquired_metal.ore"] = (Harvest, Loc.T("Получено металлической руды", "Metal ore acquired")),
        ["acquired_scrap"] = (Harvest, Loc.T("Получено скрапа", "Scrap acquired")),
        ["harvest.humanmeat_raw"] = (Harvest, Loc.T("Человечина", "Human meat")),
        ["harvest.skull_human"] = (Harvest, Loc.T("Черепа людей", "Human skulls")),
        ["harvest.skull_wolf"] = (Harvest, Loc.T("Черепа волков", "Wolf skulls")),
        ["harvest.wolfmeat_raw"] = (Harvest, Loc.T("Сырое волчье мясо", "Raw wolf meat")),
        ["harvested_cloth"] = (Harvest, Loc.T("Ткань (общий счётчик)", "Cloth (total counter)")),
        ["harvested_leather"] = (Harvest, Loc.T("Кожа", "Leather")),
        ["harvested_stones"] = (Harvest, Loc.T("Камень (общий счётчик)", "Stone (total counter)")),
        ["harvested_wood"] = (Harvest, Loc.T("Дерево (общий счётчик)", "Wood (total counter)")),
        ["ore_hit"] = (Harvest, Loc.T("Удары по рудным камням", "Ore node hits")),
        ["tree_hit"] = (Harvest, Loc.T("Удары по деревьям", "Tree hits")),
        ["pickup_category_food"] = (Harvest, Loc.T("Подобрано еды", "Food picked up")),
        ["pickup_category_food_old"] = (Harvest, Loc.T("Подобрано еды (старый счётчик)", "Food picked up (old counter)")),
        ["recycled_cans"] = (Harvest, Loc.T("Переработано банок", "Cans recycled")),
        ["stat_loot_deepsea"] = (Harvest, Loc.T("Залутано в глубоком море", "Looted in the deep sea")),
        ["stat_loot_mainland"] = (Harvest, Loc.T("Залутано на основном острове", "Looted on the mainland")),

        ["caught_anchovy"] = (Fishing, Loc.T("Анчоус", "Anchovy")),
        ["caught_catfish"] = (Fishing, Loc.T("Сом", "Catfish")),
        ["caught_herring"] = (Fishing, Loc.T("Сельдь", "Herring")),
        ["caught_orange_roughy"] = (Fishing, Loc.T("Атлантический большеголов", "Orange roughy")),
        ["caught_salmon"] = (Fishing, Loc.T("Лосось", "Salmon")),
        ["caught_sardine"] = (Fishing, Loc.T("Сардина", "Sardine")),
        ["caught_small_shark"] = (Fishing, Loc.T("Маленькая акула", "Small shark")),
        ["caught_small_trout"] = (Fishing, Loc.T("Маленькая форель", "Small trout")),
        ["caught_yellow_perch"] = (Fishing, Loc.T("Жёлтый окунь", "Yellow perch")),

        ["placed_blocks"] = (Building, Loc.T("Поставлено блоков", "Blocks placed")),
        ["upgraded_blocks"] = (Building, Loc.T("Улучшено блоков", "Blocks upgraded")),
        ["wires_connected"] = (Building, Loc.T("Подключено проводов", "Wires connected")),
        ["pipes_connected"] = (Building, Loc.T("Подключено труб", "Pipes connected")),
        ["hoses_connected"] = (Building, Loc.T("Подключено шлангов", "Hoses connected")),
        ["tincanalarms_wired"] = (Building, Loc.T("Подключено растяжек с банками", "Tin can alarms wired")),
        ["spotlight_deployed_count"] = (Building, Loc.T("Поставлено прожекторов", "Spotlights placed")),
        ["boat_steering_wheel_placed_count"] = (Building, Loc.T("Поставлено штурвалов на лодки", "Boat steering wheels placed")),

        ["car_mounted_count"] = (Transport, Loc.T("Посадок в машину", "Times got into a car")),
        ["cars_shredded"] = (Transport, Loc.T("Машин отправлено в шредер", "Cars shredded")),
        ["horse_mounted_count"] = (Transport, Loc.T("Посадок на лошадь", "Times mounted a horse")),
        ["horse_distance_ridden"] = (Transport, Loc.T("Проехано на лошади, м", "Distance ridden on a horse, m")),
        ["horse_distance_ridden_km"] = (Transport, Loc.T("Проехано на лошади, км", "Distance ridden on a horse, km")),
        ["boat_steering_wheel_mounted_count"] = (Transport, Loc.T("Раз вставал за штурвал лодки", "Times took a boat's wheel")),
        ["kayak_distance_travelled"] = (Transport, Loc.T("Проплыто на каяке, м", "Distance by kayak, m")),
        ["distance_in_water_deepsea"] = (Transport, Loc.T("Проплыто в глубоком море, м", "Distance swum in the deep sea, m")),
        ["distance_in_water_mainland"] = (Transport, Loc.T("Проплыто у основного острова, м", "Distance swum near the mainland, m")),
        ["helipad_landings"] = (Transport, Loc.T("Посадок на вертолётную площадку", "Helipad landings")),
        ["topology_road_duration"] = (Transport, Loc.T("Время на дорогах, с", "Time on roads, s")),
        ["cargoship_bridge_visits"] = (Transport, Loc.T("Визитов на мостик карго", "Cargo ship bridge visits")),

        ["calories_consumed"] = (Survival, Loc.T("Съедено калорий", "Calories eaten")),
        ["water_consumed"] = (Survival, Loc.T("Выпито воды", "Water drunk")),
        ["stat_eat_coconut"] = (Survival, Loc.T("Съедено кокосов", "Coconuts eaten")),
        ["comfort_duration"] = (Survival, Loc.T("Время в комфорте, с", "Time in comfort, s")),
        ["cold_exposure_duration"] = (Survival, Loc.T("Время на холоде, с", "Time in the cold, s")),
        ["hot_exposure_duration"] = (Survival, Loc.T("Время в жаре, с", "Time in the heat, s")),
        ["radiation_exposure_duration"] = (Survival, Loc.T("Время в радиации, с", "Time in radiation, s")),
        ["bee_attacks_count"] = (Survival, Loc.T("Нападений пчёл", "Bee attacks")),
        ["snake_hazard_failed_count"] = (Survival, Loc.T("Укусов змей", "Snake bites")),

        ["wounded"] = (Wounds, Loc.T("Раз был тяжело ранен", "Times badly wounded")),
        ["wounded_assisted"] = (Wounds, Loc.T("Поднял раненых", "Wounded players helped up")),
        ["wounded_healed"] = (Wounds, Loc.T("Вылечил раненых", "Wounded players healed")),

        ["instrumentfullkeyboardmode"] = (Music, Loc.T("Игра в режиме полной клавиатуры", "Playing in full keyboard mode")),
        ["instrumentnotesplayed"] = (Music, Loc.T("Сыграно нот", "Notes played")),
        ["instrumentnotesplayedbinds"] = (Music, Loc.T("Сыграно нот биндами", "Notes played with binds")),
        ["notesplayed"] = (Music, Loc.T("Сыграно нот (общий счётчик)", "Notes played (total counter)")),
        ["notesplayed_acousticguitar"] = (Music, Loc.T("Акустическая гитара", "Acoustic guitar")),
        ["notesplayed_bass"] = (Music, Loc.T("Бас-гитара", "Bass guitar")),
        ["notesplayed_cowbell"] = (Music, Loc.T("Коровий колокольчик", "Cowbell")),
        ["notesplayed_drumkit"] = (Music, Loc.T("Барабаны", "Drums")),
        ["notesplayed_flute"] = (Music, Loc.T("Флейта", "Flute")),
        ["notesplayed_jerrycanguitar"] = (Music, Loc.T("Гитара из канистры", "Jerry can guitar")),
        ["notesplayed_piano"] = (Music, Loc.T("Пианино", "Piano")),
        ["notesplayed_tambourine"] = (Music, Loc.T("Бубен", "Tambourine")),
        ["notesplayed_trumpet"] = (Music, Loc.T("Труба", "Trumpet")),
        ["notesplayed_tuba"] = (Music, Loc.T("Туба", "Tuba")),
        ["notesplayed_xylophone"] = (Music, Loc.T("Ксилофон", "Xylophone")),

        ["item_drop"] = (Other, Loc.T("Выброшено предметов", "Items dropped")),
        ["item_examined"] = (Other, Loc.T("Осмотрено предметов", "Items examined")),
        ["seconds_speaking"] = (Other, Loc.T("Секунд в голосовом чате", "Seconds in voice chat")),
        ["blueprint_studied"] = (Other, Loc.T("Изучено чертежей", "Blueprints studied")),
        ["bags_unclaimed"] = (Other, Loc.T("Удалено спальников", "Sleeping bags removed")),
        ["destroyed_barrels"] = (Other, Loc.T("Разбито бочек", "Barrels broken")),
        ["inventory_opened"] = (Other, Loc.T("Открытий инвентаря", "Times opened inventory")),
        ["crafting_opened"] = (Other, Loc.T("Открытий меню крафта", "Times opened the craft menu")),
        ["map_opened"] = (Other, Loc.T("Открытий карты", "Times opened the map")),
        ["cupboard_opened"] = (Other, Loc.T("Открытий шкафа с инструментами", "Times opened the tool cupboard")),
        ["excavator_activated"] = (Other, Loc.T("Запусков экскаватора", "Excavator starts")),
        ["missions_completed"] = (Other, Loc.T("Выполнено заданий", "Missions completed")),
        ["gesture_wave_count"] = (Other, Loc.T("Помахал рукой", "Waved")),
        ["waved_at_players"] = (Other, Loc.T("Помахал игрокам", "Waved at players")),
        ["sprayed_enemy_base"] = (Other, Loc.T("Граффити на чужих базах", "Graffiti on enemy bases")),
        ["won_hand_texas_holdem"] = (Other, Loc.T("Выиграно раздач в покере", "Poker hands won")),
        ["gestures_used"] = (Other, Loc.T("Использовано жестов", "Gestures used")),
        ["items_crafted"] = (Other, Loc.T("Скрафчено предметов", "Items crafted")),
    };

    // Words that make up stat names. Nouns are given in the form that reads well after "Группа: ".
    static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        // creatures and targets
        ["player"] = Loc.T("игроки", "players"), ["players"] = Loc.T("игроки", "players"), ["scientist"] = Loc.T("учёные", "scientists"), ["scientists"] = Loc.T("учёные", "scientists"), ["npc"] = "NPC",
        ["bear"] = Loc.T("медведи", "bears"), ["polarbear"] = Loc.T("белые медведи", "polar bears"), ["wolf"] = Loc.T("волки", "wolves"), ["boar"] = Loc.T("кабаны", "boars"), ["stag"] = Loc.T("олени", "deer"),
        ["deer"] = Loc.T("олени", "deer"), ["chicken"] = Loc.T("куры", "chickens"), ["horse"] = Loc.T("лошади", "horses"), ["ridablehorse"] = Loc.T("лошади", "horses"), ["shark"] = Loc.T("акулы", "sharks"),
        ["simpleshark"] = Loc.T("акулы", "sharks"), ["crocodile"] = Loc.T("крокодилы", "crocodiles"), ["tiger"] = Loc.T("тигры", "tigers"), ["panther"] = Loc.T("пантеры", "panthers"), ["snake"] = Loc.T("змеи", "snakes"),
        ["bandit"] = Loc.T("бандиты", "bandits"), ["tunneldweller"] = Loc.T("жители туннелей", "tunnel dwellers"), ["underwaterdweller"] = Loc.T("подводные жители", "underwater dwellers"),
        ["bradley"] = Loc.T("Брэдли", "Bradley"), ["bradleyapc"] = Loc.T("Брэдли", "Bradley"), ["heli"] = Loc.T("патрульный вертолёт", "patrol helicopter"), ["patrolhelicopter"] = Loc.T("патрульный вертолёт", "patrol helicopter"),
        ["entity"] = Loc.T("объекты и ловушки", "objects and traps"), ["building"] = Loc.T("постройки", "buildings"), ["buildingblock"] = Loc.T("строительные блоки", "building blocks"),
        ["barrel"] = Loc.T("бочки", "barrels"), ["barrels"] = Loc.T("бочки", "barrels"), ["animal"] = Loc.T("животные", "animals"), ["animals"] = Loc.T("животные", "animals"),
        ["corpse"] = Loc.T("трупы", "corpses"), ["playercorpse"] = Loc.T("трупы игроков", "player corpses"), ["sign"] = Loc.T("таблички", "signs"),
        // causes of death
        ["suicide"] = Loc.T("самоубийство", "suicide"), ["fall"] = Loc.T("падение", "falling"), ["selfinflicted"] = Loc.T("самоповреждение", "self-inflicted"), ["drowned"] = Loc.T("утопление", "drowning"),
        ["cold"] = Loc.T("холод", "cold"), ["heat"] = Loc.T("жара", "heat"), ["radiation"] = Loc.T("радиация", "radiation"), ["hunger"] = Loc.T("голод", "hunger"), ["thirst"] = Loc.T("жажда", "thirst"),
        ["bleeding"] = Loc.T("кровотечение", "bleeding"), ["poison"] = Loc.T("отравление", "poison"), ["explosion"] = Loc.T("взрывы", "explosions"),
        // resources
        ["wood"] = Loc.T("дерево", "wood"), ["stones"] = Loc.T("камень", "stone"), ["stone"] = Loc.T("камень", "stone"), ["metal"] = Loc.T("металл", "metal"), ["ore"] = Loc.T("руда", "ore"),
        ["sulfur"] = Loc.T("сера", "sulfur"), ["hq"] = Loc.T("МВК", "HQM"), ["cloth"] = Loc.T("ткань", "cloth"), ["leather"] = Loc.T("кожа", "leather"), ["fat"] = Loc.T("жир", "fat"),
        ["bone"] = Loc.T("кости", "bones"), ["fragments"] = Loc.T("фрагменты", "fragments"), ["scrap"] = Loc.T("скрап", "scrap"), ["lowgradefuel"] = Loc.T("низкосортное топливо", "low grade fuel"),
        ["charcoal"] = Loc.T("уголь", "charcoal"), ["mushroom"] = Loc.T("грибы", "mushrooms"), ["corn"] = Loc.T("кукуруза", "corn"), ["pumpkin"] = Loc.T("тыквы", "pumpkins"), ["hemp"] = Loc.T("конопля", "hemp"),
        ["berry"] = Loc.T("ягоды", "berries"), ["berries"] = Loc.T("ягоды", "berries"), ["potato"] = Loc.T("картофель", "potatoes"), ["fish"] = Loc.T("рыба", "fish"), ["meat"] = Loc.T("мясо", "meat"),
        // actions and objects
        ["bullet"] = Loc.T("пули", "bullets"), ["arrow"] = Loc.T("стрелы", "arrows"), ["shotgun"] = Loc.T("дробь", "shotgun shells"), ["rocket"] = Loc.T("ракеты", "rockets"), ["grenade"] = Loc.T("гранаты", "grenades"),
        ["melee"] = Loc.T("ближний бой", "melee"), ["fired"] = Loc.T("выпущено", "fired"), ["hit"] = Loc.T("попадания", "hits"), ["thrown"] = Loc.T("брошено", "thrown"), ["strikes"] = Loc.T("удары", "strikes"),
        ["placed"] = Loc.T("поставлено", "placed"), ["upgraded"] = Loc.T("улучшено", "upgraded"), ["connected"] = Loc.T("подключено", "connected"), ["repaired"] = Loc.T("отремонтировано", "repaired"),
        ["demolished"] = Loc.T("снесено", "demolished"), ["blocks"] = Loc.T("блоки", "blocks"), ["wires"] = Loc.T("провода", "wires"), ["pipes"] = Loc.T("трубы", "pipes"), ["hoses"] = Loc.T("шланги", "hoses"),
        ["opened"] = Loc.T("открыто", "opened"), ["consumed"] = Loc.T("потреблено", "consumed"), ["crafted"] = Loc.T("скрафчено", "crafted"), ["studied"] = Loc.T("изучено", "studied"),
        ["item"] = Loc.T("предметы", "items"), ["items"] = Loc.T("предметы", "items"), ["drop"] = Loc.T("выброшено", "dropped"), ["dropped"] = Loc.T("выброшено", "dropped"), ["picked"] = Loc.T("подобрано", "picked up"),
        ["seconds"] = Loc.T("секунды", "seconds"), ["minutes"] = Loc.T("минуты", "minutes"), ["distance"] = Loc.T("расстояние", "distance"), ["ridden"] = Loc.T("верхом", "on horseback"), ["swum"] = Loc.T("вплавь", "swimming"),
        ["walked"] = Loc.T("пешком", "on foot"), ["driven"] = Loc.T("за рулём", "driving"), ["flown"] = Loc.T("в полёте", "flying"), ["calories"] = Loc.T("калории", "calories"), ["water"] = Loc.T("вода", "water"),
        ["blueprint"] = Loc.T("чертежи", "blueprints"), ["map"] = Loc.T("карта", "map"), ["inventory"] = Loc.T("инвентарь", "inventory"), ["crafting"] = Loc.T("крафт", "crafting"), ["cupboard"] = Loc.T("шкаф", "cupboard"),
        ["used"] = Loc.T("использовано", "used"), ["gestures"] = Loc.T("жесты", "gestures"), ["speaking"] = Loc.T("голосовой чат", "voice chat"), ["km"] = Loc.T("км", "km"), ["m"] = Loc.T("м", "m"),
        ["total"] = Loc.T("всего", "total"), ["count"] = Loc.T("количество", "count"), ["time"] = Loc.T("время", "time"), ["duration"] = Loc.T("длительность", "duration"),
    };

    static readonly Dictionary<string, (string By, string Fired)> Weapons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["bullet"] = (Loc.T("пулями", "with bullets"), Loc.T("Выпущено пуль", "Bullets fired")),
        ["arrow"] = (Loc.T("стрелами", "with arrows"), Loc.T("Выпущено стрел", "Arrows fired")),
        ["shotgun"] = (Loc.T("дробью", "with shotguns"), Loc.T("Выстрелов из дробовика", "Shotgun shots")),
        ["rocket"] = (Loc.T("ракетами", "with rockets"), Loc.T("Выпущено ракет", "Rockets fired")),
        ["grenade"] = (Loc.T("гранатами", "with grenades"), Loc.T("Брошено гранат", "Grenades thrown")),
        ["melee"] = (Loc.T("в ближнем бою", "in melee"), Loc.T("Ударов в ближнем бою", "Melee strikes")),
        ["headshot"] = (Loc.T("в голову", "to the head"), Loc.T("Попадания в голову", "Headshots")),
        ["shot"] = (Loc.T("выстрелами", "with shots"), Loc.T("Выстрелов", "Shots")),
    };

    static readonly HashSet<string> ResourceWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "wood", "stones", "stone", "metal", "ore", "sulfur", "hq", "cloth", "leather", "fat", "bone", "fragments", "scrap",
        "lowgradefuel", "charcoal", "mushroom", "corn", "pumpkin", "hemp", "berry", "berries", "potato", "fish", "meat",
    };

    // Multi-word items that don't read well word by word.
    static readonly Dictionary<string, string> Compounds = new(StringComparer.OrdinalIgnoreCase)
    {
        ["metal_ore"] = Loc.T("металлическая руда", "metal ore"), ["sulfur_ore"] = Loc.T("серная руда", "sulfur ore"), ["hq_metal_ore"] = Loc.T("руда МВК", "HQM ore"),
        ["fat_animal"] = Loc.T("животный жир", "animal fat"), ["animal_fat"] = Loc.T("животный жир", "animal fat"), ["bone_fragments"] = Loc.T("костяные фрагменты", "bone fragments"),
        ["metal_fragments"] = Loc.T("металлические фрагменты", "metal fragments"), ["metal_refined"] = Loc.T("металл высокого качества", "high quality metal"),
        ["low_grade_fuel"] = Loc.T("низкосортное топливо", "low grade fuel"), ["crude_oil"] = Loc.T("сырая нефть", "crude oil"),
    };

    static string Translate(IEnumerable<string> parts)
    {
        var list = parts.Where(p => p.Length > 0).ToList();
        var words = Compounds.TryGetValue(string.Join('_', list), out var compound)
            ? new List<string> { compound }
            : list.Select(p => Words.TryGetValue(p, out var w) ? w : p).ToList();
        var text = string.Join(' ', words);
        return text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];
    }

    /// <param name="steamDisplayName">Name from Steam's stats schema, used only when we can't translate a word.</param>
    public static (string Group, string Title) Describe(string name, string? steamDisplayName = null)
    {
        if (Exact.TryGetValue(name, out var exact)) return exact;

        var parts = name.ToLowerInvariant().Split(new[] { '_', '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return (Other, name);
        var head = parts[0];
        var rest = parts.Skip(1).ToArray();

        (string Group, string Title) result = head switch
        {
            "kill" or "kills" or "killed" => (Kills, Translate(rest)),
            "death" or "deaths" or "died" => (Deaths, rest.Length == 0 ? Loc.T("Всего смертей", "Total deaths") : Translate(rest)),
            "harvest" or "harvested" or "gathered" or "acquired" => (Harvest, Translate(rest)),
            "wounded" => (Wounds, Translate(parts)),
            "placed" or "upgraded" or "repaired" or "demolished" or "wires" or "pipes" or "hoses" => (Building, Translate(parts)),
            _ when Weapons.TryGetValue(head, out var weapon) && rest.Length >= 2 && rest[0] == "hit" =>
                (Combat, Loc.T($"Попадания {weapon.By}: {Translate(rest.Skip(1)).ToLowerInvariant()}", $"Hits {weapon.By}: {Translate(rest.Skip(1)).ToLowerInvariant()}")),
            _ when Weapons.TryGetValue(head, out var weapon) && rest is ["fired"] => (Combat, weapon.Fired),
            _ when Weapons.ContainsKey(head) => (Combat, Translate(parts)),
            _ when parts.Any(ResourceWords.Contains) => (Harvest, Translate(parts)),
            _ => (Other, Translate(parts)),
        };

        // If some word stayed English and Steam knows a nicer name, prefer Steam's.
        bool untranslated = parts.Any(p => !Words.ContainsKey(p) && !int.TryParse(p, out _) && p is not ("kill" or "kills" or "killed" or "death" or "deaths" or "died" or "harvest" or "harvested" or "gathered" or "acquired"));
        if (untranslated && !string.IsNullOrWhiteSpace(steamDisplayName) && !steamDisplayName.Equals(name, StringComparison.OrdinalIgnoreCase))
            result.Title = steamDisplayName;
        return result;
    }

    public static double? Get(Dictionary<string, double> stats, string key) =>
        stats.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) is { Key: not null } kv ? kv.Value : null;
}
