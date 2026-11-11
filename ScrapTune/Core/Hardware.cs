using System.Management;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace ScrapTune.Core;

public sealed record GpuInfo(string Name, string Driver);
public sealed record RamModule(double Gb, int RatedMhz, int ConfiguredMhz, int Type);
public sealed record DiskCheck(string Drive, string Role, bool IsHdd, double FreePercent);

public static class HardwareInfo
{
    static List<GpuInfo>? _gpus;

    static IEnumerable<ManagementObject> Query(string wql, string scope = @"root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, wql);
        foreach (ManagementObject mo in searcher.Get()) yield return mo;
    }

    public static string CpuName =>
        Query("SELECT Name FROM Win32_Processor").Select(m => m["Name"]?.ToString()?.Trim()).FirstOrDefault() ?? Loc.T("Неизвестный процессор", "Unknown processor");

    public static List<GpuInfo> Gpus => _gpus ??= Query("SELECT Name, DriverVersion FROM Win32_VideoController")
        .Select(m => new GpuInfo(m["Name"]?.ToString() ?? "?", m["DriverVersion"]?.ToString() ?? ""))
        .Where(g => !g.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) && !g.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
        .ToList();

    public static List<RamModule> RamModules => Query("SELECT Capacity, Speed, ConfiguredClockSpeed, SMBIOSMemoryType FROM Win32_PhysicalMemory")
        .Select(m => new RamModule(
            Convert.ToDouble(m["Capacity"] ?? 0) / 1024 / 1024 / 1024,
            Convert.ToInt32(m["Speed"] ?? 0),
            Convert.ToInt32(m["ConfiguredClockSpeed"] ?? 0),
            Convert.ToInt32(m["SMBIOSMemoryType"] ?? 0)))
        .ToList();

    public static string OsName
    {
        get
        {
            var key = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
            var name = Registry.GetValue(key, "ProductName", "Windows") as string ?? "Windows";
            var build = Environment.OSVersion.Version.Build;
            if (build >= 22000) name = name.Replace("Windows 10", "Windows 11");
            var display = Registry.GetValue(key, "DisplayVersion", "") as string;
            return Loc.T($"{name} {display} (сборка {build})", $"{name} {display} (build {build})").Replace("  ", " ");
        }
    }

    /// <summary>Is the disk holding this path a spinning HDD? Null when Windows can't tell.</summary>
    public static bool? IsHdd(string path)
    {
        try
        {
            var letter = Path.GetPathRoot(path)?.TrimEnd('\\', ':');
            if (string.IsNullOrEmpty(letter)) return null;
            const string scope = @"root\Microsoft\Windows\Storage";
            var disk = Query($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter='{letter}'", scope)
                .Select(m => m["DiskNumber"]?.ToString()).FirstOrDefault();
            if (disk == null) return null;
            var media = Query($"SELECT MediaType FROM MSFT_PhysicalDisk WHERE DeviceId='{disk}'", scope)
                .Select(m => Convert.ToInt32(m["MediaType"] ?? 0)).FirstOrDefault();
            return media switch { 3 => true, 4 => false, _ => null };
        }
        catch (Exception e)
        {
            Log.Error("IsHdd", e);
            return null;
        }
    }

    public static List<DiskCheck> Disks()
    {
        var list = new List<DiskCheck>();
        var system = Path.GetPathRoot(Environment.SystemDirectory)!;
        list.Add(Check(system, "Windows"));
        if (RustGame.Folder is { } rust && Directory.Exists(rust))
        {
            var root = Path.GetPathRoot(rust)!;
            if (!root.Equals(system, StringComparison.OrdinalIgnoreCase)) list.Add(Check(root, "Rust"));
            else list[0] = list[0] with { Role = Loc.T("Windows и Rust", "Windows and Rust") };
        }
        return list;

        static DiskCheck Check(string root, string role)
        {
            var info = new DriveInfo(root);
            return new DiskCheck(root, role, IsHdd(root) == true, info.TotalSize > 0 ? 100d * info.AvailableFreeSpace / info.TotalSize : 0);
        }
    }
}

public sealed class SensorSnapshot
{
    public double? CpuTemp { get; init; }
    public double? GpuTemp { get; init; }
    public double? RamTemp { get; init; }
    public double? CpuLoad { get; init; }
    public double? GpuLoad { get; init; }
    public double? VramUsedGb { get; init; }
    public double RamUsedGb { get; init; }
}

/// <summary>Temperatures and loads through LibreHardwareMonitor. CPU temperatures need admin rights.</summary>
public static class Sensors
{
    static readonly object Gate = new();
    static Computer? _computer;

    static Computer Computer
    {
        get
        {
            if (_computer != null) return _computer;
            _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true };
            try { _computer.Open(); }
            catch (Exception e) { Log.Error("Sensors.Open", e); }
            return _computer;
        }
    }

    public static SensorSnapshot Read()
    {
        lock (Gate)
        {
            double? cpuTemp = null, gpuTemp = null, ramTemp = null, cpuLoad = null, gpuLoad = null, vram = null;
            try
            {
                foreach (var hw in Computer.Hardware)
                {
                    hw.Update();
                    foreach (var sub in hw.SubHardware) sub.Update();
                    var sensors = hw.Sensors.Concat(hw.SubHardware.SelectMany(s => s.Sensors)).ToList();

                    switch (hw.HardwareType)
                    {
                        case HardwareType.Cpu:
                            cpuTemp = Max(cpuTemp, Pick(sensors, SensorType.Temperature, "Package", "Tctl", "Tdie", "Core Max", "Core Average"));
                            cpuLoad ??= Pick(sensors, SensorType.Load, "CPU Total");
                            break;
                        case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                            var t = Pick(sensors, SensorType.Temperature, "GPU Core", "GPU Hot Spot");
                            var load = Pick(sensors, SensorType.Load, "GPU Core", "D3D 3D");
                            if (t != null && (gpuTemp == null || hw.HardwareType != HardwareType.GpuIntel)) gpuTemp = t;
                            if (load != null && (gpuLoad == null || hw.HardwareType != HardwareType.GpuIntel)) gpuLoad = load;
                            var mem = Pick(sensors, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used");
                            if (mem != null && hw.HardwareType != HardwareType.GpuIntel) vram = mem / 1024;
                            break;
                        case HardwareType.Memory:
                            ramTemp = Max(ramTemp, Pick(sensors, SensorType.Temperature));
                            break;
                    }
                }
            }
            catch (Exception e)
            {
                Log.Error("Sensors.Read", e);
            }

            return new SensorSnapshot
            {
                CpuTemp = cpuTemp, GpuTemp = gpuTemp, RamTemp = ramTemp,
                CpuLoad = cpuLoad, GpuLoad = gpuLoad, VramUsedGb = vram, RamUsedGb = Memory.UsedGb,
            };
        }
    }

    static double? Pick(List<ISensor> sensors, SensorType type, params string[] names)
    {
        var ofType = sensors.Where(s => s.SensorType == type && s.Value is > 0).ToList();
        if (names.Length == 0) return ofType.Select(s => (double?)s.Value).Max();
        foreach (var name in names)
        {
            var s = ofType.FirstOrDefault(x => x.Name.Contains(name, StringComparison.OrdinalIgnoreCase));
            if (s != null) return s.Value;
        }
        return null;
    }

    static double? Max(double? a, double? b) => a == null ? b : b == null ? a : Math.Max(a.Value, b.Value);

    public static void Close()
    {
        lock (Gate)
        {
            try { _computer?.Close(); } catch { }
            _computer = null;
        }
    }
}

public sealed record HealthItem(string Area, string Title, string Text, bool Ok);

public static class HealthCheck
{
    public static List<HealthItem> Run(SensorSnapshot s)
    {
        var items = new List<HealthItem>();

        if (s.CpuTemp == null && s.GpuTemp == null)
            items.Add(new(Loc.T("Температуры", "Temperatures"), Loc.T("Нет данных о температурах", "No temperature data"), Loc.T("Датчики CPU читаются только при запуске от имени администратора.", "CPU sensors can only be read when running as administrator."), true));
        else
        {
            bool cpuHot = s.CpuTemp >= 90, gpuHot = s.GpuTemp >= 85, ramHot = s.RamTemp >= 70;
            var text = $"CPU {Fmt(s.CpuTemp)}, GPU {Fmt(s.GpuTemp)}" + (s.RamTemp != null ? Loc.T($", ОЗУ {Fmt(s.RamTemp)}", $", RAM {Fmt(s.RamTemp)}") : "") + Loc.T(". Честнее всего смотреть под нагрузкой: нажмите «Проверить», не выходя из игры.", ". The fairest reading is under load: press “Check” without leaving the game.");
            items.Add(cpuHot || gpuHot || ramHot
                ? new(Loc.T("Температуры", "Temperatures"), Loc.T("Перегрев ", "Overheating: ") + string.Join(", ", new[] { cpuHot ? Loc.T("процессора", "CPU") : null, gpuHot ? Loc.T("видеокарты", "GPU") : null, ramHot ? Loc.T("памяти", "RAM") : null }.Where(x => x != null)),
                    text + Loc.T(" Почистите систему охлаждения, замените термопасту.", " Clean the cooling system and replace the thermal paste."), false)
                : new(Loc.T("Температуры", "Temperatures"), Loc.T("Температуры в норме", "Temperatures are fine"), text, true));
        }

        var total = Memory.TotalGb;
        var modules = HardwareInfo.RamModules;
        if (total < 8.5) items.Add(new(Loc.T("ОЗУ", "RAM"), Loc.T("Критически мало памяти", "Critically low memory"), Loc.T($"{total:0.#} ГБ. Rust будет вылетать и фризить, нужно минимум 16 ГБ.", $"{total:0.#} GB. Rust will crash and stutter; you need at least 16 GB."), false));
        else if (total < 15) items.Add(new(Loc.T("ОЗУ", "RAM"), Loc.T("Мало памяти", "Low memory"), Loc.T($"{total:0.#} ГБ. Закрывайте браузер и фоновые программы, включите файл подкачки.", $"{total:0.#} GB. Close the browser and background apps, and turn on the page file."), false));
        else items.Add(new(Loc.T("ОЗУ", "RAM"), Loc.T("Объём памяти в порядке", "Memory size is fine"), Loc.T($"{total:0.#} ГБ.", $"{total:0.#} GB."), true));

        if (modules.Count == 1)
            items.Add(new(Loc.T("ОЗУ", "RAM"), Loc.T("Одноканальный режим", "Single-channel mode"), Loc.T("Установлен один модуль памяти — пропускная способность вдвое ниже. Для Rust это заметная потеря FPS.", "Only one memory stick is installed, so bandwidth is halved. In Rust that is a noticeable FPS loss."), false));

        var m = modules.FirstOrDefault();
        if (m != null && m.ConfiguredMhz > 0)
        {
            bool ddr5 = m.Type == 34, ddr4 = m.Type == 26;
            bool slow = (ddr4 && m.ConfiguredMhz <= 2666) || (ddr5 && m.ConfiguredMhz <= 4800);
            items.Add(slow
                ? new(Loc.T("ОЗУ", "RAM"), Loc.T("Возможно, не включён XMP/EXPO", "XMP/EXPO may be off"), Loc.T($"Память работает на {m.ConfiguredMhz} МГц. Если модули рассчитаны на большее, включите профиль XMP (Intel) или EXPO (AMD) в BIOS.", $"Memory runs at {m.ConfiguredMhz} MHz. If the sticks are rated higher, turn on the XMP (Intel) or EXPO (AMD) profile in the BIOS."), false)
                : new(Loc.T("ОЗУ", "RAM"), Loc.T("Частота памяти", "Memory speed"), Loc.T($"{m.ConfiguredMhz} МГц.", $"{m.ConfiguredMhz} MHz."), true));
        }

        foreach (var d in HardwareInfo.Disks())
        {
            if (d.IsHdd) items.Add(new(Loc.T("Диск", "Disk"), Loc.T($"{d.Role} на HDD ({d.Drive})", $"{d.Role} on an HDD ({d.Drive})"), Loc.T("Медленный жёсткий диск — долгие загрузки и подгрузки текстур в игре. Перенесите на SSD.", "A slow hard drive means long loading and texture streaming in game. Move it to an SSD."), false));
            if (d.FreePercent < 10) items.Add(new(Loc.T("Диск", "Disk"), Loc.T($"Мало места на {d.Drive}", $"Low space on {d.Drive}"), Loc.T($"Свободно {d.FreePercent:0}%. Нужно хотя бы 10%.", $"{d.FreePercent:0}% free. You need at least 10%."), false));
            if (!d.IsHdd && d.FreePercent >= 10) items.Add(new(Loc.T("Диск", "Disk"), $"{d.Role}: {d.Drive}", Loc.T($"SSD или не определено, свободно {d.FreePercent:0}%.", $"SSD or unknown, {d.FreePercent:0}% free."), true));
        }
        return items;
    }

    static string Fmt(double? t) => t == null ? "—" : $"{t:0}°C";
}
