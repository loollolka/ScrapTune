using System.Text.Json.Serialization;

namespace ScrapTune.Core;

/// <summary>A one-click snapshot of everything ScrapTune can change: game configs, Steam launch options and Windows settings.</summary>
public sealed class RestorePoint
{
    public string Id { get; set; } = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
    public string Name { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;
    public bool Auto { get; set; }
    public string Machine { get; set; } = Environment.MachineName;
    public bool HasClientCfg { get; set; }
    public bool HasKeysCfg { get; set; }
    /// <summary>Null when Steam wasn't found at the time of the snapshot.</summary>
    public string? LaunchOptions { get; set; }
    public SysBackup Windows { get; set; } = new();

    [JsonIgnore] public string Folder => Path.Combine(RestorePoints.Root, Id);
    [JsonIgnore] public string Title => $"{Name} · {Created:g}";

    [JsonIgnore]
    public string Contents
    {
        get
        {
            var parts = new List<string>();
            if (HasClientCfg) parts.Add(Loc.T("настройки игры", "game settings"));
            if (HasKeysCfg) parts.Add(Loc.T("бинды", "binds"));
            if (LaunchOptions != null) parts.Add(Loc.T("параметры запуска Steam", "Steam launch options"));
            int windows = Windows.Registry.Count + Windows.Services.Count + (Windows.PowerScheme != null ? 1 : 0) + Windows.PowerValues.Count;
            if (windows > 0) parts.Add(Loc.T($"Windows ({windows} парам.)", $"Windows ({windows} settings)"));
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>What a restore would change compared to the current state.</summary>
public sealed class RestoreDiff
{
    public List<string> ClientCfg { get; } = new();
    public List<string> Binds { get; } = new();
    public string? LaunchFrom { get; set; }
    public string? LaunchTo { get; set; }
    public List<string> Windows { get; } = new();
    public SysBackup WindowsToRestore { get; } = new();
    public bool OtherMachine { get; set; }

    public bool HasWindows => WindowsToRestore.Registry.Count + WindowsToRestore.Services.Count + WindowsToRestore.PowerValues.Count > 0
        || WindowsToRestore.PowerScheme != null || WindowsToRestore.DefenderRealtime == true;

    public bool IsEmpty => ClientCfg.Count == 0 && Binds.Count == 0 && LaunchTo == null && !HasWindows;

    public string Describe(int maxLines = 12)
    {
        if (IsEmpty) return Loc.T("Текущие настройки совпадают с этой точкой — откатывать нечего.", "Current settings match this point; there is nothing to roll back.");
        var lines = new List<string>();
        void Section(string title, List<string> items)
        {
            if (items.Count == 0) return;
            lines.Add($"{title} ({items.Count}):");
            lines.AddRange(items.Take(maxLines).Select(i => "   " + i));
            if (items.Count > maxLines) lines.Add(Loc.T($"   …и ещё {items.Count - maxLines}", $"   …and {items.Count - maxLines} more"));
        }
        Section(Loc.T("Настройки игры", "Game settings"), ClientCfg);
        Section(Loc.T("Бинды", "Binds"), Binds);
        if (LaunchTo != null) lines.Add(Loc.T($"Параметры запуска Steam: «{LaunchFrom}» → «{LaunchTo}»", $"Steam launch options: “{LaunchFrom}” → “{LaunchTo}”"));
        Section("Windows", Windows);
        if (OtherMachine) lines.Add(Loc.T("Настройки Windows сохранены на другом компьютере и откатываться не будут.", "Windows settings were saved on another computer and will not be rolled back."));
        return string.Join("\n", lines);
    }
}

public static class RestorePoints
{
    public static string Root => AppPaths.Ensure(Path.Combine(AppPaths.Roaming, "restore-points"));

    static string MetaFile(string folder) => Path.Combine(folder, "point.json");

    public static SysBackup CaptureWindows()
    {
        var b = new SysBackup();
        foreach (var tweak in SysTweaks.All)
        {
            try { tweak.Capture(b); }
            catch (Exception e) { Log.Error($"capture {tweak.Id}", e); }
        }
        return b;
    }

    public static RestorePoint Create(string name, bool auto = false)
    {
        var p = new RestorePoint { Name = name, Auto = auto };
        Directory.CreateDirectory(p.Folder);
        if (RustGame.ClientCfgPath is { } client && File.Exists(client))
        {
            File.Copy(client, Path.Combine(p.Folder, "client.cfg"));
            p.HasClientCfg = true;
        }
        if (RustGame.KeysCfgPath is { } keys && File.Exists(keys))
        {
            File.Copy(keys, Path.Combine(p.Folder, "keys.cfg"));
            p.HasKeysCfg = true;
        }
        try
        {
            if (SteamLocator.SteamPath != null) p.LaunchOptions = SteamLocator.GetLaunchOptions();
        }
        catch (Exception e)
        {
            Log.Error("restore point launch options", e);
        }
        p.Windows = CaptureWindows();
        JsonStore.Save(MetaFile(p.Folder), p);
        Log.Write($"restore point created: {p.Title}");
        return p;
    }

    public static List<RestorePoint> List() =>
        Directory.GetDirectories(Root)
            .Where(d => File.Exists(MetaFile(d)))
            .Select(d => JsonStore.Load<RestorePoint>(MetaFile(d)))
            .OrderByDescending(p => p.Created)
            .ToList();

    public static void Rename(RestorePoint p, string name)
    {
        p.Name = name;
        JsonStore.Save(MetaFile(p.Folder), p);
    }

    public static void Delete(RestorePoint p) => Directory.Delete(p.Folder, recursive: true);

    public static RestoreDiff Diff(RestorePoint p)
    {
        var d = new RestoreDiff();

        if (p.HasClientCfg && RustGame.ClientCfgPath is { } client && File.Exists(client))
        {
            var saved = ClientCfg.Load(Path.Combine(p.Folder, "client.cfg"));
            var now = ClientCfg.Load(client);
            foreach (var (key, value) in saved.Values)
            {
                var current = now.Get(key);
                if (!ClientCfg.Same(current, value)) d.ClientCfg.Add($"{key}: {current ?? "—"} → {value}");
            }
        }

        if (p.HasKeysCfg && RustGame.KeysCfgPath is { } keys && File.Exists(keys))
        {
            static HashSet<string> Lines(string path) =>
                KeysCfg.Parse(File.ReadAllText(path)).Select(b => $"{b.Key} → {b.Command}").ToHashSet(StringComparer.OrdinalIgnoreCase);
            var saved = Lines(Path.Combine(p.Folder, "keys.cfg"));
            var now = Lines(keys);
            d.Binds.AddRange(saved.Except(now).Select(b => Loc.T("вернётся: ", "will return: ") + b));
            d.Binds.AddRange(now.Except(saved).Select(b => Loc.T("уберётся: ", "will be removed: ") + b));
        }

        if (p.LaunchOptions != null && SteamLocator.SteamPath != null)
        {
            var now = SteamLocator.GetLaunchOptions();
            if (now.Trim() != p.LaunchOptions.Trim())
            {
                d.LaunchFrom = now;
                d.LaunchTo = p.LaunchOptions;
            }
        }

        if (!string.Equals(p.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
        {
            d.OtherMachine = true;
            return d;
        }

        var labels = new List<string>();
        foreach (var saved in p.Windows.Registry)
        {
            var current = RegBackup.Capture(saved.Hive, saved.Path, saved.Name);
            if (saved.SameValue(current)) continue;
            d.WindowsToRestore.Registry.Add(saved);
            labels.Add(saved.Label ?? $@"{saved.Path}\{saved.Name}");
        }
        foreach (var saved in p.Windows.Services)
        {
            var key = $@"SYSTEM\CurrentControlSet\Services\{saved.Name}";
            var start = Reg.GetInt(Microsoft.Win32.RegistryHive.LocalMachine, key, "Start");
            if (start == null) continue; // service no longer exists
            var delayed = Reg.GetInt(Microsoft.Win32.RegistryHive.LocalMachine, key, "DelayedAutostart") == 1;
            if (start == saved.Start && delayed == saved.Delayed) continue;
            d.WindowsToRestore.Services.Add(saved);
            labels.Add(Loc.T("Служба: ", "Service: ") + ServicesTweak.TitleOf(saved.Name));
        }
        if (p.Windows.PowerScheme != null && PowerCfg.ActiveScheme() is { } scheme && scheme != p.Windows.PowerScheme)
        {
            d.WindowsToRestore.PowerScheme = p.Windows.PowerScheme;
            labels.Add(Loc.T("Схема питания", "Power plan"));
        }
        foreach (var saved in p.Windows.PowerValues)
        {
            var current = PowerCfg.Query(saved.Scheme, saved.Subgroup, saved.Setting);
            if (current != null && current.Value.Ac == saved.Ac && current.Value.Dc == saved.Dc) continue;
            d.WindowsToRestore.PowerValues.Add(saved);
            labels.Add(Loc.T("Энергосбережение PCIe", "PCIe power saving"));
        }
        if (p.Windows.DefenderRealtime == true)
        {
            var b = new SysBackup();
            SysTweaks.All.OfType<DefenderTweak>().First().Capture(b);
            if (b.DefenderRealtime == false)
            {
                d.WindowsToRestore.DefenderRealtime = true;
                labels.Add(Loc.T("Защита Defender в реальном времени", "Defender real-time protection"));
            }
        }
        d.Windows.AddRange(labels.Distinct());
        return d;
    }

    /// <summary>Puts back only what differs. Returns the steps that failed.</summary>
    public static List<string> Restore(RestorePoint p, RestoreDiff d)
    {
        var failed = new List<string>();
        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Log.Error($"restore point {what}", e); failed.Add($"{what}: {e.Message}"); }
        }

        if (d.ClientCfg.Count > 0)
        {
            Try(Loc.T("настройки игры", "game settings"), () =>
            {
                BackupStore.SaveCopy(RustGame.ClientCfgPath!, "client");
                File.Copy(Path.Combine(p.Folder, "client.cfg"), RustGame.ClientCfgPath!, overwrite: true);
            });
        }
        if (d.Binds.Count > 0)
        {
            Try(Loc.T("бинды", "binds"), () =>
            {
                BackupStore.SaveCopy(RustGame.KeysCfgPath!, "keys");
                File.Copy(Path.Combine(p.Folder, "keys.cfg"), RustGame.KeysCfgPath!, overwrite: true);
            });
        }
        if (d.LaunchTo != null) Try(Loc.T("параметры запуска Steam", "Steam launch options"), () => SteamLocator.SetLaunchOptions(d.LaunchTo));
        if (d.HasWindows) Try("Windows", () => failed.AddRange(SysTweaks.Restore(d.WindowsToRestore)));
        Log.Write($"restore point applied: {p.Title}, failed: {failed.Count}");
        return failed;
    }
}
