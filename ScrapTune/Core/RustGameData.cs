using System.Net.Http;
using System.Text.Json;

namespace ScrapTune.Core;

/// <summary>
/// Craft recipes, recycler yields and decay times for the chat commands !craft, !recycle and !decay.
/// Like the item names, these come from the community-kept rustplusplus data files, downloaded once a week and cached.
/// </summary>
public static class RustGameData
{
    const string Source = "https://raw.githubusercontent.com/alexemanuelol/rustplusplus/master/src/staticFiles/";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(40) };
    static readonly SemaphoreSlim LoadGate = new(1, 1);
    static JsonElement? _craft, _recycle, _decay;

    static readonly Dictionary<string, string> Workbenches = new()
    {
        ["1524187186"] = "1", ["-41896755"] = "2", ["-1607980696"] = "3",
    };

    /// <summary>Russian building tiers and parts → the English names the data uses.</summary>
    static readonly (string Ru, string En)[] BuildingWords =
    {
        ("солома", "Twig"), ("соломен", "Twig"), ("дерев", "Wood"), ("камен", "Stone"), ("камн", "Stone"), ("метал", "Metal"), ("желез", "Metal"),
        ("мвк", "Armored"), ("брон", "Armored"), ("фундамент", "Foundation"), ("стена", "Wall"), ("стены", "Wall"), ("стену", "Wall"),
        ("пол", "Floor"), ("потолок", "Floor"), ("крыша", "Roof"), ("крышу", "Roof"), ("лестниц", "Stairs"), ("дверной", "Doorway"), ("проём", "Doorway"), ("окно", "Window"),
    };

    static string CacheFile(string name) => Path.Combine(AppPaths.Local, name + ".json");

    public static bool Loaded => _craft != null && _recycle != null && _decay != null;

    public static async Task EnsureLoadedAsync()
    {
        await LoadGate.WaitAsync();
        try
        {
            _craft ??= await LoadAsync("rustlabsCraftData");
            _recycle ??= await LoadAsync("rustlabsRecycleData");
            _decay ??= await LoadAsync("rustlabsDecayData");
        }
        finally
        {
            LoadGate.Release();
        }
    }

    static async Task<JsonElement?> LoadAsync(string name)
    {
        var file = CacheFile(name);
        try
        {
            if (!File.Exists(file) || File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-7))
            {
                var text = await Http.GetStringAsync(Source + name + ".json");
                using var check = JsonDocument.Parse(text); // only a valid file replaces the cache
                await File.WriteAllTextAsync(file, text);
                Log.Write($"rust data: {name} downloaded");
            }
        }
        catch (Exception e)
        {
            Log.Error("rust data " + name, e);
        }
        try
        {
            return File.Exists(file) ? JsonDocument.Parse(await File.ReadAllTextAsync(file)).RootElement.Clone() : null;
        }
        catch (Exception e)
        {
            Log.Error("rust data read " + name, e);
            return null;
        }
    }

    static string Name(JsonElement idElement) => int.TryParse(idElement.ToString(), out var id) ? RustItems.Name(id) : idElement.ToString();

    public static string? Craft(int itemId, bool english)
    {
        if (_craft is not { } data || !data.TryGetProperty(itemId.ToString(), out var recipe)) return null;
        var parts = recipe.GetProperty("ingredients").EnumerateArray()
            .Select(i => $"{i.GetProperty("quantity").GetInt32()} {Name(i.GetProperty("id"))}").ToList();
        var bench = recipe.TryGetProperty("workbench", out var w) && w.ValueKind != JsonValueKind.Null && Workbenches.TryGetValue(w.ToString(), out var level)
            ? (english ? $", workbench {level}" : $", верстак {level}") : "";
        var time = recipe.TryGetProperty("time", out var t) && t.TryGetDouble(out var seconds)
            ? ", " + RustPlusService.FormatDuration(TimeSpan.FromSeconds(Math.Max(1, seconds)), english) : "";
        return $"{RustItems.Name(itemId)}: {string.Join(", ", parts)}{bench}{time}";
    }

    public static string? Recycle(int itemId, bool english)
    {
        if (_recycle is not { } data || !data.TryGetProperty(itemId.ToString(), out var item)) return null;
        if (!item.TryGetProperty("recycler", out var recycler) || !recycler.TryGetProperty("yield", out var yield) || yield.GetArrayLength() == 0) return null;
        var parts = yield.EnumerateArray().Select(y =>
        {
            double chance = y.TryGetProperty("probability", out var p) && p.TryGetDouble(out var v) ? v : 1;
            var amount = $"{y.GetProperty("quantity").GetDouble():0.##} {Name(y.GetProperty("id"))}";
            return chance < 1 ? $"{amount} ({chance:P0})" : amount;
        });
        return $"{RustItems.Name(itemId)} → {string.Join(", ", parts)}";
    }

    /// <summary>Decay time of a building block («камень», «stone wall»), a deployable item or a vehicle.</summary>
    public static string? Decay(string query, bool english)
    {
        if (_decay is not { } data) return null;
        query = query.Trim();
        string? Text(JsonElement e, string field)
        {
            if (!e.TryGetProperty(field, out var s) || s.ValueKind != JsonValueKind.String) return null;
            var time = s.GetString()!;
            return english ? time : time.Replace("hours", "ч").Replace("hour", "ч").Replace("min", "мин").Replace("sec", "с").Replace("days", "дн").Replace("day", "дн");
        }
        string Line(string name, JsonElement e)
        {
            // Vehicles decay at different speeds outside and under a roof.
            var parts = new List<string>();
            if (Text(e, "decayString") is { } plain) parts.Add(english ? $"decays in {plain}" : $"гниёт за {plain}");
            if (Text(e, "decayOutsideString") is { } outside) parts.Add(english ? $"outside {outside}" : $"на улице {outside}");
            if (Text(e, "decayInsideString") is { } inside) parts.Add(english ? $"indoors {inside}" : $"под крышей {inside}");
            if (Text(e, "decayUnderwaterString") is { } water) parts.Add(english ? $"underwater {water}" : $"под водой {water}");
            if (parts.Count == 0) parts.Add(english ? "doesn't decay" : "не гниёт");
            var hp = e.TryGetProperty("hpString", out var h) && h.ValueKind == JsonValueKind.String ? $", HP {h.GetString()}" : "";
            return $"{name}: {string.Join(", ", parts)}{hp}";
        }

        // Building blocks: translate Russian tier and part words, then match every word.
        var words = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => BuildingWords.FirstOrDefault(b => w.StartsWith(b.Ru)).En ?? w).ToList();
        if (data.TryGetProperty("buildingBlocks", out var blocks))
        {
            var matches = blocks.EnumerateObject().Where(b => words.All(w => b.Name.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();
            // «камень» alone means the tier: the plain wall stands for it.
            var best = matches.FirstOrDefault(m => m.Name.EndsWith(" Wall") && !m.Name.Contains("Half") && !m.Name.Contains("Low"));
            if (best.Value.ValueKind == JsonValueKind.Undefined && matches.Count > 0) best = matches[0];
            if (best.Value.ValueKind != JsonValueKind.Undefined) return Line(best.Name, best.Value);
        }
        if (data.TryGetProperty("other", out var other))
            foreach (var o in other.EnumerateObject())
                if (o.Name.Contains(query, StringComparison.OrdinalIgnoreCase)) return Line(o.Name, o.Value);
        if (data.TryGetProperty("items", out var items))
            foreach (var id in RustItems.Find(query))
                if (items.TryGetProperty(id.ToString(), out var item)) return Line(RustItems.Name(id), item);
        return null;
    }
}
