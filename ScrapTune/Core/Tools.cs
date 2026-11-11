using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ScrapTune.Core;

/// <summary>Brightens the picture through the display gamma ramp (useful at night in Rust).</summary>
public static class Gamma
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Ramp
    {
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Red;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Green;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public ushort[] Blue;
    }

    [DllImport("gdi32.dll")] static extern bool SetDeviceGammaRamp(IntPtr hdc, ref Ramp ramp);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    public static bool IsBoosted { get; private set; }

    /// <param name="gamma">1.0 — как было, 2.0 — тени заметно светлее.</param>
    public static bool Apply(double gamma)
    {
        var ramp = new Ramp { Red = new ushort[256], Green = new ushort[256], Blue = new ushort[256] };
        for (int i = 0; i < 256; i++)
        {
            var v = (ushort)Math.Clamp(Math.Pow(i / 255.0, 1.0 / gamma) * 65535, 0, 65535);
            ramp.Red[i] = ramp.Green[i] = ramp.Blue[i] = v;
        }
        var dc = GetDC(IntPtr.Zero);
        try
        {
            bool ok = SetDeviceGammaRamp(dc, ref ramp);
            IsBoosted = ok && Math.Abs(gamma - 1) > 0.01;
            return ok;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }
    }

    public static void Reset() => Apply(1.0);
}

/// <summary>Zapret (winws.exe) leaves the WinDivert driver service behind, which can break Discord next to Rust.</summary>
public static class ZapretFix
{
    public static bool WinwsRunning => Process.GetProcessesByName("winws").Length > 0;

    public static List<string> DriverServices()
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        return services?.GetSubKeyNames().Where(n => n.StartsWith("WinDivert", StringComparison.OrdinalIgnoreCase)).ToList() ?? new();
    }

    public static string Run()
    {
        var found = DriverServices();
        if (found.Count == 0) return Loc.T("Служба WinDivert не найдена — исправлять нечего.", "The WinDivert service was not found; nothing to fix.");
        var log = new List<string>();
        foreach (var name in found)
        {
            Shell.Run("sc", $"stop \"{name}\"");
            var del = Shell.Run("sc", $"delete \"{name}\"");
            log.Add(del.ExitCode == 0 ? Loc.T($"{name}: остановлена и удалена", $"{name}: stopped and removed") : Loc.T($"{name}: не удалось удалить ({del.Output.Trim()})", $"{name}: could not remove ({del.Output.Trim()})"));
        }
        return string.Join("\n", log);
    }
}

public sealed record LinkItem(string Title, string Description, string Url);

public static class UsefulLinks
{
    public static readonly LinkItem[] All =
    {
        new(Loc.T("Блог Facepunch", "Facepunch blog"), Loc.T("Новости, девблоги и описание обновлений", "News, devblogs and update notes"), "https://rust.facepunch.com/blog"),
        new(Loc.T("Официальная вики", "Official wiki"), Loc.T("Статьи для админов серверов и разработчиков", "Articles for server admins and developers"), "https://wiki.facepunch.com/rust"),
        new("Twitch Drops Rust", Loc.T("Текущий раунд дропов и список стримеров", "Current drops round and streamer list"), "https://twitch.facepunch.com/"),
        new("RustMaps", Loc.T("Превью и поиск карт по сиду и размеру", "Map previews and search by seed and size"), "https://rustmaps.com/"),
        new("RustLabs", Loc.T("Предметы, урон, стоимость рейда", "Items, damage, raid costs"), "https://rustlabs.com/"),
        new(Loc.T("Фанатская вики", "Fan wiki"), Loc.T("Предметы, монументы, механики", "Items, monuments, mechanics"), "https://rust.fandom.com/wiki/Rust_Wiki"),
        new("Rustrician", Loc.T("Конструктор электросхем с проверкой", "Circuit builder with checks"), "https://www.rustrician.io/"),
        new("BattleMetrics", Loc.T("Статистика серверов и игроков", "Server and player statistics"), "https://www.battlemetrics.com/servers/rust"),
        new(Loc.T("Steam API ключ", "Steam API key"), Loc.T("Ключ для раздела «Статистика»", "Key for the “Statistics” section"), "https://steamcommunity.com/dev/apikey"),
    };
}

public static class CameraCodes
{
    /// <summary>Static CCTV codes on monuments. Check in game: Facepunch occasionally changes them.</summary>
    public static readonly CameraCode[] BuiltIn =
    {
        new() { Monument = Loc.T("Аэродром", "Airfield"), Code = "AIRFIELDHELIPAD" },
        new() { Monument = Loc.T("Купол", "Dome"), Code = "DOME1" },
        new() { Monument = Loc.T("Купол", "Dome"), Code = "DOMETOP" },
        new() { Monument = Loc.T("Бандитский лагерь", "Bandit Camp"), Code = "CASINO" },
        new() { Monument = Loc.T("Бандитский лагерь", "Bandit Camp"), Code = "TOWNWEAPONS" },
        new() { Monument = Loc.T("Аванпост", "Outpost"), Code = "COMPOUNDSTREET" },
        new() { Monument = Loc.T("Аванпост", "Outpost"), Code = "COMPOUNDCHILL" },
        new() { Monument = Loc.T("Аванпост", "Outpost"), Code = "COMPOUNDMUSIC" },
        new() { Monument = Loc.T("Аванпост", "Outpost"), Code = "COMPOUNDCRUDE" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1HELI" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1DOCK" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1EXHAUST" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1L1" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1L2" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1L3" },
        new() { Monument = Loc.T("Малая нефтевышка", "Small Oil Rig"), Code = "OILRIG1L4" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2HELI" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2DOCK" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2EXHAUST" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L1" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L2" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L3A" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L3B" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L4" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L5" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L6A" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L6B" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L6C" },
        new() { Monument = Loc.T("Большая нефтевышка", "Large Oil Rig"), Code = "OILRIG2L6D" },
    };
}
