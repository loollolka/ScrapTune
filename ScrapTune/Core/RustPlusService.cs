using System.Text.Json;
using RustPlusApi;
using RustPlusApi.Fcm;
using RustPlusApi.Fcm.Data;
using RustPlusContracts;

namespace ScrapTune.Core;

public sealed class PairedServer
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Ip { get; set; } = "";
    public int Port { get; set; }
    public ulong PlayerId { get; set; }
    public string? TokenProtected { get; set; }
    public DateTime Paired { get; set; } = DateTime.Now;
    /// <summary>Old-style pairing with the server's own address. Since November 2026 pairings come without one.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasAddress => !string.IsNullOrWhiteSpace(Ip) && Port > 0;
    public string Title => HasAddress ? $"{Name} ({Ip}:{Port})" : Loc.T($"{Name} (через Facepunch)", $"{Name} (via Facepunch)");
}

public sealed class StoredItem
{
    public int Id { get; set; }
    public int Quantity { get; set; }
    public bool Blueprint { get; set; }
}

public sealed class PairedDevice
{
    public Guid ServerId { get; set; }
    public ulong EntityId { get; set; }
    /// <summary>Rust+ entity type: 1 smart switch, 2 smart alarm, 3 storage monitor.</summary>
    public int Type { get; set; }
    public string Name { get; set; } = "";
    public bool? IsOn { get; set; }

    // Storage monitor: what is inside, and for a tool cupboard how long the upkeep lasts.
    public int? Capacity { get; set; }
    public bool? HasProtection { get; set; }
    public DateTime? ProtectedUntilUtc { get; set; }
    public List<StoredItem> Items { get; set; } = new();
    public DateTime? StorageReadUtc { get; set; }
    public bool UpkeepWarned { get; set; }
    public DateTime PairedUtc { get; set; }

    /// <summary>A tool cupboard has 24 slots and is the only storage that reports upkeep protection.</summary>
    public bool IsCupboard => Type == 3 && (HasProtection == true || ProtectedUntilUtc != null || Capacity == 24);
    public string Kind => Type switch { 1 => Loc.T("Смарт-переключатель", "Smart switch"), 2 => Loc.T("Смарт-сигнализация", "Smart alarm"), 3 => IsCupboard ? Loc.T("Монитор шкафа", "Cupboard monitor") : Loc.T("Монитор хранилища", "Storage monitor"), _ => Loc.T("Устройство", "Device") };
}

public sealed class TeamMemberState
{
    public ulong SteamId { get; set; }
    public string Name { get; set; } = "";
    public bool Online { get; set; }
    public bool Alive { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public string Grid { get; set; } = "";
    public string Status => (Online ? Loc.T("в игре", "in game") : Loc.T("не в сети", "offline")) + (Alive ? "" : Loc.T(" · мёртв", " · dead")) + (Grid.Length > 0 ? $" · {Grid}" : "");
}

/// <summary>Things ScrapTune can tell about; each goes to Windows notifications, the team chat, both or nowhere.</summary>
public enum RustEvent { Alarm, OwnDeath, TeamJoin, TeamLeave, TeamDeath, OilRig, Cargo, Heli, Explosion, Upkeep, TeamChat, Timer, Automation }

public sealed class EventRoute
{
    public bool Windows { get; set; }
    public bool Chat { get; set; }
}

public sealed record RustEventInfo(RustEvent Event, string Title, bool ChatAllowed, bool Windows, bool Chat);

public sealed class RustPlusData
{
    /// <summary>Push credentials, encrypted: the library's own format, or the older {androidId, securityToken} pair.</summary>
    public string? CredentialsProtected { get; set; }
    /// <summary>
    /// Rust+ companion login token (from the Steam login), encrypted. Since the November 2026 Rust+ change the app connects
    /// through Facepunch's companion socket with this token instead of the server's own address. It lives 14 days.
    /// </summary>
    public string? AuthTokenProtected { get; set; }
    public DateTime? AuthTokenExpiresUtc { get; set; }
    public List<PairedServer> Servers { get; set; } = new();
    public List<PairedDevice> Devices { get; set; } = new();
    public Guid? ActiveServer { get; set; }
    public List<string> PersistentIds { get; set; } = new();
    public List<string> Journal { get; set; } = new();
    public Dictionary<RustEvent, EventRoute> Routes { get; set; } = new();
    public int UpkeepWarnHours { get; set; } = 3;
    public bool ChatCommands { get; set; } = true;
    public List<CustomCommand> Commands { get; set; } = new();
    public List<SwitchTimer> Timers { get; set; } = new();
    public List<AutoRule> Automations { get; set; } = new();
    /// <summary>The sign team chat commands start with: one of ! . ? # $</summary>
    public string Prefix { get; set; } = "!";
    /// <summary>Language of the bot's chat replies and chat notifications: ru or en.</summary>
    public string Lang { get; set; } = Loc.Code;
    /// <summary>!mute: no automatic notifications in team chat (command replies still come).</summary>
    public bool ChatMuted { get; set; }
    public Dictionary<ulong, BotRole> Roles { get; set; } = new();
    public List<Reminder> Reminders { get; set; } = new();

    // Older versions kept one Windows on/off per event; read once to fill Routes.
    public bool NotifyAlarm { get; set; } = true;
    public bool NotifyTeamJoin { get; set; } = true;
    public bool NotifyTeamLeave { get; set; } = true;
    public bool NotifyTeamDeath { get; set; } = true;
    public bool NotifyOwnDeath { get; set; } = true;
    public bool NotifyOilRig { get; set; } = true;
    public bool NotifyCargo { get; set; }
    public bool NotifyHeli { get; set; }
}

/// <summary>
/// Rust+ for ScrapTune. Push notifications (pairing, smart alarms) arrive through FCM with credentials the user created
/// themselves with rustplus.js; the live connection to the active server gives team, map, chat and devices.
/// </summary>
public static partial class RustPlusService
{
    static readonly object Gate = new();
    static string FilePath => Path.Combine(AppPaths.Roaming, "rustplus.json");
    static RustPlusData? _data;
    static RustPlusFcm? _fcm;
    static RustPlus? _client;
    static Guid _clientServer;
    static Dictionary<ulong, TeamMemberState> _team = new();
    static DateTime _storageReadAt;

    public static readonly IReadOnlyList<RustEventInfo> Events = new RustEventInfo[]
    {
        new(RustEvent.Alarm, Loc.T("Тревога смарт-сигнализации (рейд)", "Smart alarm triggered (raid)"), true, true, false),
        new(RustEvent.OwnDeath, Loc.T("Меня убили, пока я не в сети", "I was killed while offline"), true, true, false),
        new(RustEvent.TeamJoin, Loc.T("Тиммейт зашёл на сервер", "Teammate joined the server"), true, true, false),
        new(RustEvent.TeamLeave, Loc.T("Тиммейт вышел с сервера", "Teammate left the server"), true, true, false),
        new(RustEvent.TeamDeath, Loc.T("Тиммейт погиб (с квадратом)", "Teammate died (with grid square)"), true, true, false),
        new(RustEvent.OilRig, Loc.T("Активирована нефтевышка", "Oil rig activated"), true, true, false),
        new(RustEvent.Cargo, Loc.T("Появился карго-корабль", "Cargo ship appeared"), true, false, false),
        new(RustEvent.Heli, Loc.T("Прилетел патрульный вертолёт", "Patrol helicopter arrived"), true, false, false),
        new(RustEvent.Explosion, Loc.T("Сбит вертолёт / уничтожен Брэдли", "Helicopter shot down / Bradley destroyed"), true, true, false),
        new(RustEvent.Upkeep, Loc.T("Заканчивается апкип шкафа", "Cupboard upkeep running out"), true, true, false),
        new(RustEvent.TeamChat, Loc.T("Сообщение в чате команды (когда Rust не запущен)", "Team chat message (when Rust is not running)"), false, true, false),
        new(RustEvent.Timer, Loc.T("Таймер выключил устройство", "A timer turned a device off"), true, false, true),
        new(RustEvent.Automation, Loc.T("Сработала автоматика", "An automation fired"), true, false, true),
    };

    public static RustPlusData Data
    {
        get
        {
            lock (Gate)
            {
                if (_data != null) return _data;
                _data = JsonStore.Load<RustPlusData>(FilePath);
                FillRoutes(_data);
                return _data;
            }
        }
    }

    static void FillRoutes(RustPlusData d)
    {
        bool? Legacy(RustEvent e) => e switch
        {
            RustEvent.Alarm => d.NotifyAlarm, RustEvent.OwnDeath => d.NotifyOwnDeath, RustEvent.TeamJoin => d.NotifyTeamJoin,
            RustEvent.TeamLeave => d.NotifyTeamLeave, RustEvent.TeamDeath => d.NotifyTeamDeath, RustEvent.OilRig => d.NotifyOilRig,
            RustEvent.Cargo => d.NotifyCargo, RustEvent.Heli => d.NotifyHeli, _ => null,
        };
        foreach (var info in Events)
            if (!d.Routes.ContainsKey(info.Event))
                d.Routes[info.Event] = new EventRoute { Windows = Legacy(info.Event) ?? info.Windows, Chat = info.Chat && info.ChatAllowed };
    }

    public static EventRoute RouteOf(RustEvent e) => Data.Routes.TryGetValue(e, out var r) ? r : new EventRoute();

    public static IReadOnlyCollection<TeamMemberState> Team { get { lock (Gate) return _team.Values.ToList(); } }
    public static bool PushConnected { get; private set; }
    public static bool ServerConnected => _client?.IsConnected == true;
    public static Guid ConnectedServer => _clientServer;
    public static string? LastError { get; private set; }
    public static DateTime? WipeUtc { get; private set; }
    public static event Action? Changed;

    public static bool HasCredentials => Data.CredentialsProtected != null;

    /// <summary>
    /// Facepunch's 6 August 2026 update stopped sending vending machines and event markers (cargo, patrol heli, CH47,
    /// locked crates, travelling vendor) to Rust+: map markers now carry only the team's own players.
    /// </summary>
    public static string RemovedByFacepunch => Loc.T("Facepunch убрал это из Rust+ в обновлении 6 августа 2026: теперь Rust+ не передаёт магазины, карго, вертолёт, чинук и ящики ни одной программе. Видно только в самой игре.", "Facepunch removed this from Rust+ in the 6 August 2026 update: Rust+ no longer sends shops, cargo, the patrol heli, the Chinook or crates to any app. It is only visible in the game itself.");

    /// <summary>Notifications that depend on the removed map markers.</summary>
    public static bool IsRemovedByFacepunch(RustEvent e) => e is RustEvent.Cargo or RustEvent.Heli or RustEvent.OilRig or RustEvent.Explosion;

    /// <summary>A Rust+ login token that has not expired yet.</summary>
    public static bool HasAuthToken => AuthToken != null;
    public static DateTime? AuthTokenExpiresUtc => Data.AuthTokenExpiresUtc;

    static string? AuthToken =>
        Data.AuthTokenExpiresUtc is { } exp && exp <= DateTime.UtcNow ? null : Secret.Unprotect(Data.AuthTokenProtected);

    /// <summary>Saves the Rust+ login token and reads its expiry from the token itself (base64 JSON before the first dot).</summary>
    static void StoreAuthToken(string token)
    {
        token = token.Trim();
        if (token.Contains('%')) token = Uri.UnescapeDataString(token);
        DateTime? exp = null;
        try
        {
            var head = token.Split('.')[0].Replace('-', '+').Replace('_', '/');
            head = head.PadRight(head.Length + (4 - head.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(head));
            if (doc.RootElement.TryGetProperty("exp", out var e) && e.TryGetInt64(out var secs))
                exp = DateTimeOffset.FromUnixTimeSeconds(secs).UtcDateTime;
        }
        catch (Exception ex) { Log.Error("rust+ token expiry", ex); }
        lock (Gate)
        {
            Data.AuthTokenProtected = Secret.Protect(token);
            Data.AuthTokenExpiresUtc = exp;
        }
    }

    static ulong? MyId => Data.Servers.FirstOrDefault(s => s.Id == _clientServer)?.PlayerId;

    public static void Save()
    {
        lock (Gate) JsonStore.Save(FilePath, Data);
        Changed?.Invoke();
    }

    static void Journal(string text, bool notify)
    {
        lock (Gate)
        {
            Data.Journal.Insert(0, $"{DateTime.Now:g}  {text}");
            if (Data.Journal.Count > 300) Data.Journal.RemoveRange(300, Data.Journal.Count - 300);
        }
        Log.Write("rust+ " + text);
        if (notify) Tray.Notify("Rust+", text);
        Save();
    }

    /// <summary>Tells about an event wherever the user chose: journal always, then Windows and/or the team chat.</summary>
    static void Emit(RustEvent e, string text, string? title = null, bool journal = true, string? english = null)
    {
        var route = RouteOf(e);
        // The journal and Windows follow the interface language; the team chat follows !lang and can be silenced with !mute.
        var local = Loc.En && english != null ? english : text;
        if (journal) Journal(local, false);
        if (route.Windows) Tray.Notify(title ?? "Rust+", local);
        if (route.Chat && !Data.ChatMuted && ServerConnected && Events.First(x => x.Event == e).ChatAllowed)
            _ = SendTeamAsync(English && english != null ? english : text);
    }

    // ---- credentials -------------------------------------------------------------------------

    /// <summary>Reads rustplus.config.json from rustplus.js (fcm-register) and keeps only what the listener needs.</summary>
    public static void ImportConfig(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("fcm_credentials", out var fcm) || !fcm.TryGetProperty("gcm", out var gcm))
            throw new InvalidDataException(Loc.T("В файле нет fcm_credentials.gcm — это не rustplus.config.json от rustplus.js.", "The file has no fcm_credentials.gcm, so it is not a rustplus.config.json from rustplus.js."));
        static ulong Num(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && ulong.TryParse(v.ToString(), out var n) ? n
            : throw new InvalidDataException(Loc.T($"В файле нет поля gcm.{name}.", $"The file has no gcm.{name} field."));
        var creds = new Credentials
        {
            Gcm = new Gcm { AndroidId = Num(gcm, "androidId"), SecurityToken = Num(gcm, "securityToken") },
            Fcm = fcm.TryGetProperty("fcm", out var f) && f.TryGetProperty("token", out var ft) ? new FcmToken { Token = ft.GetString() ?? "" } : null!,
            ExpoPushToken = doc.RootElement.TryGetProperty("expo_push_token", out var expo) ? expo.GetString() ?? "" : "",
        };
        lock (Gate) Data.CredentialsProtected = Secret.Protect(RustPlusApi.Fcm.Registration.CredentialsStore.Serialize(creds));
        // rustplus.js also saves the Rust+ login token: with it the app can connect through Facepunch right away.
        if (doc.RootElement.TryGetProperty("rustplus_auth_token", out var auth) && auth.GetString() is { Length: > 0 } token)
            StoreAuthToken(token);
        Save();
        StopPush();
        Journal(Loc.T("Доступ Rust+ импортирован.", "Rust+ access imported."), false);
    }

    /// <summary>
    /// Signs in to Rust+ through Steam in a browser window the library opens and drives, and gets a fresh 14-day login token.
    /// Without saved access it also registers this PC for Rust+ notifications, so no rustplus.config.json is needed.
    /// </summary>
    public static async Task SignInWithSteamAsync(Action<string>? onLoginUrl = null, CancellationToken ct = default)
    {
        using var http = new System.Net.Http.HttpClient();
        var registration = new RustPlusApi.Fcm.Registration.FcmRegistration(http);
        var creds = LoadCredentials();
        // The library needs the full push registration (FCM and Expo tokens) to tie the login to this device.
        if (creds?.Fcm == null || string.IsNullOrEmpty(creds.ExpoPushToken))
            creds = await registration.AcquireCredentialsAsync(ct);
        var login = await registration.RegisterWithRustPlusAsync(creds, url => onLoginUrl?.Invoke(url), ct);
        lock (Gate) Data.CredentialsProtected = Secret.Protect(RustPlusApi.Fcm.Registration.CredentialsStore.Serialize(creds));
        StoreAuthToken(login.Token);
        Save();
        Journal(Loc.T("Вход в Rust+ через Steam выполнен.", "Signed in to Rust+ through Steam."), false);
        StopPush();
        Disconnect();
        if (!NoPush) await StartPushAsync();
        _ = ConnectActiveAsync();
    }

    public static void Forget()
    {
        StopPush();
        Disconnect();
        lock (Gate)
        {
            Data.CredentialsProtected = null;
            Data.AuthTokenProtected = null;
            Data.AuthTokenExpiresUtc = null;
            Data.Servers.Clear();
            Data.Devices.Clear();
            Data.Commands.Clear();
            Data.Timers.Clear();
            Data.Automations.Clear();
            Data.ActiveServer = null;
        }
        Save();
    }

    static Credentials? LoadCredentials()
    {
        if (Secret.Unprotect(Data.CredentialsProtected) is not { } json) return null;
        using var doc = JsonDocument.Parse(json);
        // Older ScrapTune versions kept only {androidId, securityToken}; that is still enough to listen for pushes.
        if (!doc.RootElement.TryGetProperty("androidId", out _))
        {
            try { return RustPlusApi.Fcm.Registration.CredentialsStore.Deserialize(json); }
            catch (Exception e) { Log.Error("rust+ credentials", e); return null; }
        }
        return new Credentials
        {
            Gcm = new Gcm
            {
                AndroidId = doc.RootElement.GetProperty("androidId").GetUInt64(),
                SecurityToken = doc.RootElement.GetProperty("securityToken").GetUInt64(),
            },
        };
    }

    // ---- push notifications ------------------------------------------------------------------

    public static async Task StartPushAsync()
    {
        if (_fcm != null || LoadCredentials() is not { } creds) return;
        var fcm = new RustPlusFcm(creds, new HashSet<string>(Data.PersistentIds));
        fcm.Connected += (_, _) => { PushConnected = true; Changed?.Invoke(); };
        fcm.Disconnected += (_, _) => { PushConnected = false; Changed?.Invoke(); };
        fcm.SocketClosed += (_, _) => { PushConnected = false; Changed?.Invoke(); };
        fcm.ErrorOccurred += (_, e) => { LastError = e.Message; Log.Error("rust+ fcm", e); };
        // The library's typed pairing events lose the server name, so the raw message is read here.
        fcm.OnPairing += (_, m) => OnPairing(m);
        fcm.OnAlarmTriggered += (_, a) => OnPushAlarm(a?.Title, a?.Message);
        fcm.PersistentIdReceived += (_, id) => RememberPersistentId(id);
        // Whole push message in the log (tokens masked): pairings started arriving without an address in November 2026,
        // and the typed model above only keeps the fields it knows.
        fcm.NotificationReceived += (_, raw) => Log.Write("rust+ raw push: " + MaskSecrets(raw));
        _fcm = fcm;
        try
        {
            await fcm.ConnectAsync();
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Log.Error("rust+ fcm connect", e);
            _fcm = null;
        }
    }

    public static void StopPush()
    {
        try { _fcm?.Disconnect(); } catch { }
        _fcm = null;
        PushConnected = false;
    }

    static void RememberPersistentId(string? id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lock (Gate)
        {
            if (Data.PersistentIds.Contains(id)) return;
            Data.PersistentIds.Add(id);
            if (Data.PersistentIds.Count > 200) Data.PersistentIds.RemoveRange(0, Data.PersistentIds.Count - 200);
        }
    }

    /// <summary>Hides player tokens and Steam IDs in a push message before it goes to the log.</summary>
    static string MaskSecrets(string? raw) =>
        raw == null ? "" : System.Text.RegularExpressions.Regex.Replace(raw,
            @"(\\?""(?:playerToken|playerId|token|steamId)\\?""\s*:\s*\\?""?)(-?[0-9A-Za-z_\-]+)", "$1***",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    static void OnPairing(FcmMessage m)
    {
        RememberPersistentId(m.PersistentId);
        var body = m.Data?.Body;
        if (body == null) return;
        Log.Write($"rust+ pairing: type={body.Type}, address={(string.IsNullOrWhiteSpace(body.Ip) ? "none" : "yes")}, port={body.Port}, entity={body.EntityType}");
        if (body.Type == "server") OnServerPaired(body, m.Data!.Title);
        else if (body.Type == "entity") OnDevicePaired(body);
    }

    static void OnServerPaired(Body b, string? title)
    {
        var name = !string.IsNullOrWhiteSpace(b.Name) ? b.Name.Trim() : !string.IsNullOrWhiteSpace(title) ? title.Trim() : "";
        // Since the November 2026 Rust+ change pairings carry no address: the app connects through Facepunch by the
        // server id instead. Without an id or a player token there is nothing to connect with.
        if (b.Id == Guid.Empty || !int.TryParse(b.PlayerToken, out var token))
        {
            Journal(Loc.T($"Привязка «{(name.Length > 0 ? name : "сервер")}» пришла неполной (нет номера сервера или токена игрока). Повторите привязку.", $"The pairing “{(name.Length > 0 ? name : "server")}” arrived incomplete (no server id or player token). Pair again."), true);
            return;
        }
        lock (Gate)
        {
            var existing = Data.Servers.FirstOrDefault(x => x.Id == b.Id)
                ?? (string.IsNullOrWhiteSpace(b.Ip) ? null : Data.Servers.FirstOrDefault(x => x.Ip == b.Ip && x.Port == b.Port));
            if (existing == null)
            {
                existing = new PairedServer { Id = b.Id };
                Data.Servers.Add(existing);
            }
            if (name.Length > 0) existing.Name = name;
            else if (string.IsNullOrWhiteSpace(existing.Name)) existing.Name = string.IsNullOrWhiteSpace(b.Ip) ? Loc.T("Сервер", "Server") : $"{b.Ip}:{b.Port}";
            existing.Id = b.Id;
            existing.Ip = b.Ip ?? "";
            existing.Port = b.Port;
            existing.PlayerId = b.PlayerId;
            existing.TokenProtected = Secret.Protect(token.ToString());
            existing.Paired = DateTime.Now;
            // Pairing happens in game, so the server just paired is the one being played on right now.
            Data.ActiveServer = existing.Id;
        }
        Journal(Loc.T($"Сервер привязан: {Data.Servers.FirstOrDefault(x => x.Id == Data.ActiveServer)?.Name}", $"Server paired: {Data.Servers.FirstOrDefault(x => x.Id == Data.ActiveServer)?.Name}"), true);
        if (!HasAuthToken)
            Journal(Loc.T("Чтобы подключиться к серверу, войдите в Rust+ через Steam (раздел Rust+ → «Войти через Steam»).", "To connect to the server, sign in to Rust+ through Steam (Rust+ section → “Sign in with Steam”)."), true);
        Disconnect();
        _ = ConnectActiveAsync();
    }

    static void OnDevicePaired(Body b)
    {
        if (b.EntityId is not { } rawId) return;
        var id = rawId; // 64-bit since the game grew past 4294967295 entities
        PairedDevice device;
        lock (Gate)
        {
            device = Data.Devices.FirstOrDefault(d => d.EntityId == id && d.ServerId == b.Id) ?? new PairedDevice { ServerId = b.Id, EntityId = id };
            if (!Data.Devices.Contains(device)) Data.Devices.Add(device);
            device.Type = b.EntityType ?? device.Type;
            device.Name = string.IsNullOrWhiteSpace(b.EntityName) ? device.Kind : b.EntityName;
            device.PairedUtc = DateTime.UtcNow;
        }
        Journal(Loc.T($"Устройство привязано: {device.Name} ({device.Kind})", $"Device paired: {device.Name} ({device.Kind})"), true);
        _ = RefreshDeviceAsync(device);
    }

    // ---- live connection -----------------------------------------------------------------------

    public static async Task ConnectActiveAsync()
    {
        var server = Data.Servers.FirstOrDefault(s => s.Id == Data.ActiveServer);
        if (server == null) return;
        if (!int.TryParse(Secret.Unprotect(server.TokenProtected), out var token)) return;
        if (ServerConnected && _clientServer == server.Id) return;

        // Facepunch's companion socket is the way since November 2026; the server's own address is only a fallback
        // for old pairings when there is no login token.
        RustPlusConnection connection;
        if (AuthToken is { } auth && server.Id != Guid.Empty)
            connection = new CompanionConnection(server.Id, auth, server.PlayerId, token);
        else if (server.HasAddress)
            connection = new DirectConnection(server.Ip, server.Port, server.PlayerId, token);
        else
        {
            LastError = Data.AuthTokenProtected != null
                ? Loc.T("Вход в Rust+ истёк (он действует 14 дней). Нажмите «Войти через Steam» в разделе Rust+.", "The Rust+ sign-in expired (it lasts 14 days). Press “Sign in with Steam” in the Rust+ section.")
                : Loc.T("Нужен вход в Rust+: нажмите «Войти через Steam» в разделе Rust+.", "Rust+ sign-in needed: press “Sign in with Steam” in the Rust+ section.");
            Changed?.Invoke();
            return;
        }
        Disconnect();

        var client = new RustPlus(connection);
        client.Connected += (_, _) => Changed?.Invoke();
        client.Disconnected += (_, _) => Changed?.Invoke();
        client.ErrorOccurred += (_, e) => { LastError = e.Message; Log.Error("rust+ socket", e); };
        client.OnSmartDeviceTriggered += (_, e) => OnEntityValue(e.Id, e.IsActive);
        client.OnStorageMonitorTriggered += (_, e) => OnStorageChanged(e.Id, e.Capacity, e.HasProtection, e.ProtectionExpiry, e.Items);
        client.OnTeamChatReceived += (_, m) => _ = OnTeamMessageAsync(m.SteamId, m.Name, m.Message, m.Time);
        _client = client;
        _clientServer = server.Id;
        ResetWorld();
        _ = RustItems.EnsureLoadedAsync();
        try
        {
            await client.ConnectAsync();
            var info = await client.GetInfoAsync();
            _mapSize = info.Data?.MapSize is { } size ? (int)size : 0;
            WipeUtc = info.Data?.WipeTime is { } wipe ? (wipe.Kind == DateTimeKind.Local ? wipe.ToUniversalTime() : wipe) : null;
            if (info.Data?.Name is { Length: > 0 } realName && server.Name != realName)
            {
                server.Name = realName;
                Save();
            }
            var map = await client.GetMapAsync();
            if (map.Data is { } m) SetMap(m);
            await LoadChatHistoryAsync(client);
            foreach (var d in Data.Devices.Where(d => d.ServerId == server.Id).ToList()) await RefreshDeviceAsync(d);
            _storageReadAt = DateTime.UtcNow;
            LastError = null;
            Log.Write($"rust+ connected to {server.Name}, map {_mapSize}, monuments {_monuments.Count}");
            await ProcessTimersAsync(); // switches whose time ran out while ScrapTune was closed
        }
        catch (Exception e)
        {
            LastError = Loc.T("Не удалось подключиться к серверу: ", "Could not connect to the server: ") + e.Message;
            Log.Error("rust+ connect", e);
        }
        Changed?.Invoke();
    }

    public static void Disconnect()
    {
        try { _ = _client?.DisconnectAsync(true); } catch { }
        _client = null;
        lock (Gate) _team.Clear();
    }

    /// <summary>Background job, every 15 s: team, map, in-game time, storage, timers.</summary>
    /// <summary>For UI checks next to the user's own copy: no second push listener.</summary>
    public static bool NoPush { get; set; }

    public static async Task PollAsync(CancellationToken ct)
    {
        if (!HasCredentials) return;
        if (_fcm == null && !NoPush) await StartPushAsync();
        if (!ServerConnected) await ConnectActiveAsync();
        if (_client is not { } client || !ServerConnected) return;

        var team = await client.GetTeamInfoAsync();
        if (team.IsSuccess && team.Data?.Members is { } members)
        {
            UpdateTeam(members);
            TrackMovement(Team, team.Data.LeaderSteamId);
        }

        // The typed marker call drops explosions and crates, so the raw request is used.
        var markers = await client.SendRequestAsync(new AppRequest { GetMapMarkers = new AppEmpty() });
        if (markers.Response?.MapMarkers?.Markers is { } list) UpdateMarkers(list);

        var time = await client.GetTimeAsync();
        if (time.IsSuccess && time.Data is { } t) SampleTime(t);

        // Storage monitors also push changes; a slow re-read catches anything missed.
        if (DateTime.UtcNow - _storageReadAt > TimeSpan.FromMinutes(5))
        {
            _storageReadAt = DateTime.UtcNow;
            foreach (var d in Data.Devices.Where(d => d.ServerId == _clientServer && d.Type == 3).ToList()) await RefreshDeviceAsync(d);
        }
        CheckUpkeep();
        await ProcessTimersAsync();
        await ProcessRemindersAsync();
        Changed?.Invoke();
    }

    static void UpdateTeam(IEnumerable<RustPlusApi.Data.MemberInfo> members)
    {
        var me = MyId;
        var fresh = members.ToDictionary(m => m.SteamId, m => new TeamMemberState
        {
            SteamId = m.SteamId,
            Name = m.Name ?? m.SteamId.ToString(),
            Online = m.IsOnline,
            Alive = m.IsAlive,
            X = m.X,
            Y = m.Y,
            Grid = Grid(m.X, m.Y),
        });
        Dictionary<ulong, TeamMemberState> old;
        lock (Gate) { old = _team; _team = fresh; }
        if (old.Count == 0) return; // first look after connecting: just remember the state

        foreach (var (id, now) in fresh)
        {
            if (!old.TryGetValue(id, out var before)) continue;
            bool isMe = id == me;
            if (!before.Online && now.Online && !isMe) Emit(RustEvent.TeamJoin, $"{now.Name} зашёл на сервер", english: $"{now.Name} joined the server");
            if (before.Online && !now.Online && !isMe) Emit(RustEvent.TeamLeave, $"{now.Name} вышел с сервера", english: $"{now.Name} left the server");
            if (before.Alive && !now.Alive)
            {
                if (isMe && !now.Online) Emit(RustEvent.OwnDeath, $"Вас убили, пока вы были не в сети · квадрат {before.Grid}", english: $"{now.Name} was killed while offline · grid {before.Grid}");
                else if (!isMe) Emit(RustEvent.TeamDeath, $"{now.Name} погиб · квадрат {before.Grid}", english: $"{now.Name} died · grid {before.Grid}");
            }
        }
    }

    // ---- devices --------------------------------------------------------------------------------

    /// <summary>Reads a device's state; this also subscribes ScrapTune to its changes.</summary>
    static async Task RefreshDeviceAsync(PairedDevice d)
    {
        if (_client is not { } client || !ServerConnected || d.ServerId != _clientServer) return;
        try
        {
            if (d.Type == 3)
            {
                var r = await client.GetStorageMonitorInfoAsync(d.EntityId);
                if (r.IsSuccess && r.Data is { } s) ApplyStorage(d, s.Capacity, s.HasProtection, s.ProtectionExpiry, s.Items);
            }
            else
            {
                var r = await client.GetSmartSwitchInfoAsync(d.EntityId);
                if (r.IsSuccess && r.Data != null) d.IsOn = r.Data.IsActive;
            }
            Save();
        }
        catch (Exception e)
        {
            Log.Error($"rust+ device {d.Name}", e);
        }
    }

    static void OnEntityValue(ulong id, bool active)
    {
        var d = Data.Devices.FirstOrDefault(x => x.EntityId == id && x.ServerId == _clientServer);
        if (d == null) return;
        bool wasOn = d.IsOn == true;
        d.IsOn = active;
        Save();
        if (d.Type == 2 && active && !wasOn) _ = RunAlarmRulesAsync(d);
    }

    static void OnStorageChanged(ulong id, int? capacity, bool? protection, DateTime expiry, IEnumerable<RustPlusApi.Data.Entities.StorageMonitorItemInfo>? items)
    {
        var d = Data.Devices.FirstOrDefault(x => x.EntityId == id && x.ServerId == _clientServer);
        if (d == null) return;
        ApplyStorage(d, capacity, protection, expiry, items);
        Save();
    }

    static void ApplyStorage(PairedDevice d, int? capacity, bool? protection, DateTime expiry, IEnumerable<RustPlusApi.Data.Entities.StorageMonitorItemInfo>? items)
    {
        d.Capacity = capacity ?? d.Capacity;
        d.HasProtection = protection;
        var utc = expiry.Kind == DateTimeKind.Local ? expiry.ToUniversalTime() : DateTime.SpecifyKind(expiry, DateTimeKind.Utc);
        d.ProtectedUntilUtc = utc.Year > 2000 && utc > DateTime.UtcNow ? utc : null;
        d.Items = items?.Select(i => new StoredItem { Id = i.Id, Quantity = i.Quantity ?? 0, Blueprint = i.IsItemBlueprint == true }).ToList() ?? new();
        d.StorageReadUtc = DateTime.UtcNow;
    }

    /// <summary>Warns once when a cupboard has less upkeep than the user's limit, and again only after it was topped up.</summary>
    static void CheckUpkeep()
    {
        var warn = TimeSpan.FromHours(Math.Max(1, Data.UpkeepWarnHours));
        foreach (var d in Data.Devices.Where(d => d.ServerId == _clientServer && d.IsCupboard && d.StorageReadUtc != null).ToList())
        {
            var left = d.ProtectedUntilUtc is { } until ? until - DateTime.UtcNow : TimeSpan.Zero;
            if (left < warn && !d.UpkeepWarned)
            {
                d.UpkeepWarned = true;
                Save();
                Emit(RustEvent.Upkeep, left <= TimeSpan.Zero
                    ? $"Шкаф «{d.Name}»: апкип закончился, постройки гниют"
                    : $"Шкаф «{d.Name}»: апкипа осталось на {FormatDuration(left)}",
                    english: left <= TimeSpan.Zero ? $"TC \"{d.Name}\": upkeep ran out, the base is decaying" : $"TC \"{d.Name}\": {FormatDuration(left, true)} of upkeep left");
            }
            else if (left > warn + TimeSpan.FromMinutes(30) && d.UpkeepWarned)
            {
                d.UpkeepWarned = false;
                Save();
            }
        }
    }

    /// <summary>Upkeep of a cupboard in the interface language.</summary>
    public static string UpkeepText(PairedDevice d) => Upkeep(d, Loc.En);

    /// <summary>The same in the language of the team chat (!lang).</summary>
    static string UpkeepChat(PairedDevice d) => Upkeep(d, English);

    static string Upkeep(PairedDevice d, bool en) =>
        d.StorageReadUtc == null ? (en ? "no data" : "нет данных")
        : d.ProtectedUntilUtc is { } until && until > DateTime.UtcNow ? (en ? "upkeep " : "апкип ") + FormatDuration(until - DateTime.UtcNow, en)
        : en ? "upkeep ran out" : "апкип закончился";

    public static async Task<bool> SetSwitchAsync(PairedDevice d, bool on)
    {
        if (_client is not { } client || !ServerConnected) return false;
        var r = await client.SetSmartSwitchValueAsync(d.EntityId, on);
        if (r.IsSuccess) { d.IsOn = on; Save(); }
        return r.IsSuccess;
    }

    /// <summary>Map grid like in game: 146.3 m squares, letters left to right, numbers top to bottom.</summary>
    public static string Grid(float x, float y)
    {
        if (_mapSize <= 0) return "";
        const double cell = 146.3;
        int col = Math.Clamp((int)(x / cell), 0, 51), row = Math.Clamp((int)((_mapSize - y) / cell), 0, 99);
        string letters = col < 26 ? ((char)('A' + col)).ToString() : $"{(char)('A' + col / 26 - 1)}{(char)('A' + col % 26)}";
        return $"{letters}{row}";
    }
}
