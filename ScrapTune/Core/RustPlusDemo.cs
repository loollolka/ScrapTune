#if DEBUG
namespace ScrapTune.Core;

/// <summary>Made-up servers, devices and teammates for README screenshots; only ever written to the temp test folder.</summary>
public static partial class RustPlusService
{
    public static void SeedDemo()
    {
        if (AppPaths.TestRoot == null) return;
        var server = new PairedServer { Id = Guid.NewGuid(), Name = "Demo Server | EU Weekly" };
        var now = DateTime.UtcNow;
        ulong id = 5_000_000_100;
        PairedDevice Device(int type, string ru, string en, bool? on = null) =>
            new() { ServerId = server.Id, EntityId = id++, Type = type, Name = Loc.T(ru, en), IsOn = on, PairedUtc = now };

        var lights = Device(1, "Свет", "Lights", true);
        var turrets = Device(1, "Турели", "Turrets", false);
        var furnaces = Device(1, "Печки", "Furnaces", true);
        var alarm = Device(2, "Главный вход", "Main entrance");
        var cupboard = Device(3, "Шкаф", "Tool cupboard");
        cupboard.Capacity = 24;
        cupboard.HasProtection = true;
        cupboard.StorageReadUtc = now;
        cupboard.ProtectedUntilUtc = now.AddHours(41).AddMinutes(12);
        cupboard.Items = new() { new() { Id = -151838493, Quantity = 12000 }, new() { Id = -2099697608, Quantity = 8400 }, new() { Id = 69511070, Quantity = 5200 }, new() { Id = 317398316, Quantity = 310 } };
        var box = Device(3, "Ящик с лутом", "Loot box");
        box.Capacity = 48;
        box.StorageReadUtc = now;
        box.Items = new() { new() { Id = -1581843485, Quantity = 6400 }, new() { Id = -265876753, Quantity = 2100 }, new() { Id = -932201673, Quantity = 950 } };

        var data = Data;
        data.Servers = new() { server };
        data.ActiveServer = server.Id;
        data.Devices = new() { lights, turrets, furnaces, alarm, cupboard, box };
        data.Commands = new()
        {
            new() { ServerId = server.Id, Name = Loc.T("база", "base"), Action = CommandAction.On, Devices = new() { lights.EntityId, turrets.EntityId } },
            new() { ServerId = server.Id, Name = Loc.T("печки", "smelt"), Action = CommandAction.Timed, Seconds = 600, Devices = new() { furnaces.EntityId } },
        };
        data.Automations = new()
        {
            new() { ServerId = server.Id, Trigger = AutoTrigger.Alarm, AlarmId = alarm.EntityId, Command = data.Commands[0].Name },
        };
        lock (Gate)
        {
            ulong player = 1;
            foreach (var (name, online, alive, grid) in new[] { ("Alex", true, true, "K12"), ("Robin", true, true, "K13"), ("Sam", false, true, "") })
                _team[player] = new TeamMemberState { SteamId = player++, Name = name, Online = online, Alive = alive, Grid = grid };
            Chat.Add(new ChatLine(now.AddMinutes(-4), "Alex", Loc.T("!апкип", "!upkeep"), false));
            Chat.Add(new ChatLine(now.AddMinutes(-4), "ScrapTune", $"{cupboard.Name}: {Upkeep(cupboard, Loc.En)}", true));
            Chat.Add(new ChatLine(now.AddMinutes(-1), "Robin", Loc.T("!база", "!base"), false));
        }
    }
}
#endif
