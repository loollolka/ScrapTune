using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ScrapTune.Core;

public enum TweakStatus { Applied, NotApplied, Partial, Unknown, NotNeeded }

/// <summary>Everything needed to undo one apply run.</summary>
public sealed class SysBackup
{
    public DateTime Created { get; set; } = DateTime.Now;
    public string Machine { get; set; } = Environment.MachineName;
    public List<string> Tweaks { get; set; } = new();
    public List<RegBackup> Registry { get; set; } = new();
    public List<ServiceBackup> Services { get; set; } = new();
    public string? PowerScheme { get; set; }
    public List<PowerValueBackup> PowerValues { get; set; } = new();
    public string? LaunchOptions { get; set; }
    public List<Cvar> ClientCfg { get; set; } = new();
    public bool? DefenderRealtime { get; set; }

    public void Remember(RegistryHive hive, string path, string name, string? label = null)
    {
        if (Registry.Any(r => r.Hive == hive && r.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return;
        var entry = RegBackup.Capture(hive, path, name);
        entry.Label = label;
        Registry.Add(entry);
    }
}

public sealed class RegBackup
{
    public RegistryHive Hive { get; set; }
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Which tweak this value belongs to, for showing what a restore will change.</summary>
    public string? Label { get; set; }
    public bool Existed { get; set; }
    public RegistryValueKind Kind { get; set; }
    public string? Text { get; set; }
    public string[]? Lines { get; set; }
    public long? Number { get; set; }

    public bool SameValue(RegBackup other) =>
        Existed == other.Existed && (!Existed || (Kind == other.Kind && Text == other.Text && Number == other.Number
            && (Lines ?? Array.Empty<string>()).SequenceEqual(other.Lines ?? Array.Empty<string>())));

    public static RegBackup Capture(RegistryHive hive, string path, string name)
    {
        var b = new RegBackup { Hive = hive, Path = path, Name = name };
        using var key = Reg.Open(hive, path, writable: false);
        var value = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (key == null || value == null) return b;
        b.Existed = true;
        b.Kind = key.GetValueKind(name);
        switch (value)
        {
            case string s: b.Text = s; break;
            case string[] a: b.Lines = a; break;
            case int i: b.Number = i; break;
            case long l: b.Number = l; break;
            case byte[] bytes: b.Text = Convert.ToBase64String(bytes); break;
        }
        return b;
    }

    public void Restore()
    {
        using var key = Reg.Open(Hive, Path, writable: true, create: Existed);
        if (key == null) return;
        if (!Existed)
        {
            key.DeleteValue(Name, throwOnMissingValue: false);
            return;
        }
        object data = Kind switch
        {
            RegistryValueKind.DWord => unchecked((int)(Number ?? 0)),
            RegistryValueKind.QWord => Number ?? 0,
            RegistryValueKind.MultiString => Lines ?? Array.Empty<string>(),
            RegistryValueKind.Binary => Convert.FromBase64String(Text ?? ""),
            _ => Text ?? "",
        };
        key.SetValue(Name, data, Kind);
    }
}

public sealed class ServiceBackup
{
    public string Name { get; set; } = "";
    public int Start { get; set; }
    public bool Delayed { get; set; }
}

public sealed class PowerValueBackup
{
    public string Scheme { get; set; } = "";
    public string Subgroup { get; set; } = "";
    public string Setting { get; set; } = "";
    public int Ac { get; set; }
    public int Dc { get; set; }
}

public static class Reg
{
    public static RegistryKey? Open(RegistryHive hive, string path, bool writable, bool create = false)
    {
        var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        return create && writable ? root.CreateSubKey(path, true) : root.OpenSubKey(path, writable);
    }

    public static object? Get(RegistryHive hive, string path, string name)
    {
        using var key = Open(hive, path, false);
        return key?.GetValue(name);
    }

    public static int? GetInt(RegistryHive hive, string path, string name) => Get(hive, path, name) switch
    {
        int i => i,
        long l => (int)l,
        string s when int.TryParse(s, out var v) => v,
        _ => null,
    };

    public static void Set(SysBackup backup, RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
    {
        backup.Remember(hive, path, name);
        using var key = Open(hive, path, writable: true, create: true)!;
        key.SetValue(name, value, kind);
    }
}

public abstract class SysTweak
{
    public abstract string Id { get; }
    public abstract string Title { get; }
    public abstract string Benefit { get; }
    public abstract string Details { get; }
    public virtual string? Warning => null;
    public virtual bool Recommended => true;
    public virtual bool NeedsReboot => false;
    public virtual bool NeedsSteamClosed => false;

    public abstract TweakStatus Detect();
    public virtual string StatusText(TweakStatus s) => s switch
    {
        TweakStatus.Applied => Loc.T("Применено", "Applied"),
        TweakStatus.NotApplied => Loc.T("Не применено", "Not applied"),
        TweakStatus.Partial => Loc.T("Применено частично", "Partly applied"),
        TweakStatus.NotNeeded => Loc.T("Не требуется", "Not needed"),
        _ => Loc.T("Не удалось определить", "Could not detect"),
    };

    public abstract void Apply(SysBackup backup);

    /// <summary>Records the current state of everything Apply would touch, without changing anything.</summary>
    public virtual void Capture(SysBackup backup) { }
}

static class RustExe
{
    public static string? Path => RustGame.ClientExe is { } p && File.Exists(p) ? p : null;
}

/// <summary>Per-application DirectX preferences (Settings → Display → Graphics).</summary>
static class GpuPrefs
{
    const string KeyPath = @"Software\Microsoft\DirectX\UserGpuPreferences";

    public static Dictionary<string, string> Read(string exe)
    {
        var raw = Reg.Get(RegistryHive.CurrentUser, KeyPath, exe) as string ?? "";
        return raw.Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => p.Length == 2)
            .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
    }

    public static void Capture(SysBackup backup)
    {
        if (RustExe.Path is { } exe) backup.Remember(RegistryHive.CurrentUser, KeyPath, exe, Loc.T("Настройки графики Windows для Rust", "Windows graphics settings for Rust"));
    }

    public static void Write(SysBackup backup, string exe, string name, string value)
    {
        var prefs = Read(exe);
        prefs[name] = value;
        Reg.Set(backup, RegistryHive.CurrentUser, KeyPath, exe, string.Concat(prefs.Select(p => $"{p.Key}={p.Value};")), RegistryValueKind.String);
    }
}

sealed class HagsTweak : SysTweak
{
    const string P = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";
    public override string Id => "hags";
    public override string Title => Loc.T("Отключить HAGS", "Turn off HAGS");
    public override string Benefit => Loc.T("Может поднять FPS в Rust, но снизить его в новых DX12-играх", "Can raise FPS in Rust, but lower it in new DX12 games");
    public override string Details => Loc.T("Аппаратное планирование GPU передаёт очередь кадров видеокарте. Rust использует старый конвейер рендера и обычно лучше работает с классическим планировщиком Windows.", "Hardware-accelerated GPU scheduling hands the frame queue to the video card. Rust uses an older render pipeline and usually runs better with the classic Windows scheduler.");
    public override string Warning => Loc.T("На видеокартах NVIDIA без HAGS не работает Smooth Motion и генерация кадров DLSS.", "On NVIDIA cards, Smooth Motion and DLSS frame generation do not work without HAGS.");
    public override bool Recommended => false;
    public override bool NeedsReboot => true;

    public override TweakStatus Detect() => Reg.GetInt(RegistryHive.LocalMachine, P, "HwSchMode") switch
    {
        1 => TweakStatus.Applied,
        2 => TweakStatus.NotApplied,
        _ => TweakStatus.Unknown,
    };

    public override void Apply(SysBackup b) => Reg.Set(b, RegistryHive.LocalMachine, P, "HwSchMode", 1, RegistryValueKind.DWord);
    public override void Capture(SysBackup b) => b.Remember(RegistryHive.LocalMachine, P, "HwSchMode", "HAGS");
}

sealed class GameModeTweak : SysTweak
{
    const string P = @"Software\Microsoft\GameBar";
    public override string Id => "gamemode";
    public override string Title => Loc.T("Включить игровой режим Windows", "Turn on Windows Game Mode");
    public override string Benefit => Loc.T("Ограничивает фоновые задачи во время игры, может убрать микрофризы", "Limits background tasks while you play; can remove micro-stutters");
    public override string Details => Loc.T("Game Mode меняет планирование ресурсов, когда активное окно — игра: обновления и фоновые задачи откладываются.", "Game Mode changes resource scheduling when the active window is a game: updates and background tasks are postponed.");

    public override TweakStatus Detect()
    {
        var v = Reg.GetInt(RegistryHive.CurrentUser, P, "AutoGameModeEnabled");
        return v == null || v != 0 ? TweakStatus.Applied : TweakStatus.NotApplied;
    }

    public override void Apply(SysBackup b)
    {
        Reg.Set(b, RegistryHive.CurrentUser, P, "AutoGameModeEnabled", 1, RegistryValueKind.DWord);
        Reg.Set(b, RegistryHive.CurrentUser, P, "AllowAutoGameMode", 1, RegistryValueKind.DWord);
    }

    public override void Capture(SysBackup b)
    {
        b.Remember(RegistryHive.CurrentUser, P, "AutoGameModeEnabled", Loc.T("Игровой режим", "Game Mode"));
        b.Remember(RegistryHive.CurrentUser, P, "AllowAutoGameMode", Loc.T("Игровой режим", "Game Mode"));
    }
}

sealed class ExclusiveFullscreenTweak : SysTweak
{
    const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    const string Flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    public override string Id => "exclusive";
    public override string Title => Loc.T("Убрать эксклюзивный полноэкранный режим", "Remove exclusive fullscreen");
    public override string Benefit => Loc.T("Rust официально не поддерживает эксклюзивный режим, с ним FPS ниже на 30–40%", "Rust does not officially support exclusive mode; with it FPS is 30–40% lower");
    public override string Details => Loc.T("Убирает флаг совместимости «Отключить оптимизацию во весь экран» у RustClient.exe и параметр запуска -window-mode exclusive.", "Removes the “Disable fullscreen optimizations” compatibility flag from RustClient.exe and the -window-mode exclusive launch option.");
    public override bool NeedsSteamClosed => LaunchArgs.Get(SteamLocator.GetLaunchOptions(), "window-mode") != null;

    static bool HasFlag(RegistryHive hive, string exe) =>
        (Reg.Get(hive, Layers, exe) as string ?? "").Contains(Flag, StringComparison.OrdinalIgnoreCase);

    public override TweakStatus Detect()
    {
        if (RustExe.Path is not { } exe) return TweakStatus.Unknown;
        bool flagged = HasFlag(RegistryHive.CurrentUser, exe) || HasFlag(RegistryHive.LocalMachine, exe);
        bool launch = string.Equals(LaunchArgs.Get(SteamLocator.GetLaunchOptions(), "window-mode"), "exclusive", StringComparison.OrdinalIgnoreCase);
        return flagged || launch ? TweakStatus.NotApplied : TweakStatus.Applied;
    }

    public override void Capture(SysBackup b)
    {
        if (RustExe.Path is not { } exe) return;
        b.Remember(RegistryHive.CurrentUser, Layers, exe, Loc.T("Флаг совместимости RustClient.exe", "RustClient.exe compatibility flag"));
        b.Remember(RegistryHive.LocalMachine, Layers, exe, Loc.T("Флаг совместимости RustClient.exe", "RustClient.exe compatibility flag"));
    }

    public override void Apply(SysBackup b)
    {
        var exe = RustExe.Path ?? throw new InvalidOperationException(Loc.T("Не найден RustClient.exe", "RustClient.exe not found"));
        foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine })
        {
            if (Reg.Get(hive, Layers, exe) is not string layers || !layers.Contains(Flag, StringComparison.OrdinalIgnoreCase)) continue;
            var cleaned = string.Join(' ', layers.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => !t.Equals(Flag, StringComparison.OrdinalIgnoreCase)));
            if (cleaned.Trim() is "" or "~")
            {
                b.Remember(hive, Layers, exe);
                using var key = Reg.Open(hive, Layers, true);
                key?.DeleteValue(exe, false);
            }
            else Reg.Set(b, hive, Layers, exe, cleaned, RegistryValueKind.String);
        }
        var options = SteamLocator.GetLaunchOptions();
        if (LaunchArgs.Get(options, "window-mode") != null)
        {
            b.LaunchOptions ??= options;
            SteamLocator.SetLaunchOptions(LaunchArgs.Remove(options, "window-mode"));
        }
    }
}

sealed class CpuAffinityTweak : SysTweak
{
    public override string Id => "affinity";
    public override string Title => Loc.T("Rust только на производительных ядрах", "Rust on performance cores only");
    public override string Benefit => Loc.T("На процессорах Intel с P- и E-ядрами может поднять FPS", "Can raise FPS on Intel CPUs with P- and E-cores");
    public override string Details => Loc.T("Включает встроенный в Rust автоподбор ядер (system.auto_cpu_affinity): игра не уходит на энергоэффективные E-ядра. На другие игры не влияет.", "Turns on Rust's built-in core selection (system.auto_cpu_affinity): the game stays off the efficiency E-cores. Other games are not affected.");

    public override TweakStatus Detect()
    {
        if (!Cpu.IsHybrid) return TweakStatus.NotNeeded;
        try
        {
            return ClientCfg.Same(RustGame.LoadClientCfg().Get("system.auto_cpu_affinity"), "True") ? TweakStatus.Applied : TweakStatus.NotApplied;
        }
        catch
        {
            return TweakStatus.Unknown;
        }
    }

    public override string StatusText(TweakStatus s) => s == TweakStatus.NotNeeded ? Loc.T("У процессора нет E-ядер", "The CPU has no E-cores") : base.StatusText(s);

    public override void Apply(SysBackup b)
    {
        var cfg = RustGame.LoadClientCfg();
        b.ClientCfg.Add(new Cvar("system.auto_cpu_affinity", cfg.Get("system.auto_cpu_affinity") ?? "False"));
        cfg.Set("system.auto_cpu_affinity", "True");
        RustGame.SaveClientCfg(cfg);
    }
}

sealed class PagefileTweak : SysTweak
{
    const string P = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";
    public override string Id => "pagefile";
    public override string Title => Loc.T("Подобрать файл подкачки", "Set up the page file");
    public override string Benefit => Loc.T("Меньше вылетов и фризов на ПК с 8–16 ГБ ОЗУ", "Fewer crashes and stutters on PCs with 8–16 GB RAM");
    public override string Details => Loc.T("Rust может занимать больше 16 ГБ памяти. Твик ставит файл подкачки на системном диске фиксированного размера: от 16 до 32 ГБ.", "Rust can use more than 16 GB of memory. The tweak sets a fixed-size page file on the system drive: from 16 to 32 GB.");
    public override bool NeedsReboot => true;

    static int TargetMb => Memory.TotalGb <= 17 ? 16384 : 0;

    public override TweakStatus Detect()
    {
        if (TargetMb == 0) return TweakStatus.NotNeeded;
        var files = Reg.Get(RegistryHive.LocalMachine, P, "PagingFiles") as string[];
        var first = files?.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f));
        if (first == null) return TweakStatus.NotApplied;
        var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2 && int.TryParse(parts[1], out var initial)) return initial >= TargetMb ? TweakStatus.Applied : TweakStatus.NotApplied;
        return TweakStatus.NotApplied; // "?:\pagefile.sys" — Windows decides the size itself
    }

    public override string StatusText(TweakStatus s) => s == TweakStatus.NotNeeded ? Loc.T("Памяти достаточно, Windows справится сама", "Enough memory; Windows will manage on its own") : base.StatusText(s);

    public override void Apply(SysBackup b)
    {
        var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        Reg.Set(b, RegistryHive.LocalMachine, P, "PagingFiles", new[] { $"{drive}pagefile.sys {TargetMb} {TargetMb * 2}" }, RegistryValueKind.MultiString);
    }

    public override void Capture(SysBackup b) => b.Remember(RegistryHive.LocalMachine, P, "PagingFiles", Loc.T("Файл подкачки", "Page file"));
}

static class PowerCfg
{
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    static readonly Regex Guid = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
    static readonly Regex Hex = new(@"0x([0-9a-fA-F]{8})");

    public static string? ActiveScheme() => Guid.Match(Shell.Run("powercfg", "/getactivescheme").Output) is { Success: true } m ? m.Value.ToLowerInvariant() : null;

    public static (int Ac, int Dc)? Query(string scheme, string sub, string setting)
    {
        var matches = Hex.Matches(Shell.Run("powercfg", $"/q {scheme} {sub} {setting}").Output);
        if (matches.Count < 2) return null;
        return (Convert.ToInt32(matches[^2].Groups[1].Value, 16), Convert.ToInt32(matches[^1].Groups[1].Value, 16));
    }

    public static void SetValue(string scheme, string sub, string setting, int ac, int dc)
    {
        Shell.Run("powercfg", $"/setacvalueindex {scheme} {sub} {setting} {ac}");
        Shell.Run("powercfg", $"/setdcvalueindex {scheme} {sub} {setting} {dc}");
        Shell.Run("powercfg", $"/setactive {scheme}");
    }
}

sealed class BalancedPowerTweak : SysTweak
{
    public override string Id => "power";
    public override string Title => Loc.T("Сбалансированная схема питания", "Balanced power plan");
    public override string Benefit => Loc.T("Высокие частоты CPU в игре и стабильная работа системы", "High CPU clocks in game and a stable system");
    public override string Details => Loc.T("Современные процессоры и Windows 11 лучше всего управляют частотами в сбалансированной схеме. «Максимальная производительность» часто мешает бусту.", "Modern CPUs and Windows 11 manage clocks best in the balanced plan. “Ultimate performance” often gets in the way of boost.");

    public override TweakStatus Detect() => PowerCfg.ActiveScheme() switch
    {
        null => TweakStatus.Unknown,
        PowerCfg.Balanced => TweakStatus.Applied,
        _ => TweakStatus.NotApplied,
    };

    public override void Apply(SysBackup b)
    {
        b.PowerScheme ??= PowerCfg.ActiveScheme();
        var r = Shell.Run("powercfg", $"/setactive {PowerCfg.Balanced}");
        if (r.ExitCode != 0) throw new InvalidOperationException(Loc.T("Схема питания заблокирована на этом ПК.", "The power plan is locked on this PC."));
    }

    public override void Capture(SysBackup b) => b.PowerScheme ??= PowerCfg.ActiveScheme();
}

sealed class PcieLpmTweak : SysTweak
{
    public override string Id => "pcielpm";
    public override string Title => Loc.T("Отключить энергосбережение PCIe", "Turn off PCIe power saving");
    public override string Benefit => Loc.T("Немного меньше задержки видеокарты и NVMe-диска", "Slightly lower latency for the video card and NVMe drive");
    public override string Details => Loc.T("PCI Express Link State Power Management переводит шину в экономичный режим и обратно. Твик выключает его в текущей схеме питания.", "PCI Express Link State Power Management puts the bus into a power-saving state and back. The tweak turns it off in the current power plan.");

    public override TweakStatus Detect()
    {
        var scheme = PowerCfg.ActiveScheme();
        if (scheme == null) return TweakStatus.Unknown;
        var v = PowerCfg.Query(scheme, "SUB_PCIEXPRESS", "ASPM");
        if (v == null) return TweakStatus.Unknown;
        return v.Value.Ac == 0 && v.Value.Dc == 0 ? TweakStatus.Applied : v.Value.Ac == 0 ? TweakStatus.Partial : TweakStatus.NotApplied;
    }

    public override void Apply(SysBackup b)
    {
        var scheme = PowerCfg.ActiveScheme() ?? throw new InvalidOperationException(Loc.T("Не удалось определить схему питания", "Could not detect the power plan"));
        Capture(b);
        PowerCfg.SetValue(scheme, "SUB_PCIEXPRESS", "ASPM", 0, 0);
    }

    public override void Capture(SysBackup b)
    {
        if (PowerCfg.ActiveScheme() is not { } scheme || b.PowerValues.Any(p => p.Scheme == scheme && p.Setting == "ASPM")) return;
        if (PowerCfg.Query(scheme, "SUB_PCIEXPRESS", "ASPM") is { } old)
            b.PowerValues.Add(new PowerValueBackup { Scheme = scheme, Subgroup = "SUB_PCIEXPRESS", Setting = "ASPM", Ac = old.Ac, Dc = old.Dc });
    }
}

sealed class ServicesTweak : SysTweak
{
    public static readonly (string Name, string Title)[] List =
    {
        ("DiagTrack", Loc.T("Телеметрия Windows", "Windows telemetry")),
        ("dmwappushservice", Loc.T("Маршрутизация push-сообщений WAP", "WAP push message routing")),
        ("MapsBroker", Loc.T("Диспетчер скачанных карт", "Downloaded maps manager")),
        ("lfsvc", Loc.T("Геолокация", "Geolocation")),
        ("RetailDemo", Loc.T("Демо-режим для магазинов", "Retail demo mode")),
        ("Fax", Loc.T("Факс", "Fax")),
        ("RemoteRegistry", Loc.T("Удалённый реестр", "Remote registry")),
        ("WerSvc", Loc.T("Отчёты об ошибках Windows", "Windows error reporting")),
        ("wisvc", Loc.T("Программа предварительной оценки Windows", "Windows Insider program")),
        ("WpcMonSvc", Loc.T("Родительский контроль", "Parental controls")),
        ("PhoneSvc", Loc.T("Телефония", "Telephony")),
        ("TrkWks", Loc.T("Отслеживание изменившихся связей", "Distributed link tracking")),
        ("PcaSvc", Loc.T("Помощник по совместимости программ", "Program compatibility assistant")),
        ("diagnosticshub.standardcollector.service", Loc.T("Сборщик стандартного концентратора диагностики", "Diagnostics hub standard collector")),
        ("SEMgrSvc", Loc.T("Платежи и NFC", "Payments and NFC")),
        ("AJRouter", Loc.T("Маршрутизатор AllJoyn", "AllJoyn router")),
    };

    public override string Id => "services";
    public override string Title => Loc.T("Отключить ненужные службы", "Turn off unneeded services");
    public override string Benefit => Loc.T("Меньше фоновой нагрузки на CPU и диск", "Less background load on the CPU and disk");
    public override string Details => Loc.T("Отключает автозапуск служб, которыми почти никто не пользуется: ", "Turns off autostart for services almost nobody uses: ") + string.Join(", ", List.Select(s => s.Title)) + Loc.T(". Службы Xbox, печати и поиска не трогаются.", ". Xbox, printing and search services are left alone.");

    static string KeyOf(string name) => $@"SYSTEM\CurrentControlSet\Services\{name}";

    static IEnumerable<string> Installed => List.Select(s => s.Name).Where(n => Reg.GetInt(RegistryHive.LocalMachine, KeyOf(n), "Start") != null);

    public override TweakStatus Detect()
    {
        var installed = Installed.ToList();
        if (installed.Count == 0) return TweakStatus.NotNeeded;
        int disabled = installed.Count(n => Reg.GetInt(RegistryHive.LocalMachine, KeyOf(n), "Start") == 4);
        return disabled == installed.Count ? TweakStatus.Applied : disabled == 0 ? TweakStatus.NotApplied : TweakStatus.Partial;
    }

    public override void Apply(SysBackup b)
    {
        var failed = new List<string>();
        foreach (var name in Installed)
        {
            var start = Reg.GetInt(RegistryHive.LocalMachine, KeyOf(name), "Start") ?? 3;
            if (start == 4) continue;
            b.Services.Add(new ServiceBackup { Name = name, Start = start, Delayed = Reg.GetInt(RegistryHive.LocalMachine, KeyOf(name), "DelayedAutostart") == 1 });
            Shell.Run("sc", $"stop \"{name}\"");
            if (Shell.Run("sc", $"config \"{name}\" start= disabled").ExitCode != 0) failed.Add(name);
        }
        if (failed.Count > 0) throw new InvalidOperationException(Loc.T("Не удалось отключить: ", "Could not turn off: ") + string.Join(", ", failed));
    }

    public override void Capture(SysBackup b)
    {
        foreach (var name in Installed)
        {
            if (b.Services.Any(s => s.Name == name)) continue;
            b.Services.Add(new ServiceBackup
            {
                Name = name,
                Start = Reg.GetInt(RegistryHive.LocalMachine, KeyOf(name), "Start") ?? 3,
                Delayed = Reg.GetInt(RegistryHive.LocalMachine, KeyOf(name), "DelayedAutostart") == 1,
            });
        }
    }

    public static string TitleOf(string name) => List.FirstOrDefault(s => s.Name == name).Title ?? name;

    public static void Restore(ServiceBackup s)
    {
        var mode = s.Start switch { 2 => s.Delayed ? "delayed-auto" : "auto", 3 => "demand", 4 => "disabled", _ => "demand" };
        Shell.Run("sc", $"config \"{s.Name}\" start= {mode}");
    }
}

sealed class HvciTweak : SysTweak
{
    const string P = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    public override string Id => "hvci";
    public override string Title => Loc.T("Отключить изоляцию ядра (HVCI)", "Turn off core isolation (HVCI)");
    public override string Benefit => Loc.T("Меньше нагрузка на CPU, выше FPS на слабых процессорах", "Less CPU load, higher FPS on weak CPUs");
    public override string Details => Loc.T("Целостность памяти защищает ядро Windows от вредоносного кода, но работает через гипервизор и отнимает часть производительности.", "Memory integrity protects the Windows kernel from malicious code, but it runs through a hypervisor and costs some performance.");
    public override string Warning => Loc.T("Снижает защиту ПК. Некоторые античиты (например, Vanguard, FACEIT) требуют включённый HVCI.", "Lowers PC protection. Some anti-cheats (for example Vanguard, FACEIT) require HVCI to be on.");
    public override bool Recommended => false;
    public override bool NeedsReboot => true;

    public override TweakStatus Detect() => Reg.GetInt(RegistryHive.LocalMachine, P, "Enabled") == 1 ? TweakStatus.NotApplied : TweakStatus.Applied;

    public override void Apply(SysBackup b) => Reg.Set(b, RegistryHive.LocalMachine, P, "Enabled", 0, RegistryValueKind.DWord);
    public override void Capture(SysBackup b) => b.Remember(RegistryHive.LocalMachine, P, "Enabled", Loc.T("Изоляция ядра (HVCI)", "Core isolation (HVCI)"));
}

sealed class DefenderTweak : SysTweak
{
    public override string Id => "defender";
    public override string Title => Loc.T("Отключить защиту Defender в реальном времени", "Turn off Defender real-time protection");
    public override string Benefit => Loc.T("Меньше фоновых проверок файлов во время игры", "Fewer background file scans while you play");
    public override string Details => Loc.T("Defender проверяет каждый открываемый файл. Твик выключает проверку в реальном времени. Если включена «Защита от подделки», Windows не даст это сделать — выключите её вручную в «Безопасность Windows».", "Defender scans every file that is opened. The tweak turns off real-time scanning. If “Tamper Protection” is on, Windows will not allow it; turn it off manually in “Windows Security”.");
    public override string Warning => Loc.T("ПК остаётся без антивирусной защиты. Windows может сама включить её снова через какое-то время.", "The PC is left without antivirus protection. Windows may turn it back on by itself after a while.");
    public override bool Recommended => false;

    public override TweakStatus Detect()
    {
        var r = Shell.PowerShell("(Get-MpComputerStatus).RealTimeProtectionEnabled", 30_000);
        return r.Output.Trim() switch
        {
            var o when o.Contains("False", StringComparison.OrdinalIgnoreCase) => TweakStatus.Applied,
            var o when o.Contains("True", StringComparison.OrdinalIgnoreCase) => TweakStatus.NotApplied,
            _ => TweakStatus.Unknown,
        };
    }

    public override void Apply(SysBackup b)
    {
        b.DefenderRealtime ??= Detect() == TweakStatus.NotApplied;
        Shell.PowerShell("Set-MpPreference -DisableRealtimeMonitoring $true", 30_000);
        if (Detect() != TweakStatus.Applied) throw new InvalidOperationException(Loc.T("Windows не разрешила выключить защиту. Отключите «Защиту от подделки» в «Безопасность Windows» и повторите.", "Windows did not allow turning protection off. Turn off “Tamper Protection” in “Windows Security” and try again."));
    }

    public override void Capture(SysBackup b) => b.DefenderRealtime ??= Detect() switch
    {
        TweakStatus.NotApplied => true,
        TweakStatus.Applied => false,
        _ => null,
    };
}

sealed class GameBarTweak : SysTweak
{
    public override string Id => "gamebar";
    public override string Title => Loc.T("Отключить Xbox Game Bar и запись", "Turn off Xbox Game Bar and recording");
    public override string Benefit => Loc.T("Меньше фоновой нагрузки и конфликтов с оверлеями", "Less background load and fewer overlay conflicts");
    public override string Details => Loc.T("Отключает оверлей Game Bar (Win+G) и фоновую запись игр Game DVR.", "Turns off the Game Bar overlay (Win+G) and Game DVR background recording.");

    public override TweakStatus Detect()
    {
        var capture = Reg.GetInt(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
        var dvr = Reg.GetInt(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled");
        var nexus = Reg.GetInt(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled");
        int off = new[] { capture, dvr, nexus }.Count(v => v == 0);
        return off == 3 ? TweakStatus.Applied : off == 0 ? TweakStatus.NotApplied : TweakStatus.Partial;
    }

    public override void Apply(SysBackup b)
    {
        Reg.Set(b, RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, RegistryValueKind.DWord);
        Reg.Set(b, RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", 0, RegistryValueKind.DWord);
        Reg.Set(b, RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", 0, RegistryValueKind.DWord);
    }

    public override void Capture(SysBackup b)
    {
        b.Remember(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", "Xbox Game Bar");
        b.Remember(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", "Xbox Game Bar");
        b.Remember(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "UseNexusForGameBarEnabled", "Xbox Game Bar");
    }
}

sealed class GcBufferTweak : SysTweak
{
    public override string Id => "gcbuffer";
    public override string Title => Loc.T("Подобрать GC Buffer для Rust", "Set GC Buffer for Rust");
    public override string Benefit => Loc.T("Реже долгие фризы от очистки памяти", "Fewer long stutters from memory cleanup");
    public override string Details => Loc.T("Чем больше буфер сборщика мусора, тем реже игра останавливается на очистку. Размер подбирается по объёму ОЗУ: до 12 ГБ — 1024, до 24 ГБ — 2048, больше — 4096.", "The bigger the garbage collector buffer, the less often the game pauses to clean up. The size depends on RAM: up to 12 GB is 1024, up to 24 GB is 2048, more is 4096.");

    static int Target => Memory.TotalGb switch { < 12 => 1024, < 24 => 2048, _ => 4096 };

    public override TweakStatus Detect()
    {
        try
        {
            var v = RustGame.LoadClientCfg().Get("gc.buffer");
            return int.TryParse(v, out var n) ? (n >= Target ? TweakStatus.Applied : TweakStatus.NotApplied) : TweakStatus.Unknown;
        }
        catch
        {
            return TweakStatus.Unknown;
        }
    }

    public override string StatusText(TweakStatus s) => s == TweakStatus.NotApplied ? Loc.T($"Меньше рекомендуемого ({Target})", $"Below the recommended ({Target})") : base.StatusText(s);

    public override void Apply(SysBackup b)
    {
        var cfg = RustGame.LoadClientCfg();
        b.ClientCfg.Add(new Cvar("gc.buffer", cfg.Get("gc.buffer") ?? "256"));
        cfg.Set("gc.buffer", Target.ToString());
        RustGame.SaveClientCfg(cfg);
    }
}

sealed class WindowedOptimizationsTweak : SysTweak
{
    public override string Id => "windowedopt";
    public override string Title => Loc.T("Отключить оптимизации для оконных игр", "Turn off optimizations for windowed games");
    public override string Benefit => Loc.T("Ровнее FPS в Rust на Windows 11 24H2 и новее", "Smoother FPS in Rust on Windows 11 24H2 and newer");
    public override string Details => Loc.T("С 24H2 Windows сама переводит DX11-игры в окне без рамки на другой способ вывода кадров, и у части игроков FPS начинает скакать. Твик выключает это только для Rust.", "Since 24H2, Windows switches DX11 games in borderless windows to another way of presenting frames, and for some players FPS starts jumping. The tweak turns this off for Rust only.");
    public override bool Recommended => Environment.OSVersion.Version.Build >= 26100;

    public override TweakStatus Detect()
    {
        if (RustExe.Path is not { } exe) return TweakStatus.Unknown;
        return GpuPrefs.Read(exe).TryGetValue("SwapEffectUpgradeEnable", out var v) && v == "0" ? TweakStatus.Applied : TweakStatus.NotApplied;
    }

    public override void Apply(SysBackup b) =>
        GpuPrefs.Write(b, RustExe.Path ?? throw new InvalidOperationException(Loc.T("Не найден RustClient.exe", "RustClient.exe not found")), "SwapEffectUpgradeEnable", "0");

    public override void Capture(SysBackup b) => GpuPrefs.Capture(b);
}

sealed class MpoTweak : SysTweak
{
    const string P = @"SOFTWARE\Microsoft\Windows\Dwm";
    public override string Id => "mpo";
    public override string Title => Loc.T("Отключить MPO", "Turn off MPO");
    public override string Benefit => Loc.T("Может убрать мерцание и скачки FPS", "Can remove flicker and FPS jumps");
    public override string Details => Loc.T("Multiplane Overlay выводит игру поверх рабочего стола аппаратно и может переключать способ вывода прямо во время игры. Отключение через реестр раньше советовала сама NVIDIA.", "Multiplane Overlay shows the game over the desktop in hardware and can switch the output method right during play. NVIDIA itself used to advise turning it off through the registry.");
    public override bool NeedsReboot => true;

    public override TweakStatus Detect() => Reg.GetInt(RegistryHive.LocalMachine, P, "OverlayTestMode") == 5 ? TweakStatus.Applied : TweakStatus.NotApplied;

    public override void Apply(SysBackup b) => Reg.Set(b, RegistryHive.LocalMachine, P, "OverlayTestMode", 5, RegistryValueKind.DWord);
    public override void Capture(SysBackup b) => b.Remember(RegistryHive.LocalMachine, P, "OverlayTestMode", "MPO");
}

sealed class DiscreteGpuTweak : SysTweak
{
    public override string Id => "dgpu";
    public override string Title => Loc.T("Rust на дискретной видеокарте", "Rust on the discrete video card");
    public override string Benefit => Loc.T("На ноутбуках игра не уйдёт на встроенную графику", "On laptops the game will not move to integrated graphics");
    public override string Details => Loc.T("Ставит Rust «Высокую производительность» в настройках графики Windows. Если дискретная видеокарта выключена в утилите ноутбука (Armoury Crate, MSI Center, Lenovo Vantage), включите там режим «Производительность».", "Sets Rust to “High performance” in Windows graphics settings. If the discrete card is turned off in the laptop utility (Armoury Crate, MSI Center, Lenovo Vantage), switch it to “Performance” mode there.");

    public override TweakStatus Detect()
    {
        if (RustExe.Path is not { } exe) return TweakStatus.Unknown;
        if (HardwareInfo.Gpus.Count < 2) return TweakStatus.NotNeeded;
        return GpuPrefs.Read(exe).TryGetValue("GpuPreference", out var v) && v == "2" ? TweakStatus.Applied : TweakStatus.NotApplied;
    }

    public override string StatusText(TweakStatus s) => s == TweakStatus.NotNeeded ? Loc.T("Видеокарта одна", "Only one video card") : base.StatusText(s);

    public override void Apply(SysBackup b) =>
        GpuPrefs.Write(b, RustExe.Path ?? throw new InvalidOperationException(Loc.T("Не найден RustClient.exe", "RustClient.exe not found")), "GpuPreference", "2");

    public override void Capture(SysBackup b) => GpuPrefs.Capture(b);
}

public static class SysTweaks
{
    // Power plan goes before PCIe LPM, which edits the then-active plan.
    public static readonly SysTweak[] All =
    {
        new GameModeTweak(), new ExclusiveFullscreenTweak(), new CpuAffinityTweak(), new PagefileTweak(),
        new BalancedPowerTweak(), new PcieLpmTweak(), new ServicesTweak(), new GameBarTweak(), new GcBufferTweak(),
        new WindowedOptimizationsTweak(), new MpoTweak(), new DiscreteGpuTweak(), new HagsTweak(), new HvciTweak(), new DefenderTweak(),
    };

    static string BackupDir => AppPaths.Ensure(Path.Combine(AppPaths.Backups, "windows"));

    public static void SaveBackup(SysBackup backup) =>
        JsonStore.Save(Path.Combine(BackupDir, $"{backup.Created:yyyyMMdd-HHmmss}.json"), backup);

    public static List<(string File, SysBackup Backup)> ListBackups() =>
        Directory.GetFiles(BackupDir, "*.json").OrderByDescending(f => f)
            .Select(f => (f, JsonStore.Load<SysBackup>(f))).ToList();

    /// <summary>Undoes one backup. Returns the list of steps that failed.</summary>
    public static List<string> Restore(SysBackup b)
    {
        if (!string.Equals(b.Machine, Environment.MachineName, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(Loc.T("Копия сделана на другом компьютере.", "The backup was made on another computer."));
        var failed = new List<string>();
        void Try(string what, Action action)
        {
            try { action(); }
            catch (Exception e) { Log.Error($"restore {what}", e); failed.Add(what); }
        }

        foreach (var r in Enumerable.Reverse(b.Registry)) Try($@"{r.Path}\{r.Name}", r.Restore);
        foreach (var s in b.Services) Try(Loc.T($"служба {s.Name}", $"service {s.Name}"), () => ServicesTweak.Restore(s));
        if (b.PowerScheme != null) Try(Loc.T("схема питания", "power plan"), () => Shell.Run("powercfg", $"/setactive {b.PowerScheme}"));
        foreach (var p in b.PowerValues) Try("PCIe LPM", () => PowerCfg.SetValue(p.Scheme, p.Subgroup, p.Setting, p.Ac, p.Dc));
        if (b.LaunchOptions != null) Try(Loc.T("параметры запуска Steam", "Steam launch options"), () => SteamLocator.SetLaunchOptions(b.LaunchOptions));
        if (b.DefenderRealtime == true) Try("Defender", () => Shell.PowerShell("Set-MpPreference -DisableRealtimeMonitoring $false", 30_000));
        if (b.ClientCfg.Count > 0)
        {
            Try("client.cfg", () =>
            {
                var cfg = RustGame.LoadClientCfg();
                foreach (var c in b.ClientCfg) cfg.Set(c.Name, c.Value);
                RustGame.SaveClientCfg(cfg);
            });
        }
        return failed;
    }
}

public static class Memory
{
    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    static MemoryStatusEx Status()
    {
        var s = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref s);
        return s;
    }

    public static double TotalGb => Status().TotalPhys / 1024d / 1024 / 1024;
    public static double UsedGb => (Status().TotalPhys - Status().AvailPhys) / 1024d / 1024 / 1024;
}

public static class Cpu
{
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

    /// <summary>True when the CPU has cores of more than one efficiency class (Intel P/E cores).</summary>
    public static bool IsHybrid
    {
        get
        {
            const int RelationProcessorCore = 0;
            uint length = 0;
            GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
            if (length == 0) return false;
            var buffer = Marshal.AllocHGlobal((int)length);
            try
            {
                if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length)) return false;
                var classes = new HashSet<byte>();
                int offset = 0;
                while (offset < length)
                {
                    // SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX: Relationship (4), Size (4), PROCESSOR_RELATIONSHIP { Flags (1), EfficiencyClass (1), ... }
                    int size = Marshal.ReadInt32(buffer, offset + 4);
                    classes.Add(Marshal.ReadByte(buffer, offset + 9));
                    if (size <= 0) break;
                    offset += size;
                }
                return classes.Count > 1;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }
}
