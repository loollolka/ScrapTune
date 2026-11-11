using System.Net.Http;
using System.Text.Json;

namespace ScrapTune.Core;

/// <summary>
/// Item names for Rust+ data, which only carries item ids. The full list (about 1200 items) is a community-kept file
/// downloaded once a week and cached; common resources have built-in Russian names so upkeep works offline.
/// </summary>
public static class RustItems
{
    const string Source = "https://raw.githubusercontent.com/alexemanuelol/rustplusplus/master/src/staticFiles/items.json";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    static string CachePath => Path.Combine(AppPaths.Local, "rust-items.json");
    static readonly SemaphoreSlim LoadGate = new(1, 1);
    static Dictionary<int, (string Name, string Short)> _items = new();
    static Dictionary<int, string> _descriptions = new();

    /// <summary>Resources and currencies in Russian, as players call them.</summary>
    static readonly Dictionary<int, (string Name, string Short)> Russian = new()
    {
        [-151838493] = (Loc.T("Дерево", "Wood"), "wood"), [-2099697608] = (Loc.T("Камень", "Stone"), "stones"), [69511070] = (Loc.T("Металл. фрагменты", "Metal fragments"), "metal.fragments"),
        [317398316] = (Loc.T("МВК", "HQM"), "metal.refined"), [-1581843485] = (Loc.T("Сера", "Sulfur"), "sulfur"), [-932201673] = (Loc.T("Скрап", "Scrap"), "scrap"),
        [-858312878] = (Loc.T("Ткань", "Cloth"), "cloth"), [-946369541] = (Loc.T("Топливо", "Low grade fuel"), "lowgradefuel"), [-1938052175] = (Loc.T("Уголь", "Charcoal"), "charcoal"),
        [-265876753] = (Loc.T("Порох", "Gunpowder"), "gunpowder"), [-592016202] = (Loc.T("Взрывчатка", "Explosives"), "explosives"), [-4031221] = (Loc.T("Металлическая руда", "Metal ore"), "metal.ore"),
        [-1157596551] = (Loc.T("Серная руда", "Sulfur ore"), "sulfur.ore"), [-1982036270] = (Loc.T("Руда МВК", "HQM ore"), "hq.metal.ore"), [1381010055] = (Loc.T("Кожа", "Leather"), "leather"),
        [-1018587433] = (Loc.T("Жир", "Animal fat"), "fat.animal"), [-321733511] = (Loc.T("Нефть", "Crude oil"), "crude.oil"),
    };

    /// <summary>What players type in chat → the game's short item name.</summary>
    static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["калаш"] = "rifle.ak", ["ак"] = "rifle.ak", ["ак47"] = "rifle.ak", ["ak"] = "rifle.ak", ["ak47"] = "rifle.ak",
        ["м2"] = "lmg.m249", ["м249"] = "lmg.m249", ["m2"] = "lmg.m249", ["m249"] = "lmg.m249",
        ["л96"] = "rifle.l96", ["l96"] = "rifle.l96", ["болт"] = "rifle.bolt", ["болтовка"] = "rifle.bolt", ["bolt"] = "rifle.bolt",
        ["мп5"] = "smg.mp5", ["mp5"] = "smg.mp5", ["томми"] = "smg.thompson", ["томпсон"] = "smg.thompson", ["tommy"] = "smg.thompson",
        ["сар"] = "rifle.semiauto", ["sar"] = "rifle.semiauto", ["полуавтомат"] = "rifle.semiauto", ["пп"] = "smg.2", ["смг"] = "smg.2", ["smg"] = "smg.2",
        ["лр"] = "rifle.lr300", ["лр300"] = "rifle.lr300", ["lr"] = "rifle.lr300", ["lr300"] = "rifle.lr300", ["м39"] = "rifle.m39", ["m39"] = "rifle.m39",
        ["помпа"] = "shotgun.pump", ["дробовик"] = "shotgun.pump", ["спас"] = "shotgun.spas12", ["spas"] = "shotgun.spas12",
        ["питон"] = "pistol.python", ["python"] = "pistol.python", ["п250"] = "pistol.semiauto", ["p250"] = "pistol.semiauto", ["м92"] = "pistol.m92", ["m92"] = "pistol.m92",
        ["рпг"] = "rocket.launcher", ["рокетка"] = "rocket.launcher", ["ракетница"] = "rocket.launcher", ["rocket launcher"] = "rocket.launcher",
        ["ракета"] = "ammo.rocket.basic", ["ракеты"] = "ammo.rocket.basic", ["rocket"] = "ammo.rocket.basic", ["rockets"] = "ammo.rocket.basic",
        ["с4"] = "explosive.timed", ["си4"] = "explosive.timed", ["c4"] = "explosive.timed", ["сатчель"] = "explosive.satchel", ["сачель"] = "explosive.satchel", ["satchel"] = "explosive.satchel",
        ["разрывные"] = "ammo.rifle.explosive", ["патроны"] = "ammo.rifle", ["пули"] = "ammo.rifle", ["5.56"] = "ammo.rifle",
        ["аптечка"] = "largemedkit", ["шприц"] = "syringe.medical", ["шприцы"] = "syringe.medical", ["бинт"] = "bandage",
        ["кирка"] = "pickaxe", ["топор"] = "hatchet", ["маска"] = "metal.facemask", ["нагрудник"] = "metal.plate.torso", ["килт"] = "roadsign.kilt",
        ["бобовая"] = "grenade.beancan", ["граната"] = "grenade.f1", ["ф1"] = "grenade.f1",
        ["бронедверь"] = "door.hinged.toptier", ["броня дверь"] = "door.hinged.toptier", ["стена"] = "wall.external.high.stone",
        ["сигнал"] = "supply.signal", ["дым"] = "supply.signal", ["техмусор"] = "techparts", ["шестерни"] = "gears", ["трубы"] = "metalpipe",
        ["пружины"] = "metalspring", ["знаки"] = "roadsigns", ["камера"] = "cctv.camera", ["компьютер"] = "targeting.computer",
        ["дерево"] = "wood", ["камень"] = "stones", ["камни"] = "stones", ["фраги"] = "metal.fragments", ["металл"] = "metal.fragments",
        ["мвк"] = "metal.refined", ["хкм"] = "metal.refined", ["hqm"] = "metal.refined", ["сера"] = "sulfur", ["скрап"] = "scrap",
        ["ткань"] = "cloth", ["топливо"] = "lowgradefuel", ["лгф"] = "lowgradefuel", ["lgf"] = "lowgradefuel", ["уголь"] = "charcoal",
        ["порох"] = "gunpowder", ["взрывчатка"] = "explosives", ["кожа"] = "leather", ["жир"] = "fat.animal",
    };

    public static string Name(int id)
    {
        if (Russian.TryGetValue(id, out var ru)) return ru.Name;
        lock (Russian) return _items.TryGetValue(id, out var item) ? item.Name : Loc.T($"предмет #{id}", $"item #{id}");
    }

    /// <summary>Name, short name and the game's description of an item (for !item).</summary>
    public static (string Name, string Short, string Description) Info(int id)
    {
        lock (Russian)
        {
            var shortName = _items.TryGetValue(id, out var item) ? item.Short : Russian.TryGetValue(id, out var ru) ? ru.Short : "";
            return (Name(id), shortName, _descriptions.GetValueOrDefault(id, ""));
        }
    }

    /// <summary>Item ids that match what the user typed: a known nickname, or a part of the English or short name.</summary>
    public static List<int> Find(string query)
    {
        query = query.Trim();
        if (query.Length == 0) return new();
        Dictionary<int, (string Name, string Short)> all;
        lock (Russian) all = new Dictionary<int, (string Name, string Short)>(_items);
        foreach (var (id, item) in Russian) all[id] = item;

        // «фраг», «калаши», «серы»: a nickname typed short or with an ending still counts.
        if (!Aliases.TryGetValue(query, out var shortName) && query.Length >= 3)
            shortName = Aliases.Where(a => a.Key.Length >= 3 && SameStem(a.Key, query))
                .OrderBy(a => Math.Abs(a.Key.Length - query.Length)).Select(a => a.Value).FirstOrDefault();
        if (shortName != null)
            return all.Where(p => p.Value.Short == shortName).Select(p => p.Key).ToList();
        var exact = all.Where(p => p.Value.Name.Equals(query, StringComparison.OrdinalIgnoreCase) || p.Value.Short.Equals(query, StringComparison.OrdinalIgnoreCase)).Select(p => p.Key).ToList();
        if (exact.Count > 0) return exact;
        return all.Where(p => p.Value.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Value.Short.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(p => p.Key).Take(50).ToList();
    }

    /// <summary>Same word up to its ending: all but the last letter of the shorter one match («серы» and «сера»).</summary>
    static bool SameStem(string a, string b)
    {
        int shorter = Math.Min(a.Length, b.Length), common = 0;
        while (common < shorter && char.ToLowerInvariant(a[common]) == char.ToLowerInvariant(b[common])) common++;
        return common >= 3 && common >= shorter - 1;
    }

    /// <summary>Loads the cached list and refreshes it from the internet when it is missing or older than a week.</summary>
    public static async Task EnsureLoadedAsync()
    {
        await LoadGate.WaitAsync();
        try
        {
            if (_items.Count == 0 && File.Exists(CachePath)) Use(JsonStore.Load<Dictionary<int, string[]>>(CachePath));
            // A cache from an older ScrapTune has no descriptions yet: refresh it.
            if (_items.Count > 0 && _descriptions.Count > 0 && File.GetLastWriteTimeUtc(CachePath) > DateTime.UtcNow.AddDays(-7)) return;

            using var doc = JsonDocument.Parse(await Http.GetStringAsync(Source));
            var fresh = new Dictionary<int, string[]>();
            foreach (var p in doc.RootElement.EnumerateObject())
                if (int.TryParse(p.Name, out var id) && p.Value.TryGetProperty("name", out var n) && p.Value.TryGetProperty("shortname", out var s))
                    fresh[id] = new[] { n.GetString() ?? "", s.GetString() ?? "", p.Value.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "" };
            if (fresh.Count < 100) return; // something odd came back: keep what we have
            JsonStore.Save(CachePath, fresh);
            Use(fresh);
            Log.Write($"rust items: {fresh.Count} names loaded");
        }
        catch (Exception e)
        {
            Log.Error("rust items", e);
        }
        finally
        {
            LoadGate.Release();
        }
    }

    static void Use(Dictionary<int, string[]> list)
    {
        var map = list.Where(p => p.Value.Length >= 2).ToDictionary(p => p.Key, p => (p.Value[0], p.Value[1]));
        var descriptions = list.Where(p => p.Value.Length >= 3 && p.Value[2].Length > 0).ToDictionary(p => p.Key, p => p.Value[2]);
        lock (Russian)
        {
            _items = map;
            _descriptions = descriptions;
        }
    }
}
