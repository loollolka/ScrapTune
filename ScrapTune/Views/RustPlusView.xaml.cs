using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ScrapTune.Core;

namespace ScrapTune.Views;

public sealed record DeviceRow(PairedDevice Device)
{
    public string Name => Device.Name;
    public string Kind => Device.Type switch
    {
        1 => Device.Kind + (Device.IsOn == null ? Loc.T(" · состояние появится после подключения", " · state appears after connecting") : ""),
        2 => Device.Kind + (Device.IsOn == true ? Loc.T(" · сработала", " · triggered") : ""),
        3 when Device.IsCupboard => $"{Device.Kind} · {RustPlusService.UpkeepText(Device)}",
        _ => Device.Kind,
    };
    public string Contents => Device.Type == 3 && Device.StorageReadUtc != null
        ? (RustPlusService.StorageSummary(Device, 6) is { Length: > 0 } s ? s : Loc.T("пусто", "empty")) : "";
    public Visibility ContentsVisibility => Contents.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public bool? IsOn => Device.IsOn;
    public Visibility SwitchVisibility => Device.Type == 1 ? Visibility.Visible : Visibility.Collapsed;
}

public sealed record CommandRow(CustomCommand Command)
{
    public string Title => "!" + Command.Name;
    public string Details => RustPlusService.Describe(Command);
}

public sealed record TeamRow(TeamMemberState Member, BotRole Role)
{
    public string Name => Member.Name;
    public string Status => Member.Status;
    public string RoleText => Role switch { BotRole.Owner => Loc.T("Владелец", "Owner"), BotRole.Admin => Loc.T("Админ", "Admin"), BotRole.Moderator => Loc.T("Модератор", "Moderator"), _ => Loc.T("Каждый", "Everyone") };
    public bool CanChange => Role != BotRole.Owner;
}

public sealed record RuleRow(AutoRule Rule)
{
    public string Text => RustPlusService.Describe(Rule);
}

public partial class RustPlusView : UserControl, IRefreshable
{
    const string Command = "npx @liamcottle/rustplus.js fcm-register";
    bool _loading;
    int _chatCount = -1;
    readonly Dictionary<RustEvent, (CheckBox Windows, CheckBox Chat)> _routeBoxes = new();

    public RustPlusView()
    {
        InitializeComponent();
        HowTo.Text =
            Loc.T("Если вход через Steam не работает, получите файл доступа (один раз):\n", "If the Steam sign-in does not work, get an access file (once):\n") +
            Loc.T("1. Установите Node.js (версия LTS) с официального сайта.\n", "1. Install Node.js (LTS version) from the official website.\n") +
            Loc.T($"2. Откройте «Командную строку» и выполните: {Command}\n", $"2. Open “Command Prompt” and run: {Command}\n") +
            Loc.T("3. Откроется Chrome со страницей Facepunch — войдите через Steam, как в мобильном Rust+.\n", "3. Chrome opens a Facepunch page: sign in with Steam, as in the mobile Rust+ app.\n") +
            Loc.T("4. В папке, где запускали команду (обычно C:\\Users\\<вы>), появится файл rustplus.config.json — импортируйте его сюда.\n", "4. The folder where you ran the command (usually C:\\Users\\<you>) gets a rustplus.config.json file: import it here.\n") +
            Loc.T("rustplus.js — сторонняя открытая утилита; файл хранится только у вас, ScrapTune сохраняет его зашифрованным.", "rustplus.js is a third-party open-source tool; the file stays only with you, and ScrapTune stores it encrypted.");
        BuildRouteRows();
        RustPlusService.Changed += () => Dispatcher.BeginInvoke(Refresh);
        Refresh();
    }

    void BuildRouteRows()
    {
        foreach (var info in RustPlusService.Events)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            var label = new TextBlock { Text = info.Title, VerticalAlignment = VerticalAlignment.Center };
            bool removed = RustPlusService.IsRemovedByFacepunch(info.Event);
            if (removed)
            {
                label.Text += Loc.T(" · отключено Facepunch", " · removed by Facepunch");
                label.Foreground = (System.Windows.Media.Brush)FindResource("Muted");
                label.ToolTip = RustPlusService.RemovedByFacepunch;
            }
            var windows = new CheckBox { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0), ToolTip = Loc.T("Уведомление Windows", "Windows notification") };
            var chat = new CheckBox
            {
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0), ToolTip = Loc.T("Сообщение в командный чат игры", "Message to the in-game team chat"),
                Visibility = info.ChatAllowed ? Visibility.Visible : Visibility.Hidden,
            };
            if (removed) windows.IsEnabled = chat.IsEnabled = false;
            Grid.SetColumn(windows, 1);
            Grid.SetColumn(chat, 2);
            row.Children.Add(label);
            row.Children.Add(windows);
            row.Children.Add(chat);
            var ev = info.Event;
            windows.Click += (_, _) => SetRoute(ev, windows: windows.IsChecked == true, chat: null);
            chat.Click += (_, _) => SetRoute(ev, windows: null, chat: chat.IsChecked == true);
            _routeBoxes[ev] = (windows, chat);
            RouteRows.Children.Add(row);
        }
    }

    void SetRoute(RustEvent e, bool? windows, bool? chat)
    {
        if (_loading) return;
        var route = RustPlusService.RouteOf(e);
        if (windows is { } w) route.Windows = w;
        if (chat is { } c) route.Chat = c;
        RustPlusService.Data.Routes[e] = route;
        RustPlusService.Save();
    }

    public void Refresh()
    {
        _loading = true;
        var d = RustPlusService.Data;
        bool has = RustPlusService.HasCredentials;
        AccessState.Text = !has ? Loc.T("Не подключено. Нажмите «Войти через Steam».", "Not connected. Press “Sign in with Steam”.")
            : RustPlusService.PushConnected ? Loc.T("Подключено: привязка, сигнализации и уведомления Rust+ приходят в ScrapTune.", "Connected: pairing, alarms and Rust+ notifications come to ScrapTune.")
            : Loc.T("Файл импортирован, подключаемся к уведомлениям Rust+…", "File imported, connecting to Rust+ notifications…") + (RustPlusService.LastError is { } e ? Loc.T($" Ошибка: {e}", $" Error: {e}") : "");
        ForgetButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        HowToPanel.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        if (!_signingIn)
        {
            var exp = RustPlusService.AuthTokenExpiresUtc;
            SignInState.Text = RustPlusService.HasAuthToken
                ? (exp is { } until
                    ? Loc.T($"Вход в Rust+ действует до {until.ToLocalTime():g}. Потом нажмите «Войти через Steam» ещё раз.", $"The Rust+ sign-in is valid until {until.ToLocalTime():g}. Then press “Sign in with Steam” again.")
                    : Loc.T("Вход в Rust+ выполнен.", "Signed in to Rust+."))
                : d.AuthTokenProtected != null
                    ? Loc.T("Вход в Rust+ истёк (он действует 14 дней): нажмите «Войти через Steam».", "The Rust+ sign-in expired (it lasts 14 days): press “Sign in with Steam”.")
                    : Loc.T("Для подключения к серверам нужен вход в Rust+ через Steam (так теперь работает и официальное приложение).", "Connecting to servers needs a Rust+ sign-in through Steam (the official app works this way now too).");
        }

        Servers.ItemsSource = d.Servers.ToList();
        var active = d.Servers.FirstOrDefault(s => s.Id == d.ActiveServer);
        bool online = RustPlusService.ServerConnected && active != null && RustPlusService.ConnectedServer == active.Id;
        ServerState.Text = d.Servers.Count == 0
            ? Loc.T("В игре: ESC → Rust+ → «Привязать сервер». Сервер появится здесь автоматически.", "In game: ESC → Rust+ → “Pair server”. The server appears here automatically.")
            : active == null ? Loc.T("Выберите активный сервер.", "Pick the active server.")
            : online ? Loc.T($"Подключено к «{active.Name}».", $"Connected to “{active.Name}”.")
            : !RustPlusService.HasAuthToken && !active.HasAddress ? Loc.T($"Чтобы подключиться к «{active.Name}», войдите в Rust+ через Steam (кнопка выше).", $"To connect to “{active.Name}”, sign in to Rust+ through Steam (button above).")
            : Loc.T($"Подключаемся к «{active.Name}»…", $"Connecting to “{active.Name}”…") + (RustPlusService.LastError is { } err ? Loc.T($" Ошибка: {err}", $" Error: {err}") : "");
        MapButton.IsEnabled = online && RustPlusService.Map != null;
        MapButton.ToolTip = MapButton.IsEnabled ? null : Loc.T("Карта появится после подключения к серверу", "The map appears after connecting to a server");
        ToolTipService.SetShowOnDisabled(MapButton, true);

        Devices.ItemsSource = d.Devices.Where(x => x.ServerId == d.ActiveServer).Select(x => new DeviceRow(x)).ToList();

        var commands = RustPlusService.CommandsFor(active?.Id);
        CommandsList.ItemsSource = commands.Select(c => new CommandRow(c)).ToList();
        AddCommandButton.IsEnabled = active != null;
        CommandsHint.Text = active == null ? Loc.T("Сначала привяжите сервер: команды работают с устройствами конкретного сервера.", "Pair a server first: commands work with the devices of a specific server.")
            : commands.Count == 0 ? Loc.T("Свои слова для командного чата. Например, «!база» включает свет и турели разом, «!печки» включает печки на 10 минут, «!код» отвечает кодом от двери.", "Your own words for team chat. For example, “!base” turns on lights and turrets at once, “!heaters” turns heaters on for 10 minutes, “!code” replies with the door code.")
            : Loc.T($"Команды для «{active.Name}». Пишутся в командный чат игры.", $"Commands for “{active.Name}”. Type them in the in-game team chat.");

        var rules = RustPlusService.RulesFor(active?.Id);
        RulesList.ItemsSource = rules.Select(r => new RuleRow(r)).ToList();
        AddRuleButton.IsEnabled = active != null;
        RulesHint.Text = active == null ? Loc.T("Сначала привяжите сервер.", "Pair a server first.")
            : rules.Count == 0 ? Loc.T("Например: когда сработает сигнализация — включить турели (!база); ночью включать свет, утром выключать. Действия берутся из «Своих команд».", "For example: when the alarm fires, turn on the turrets (!base); at night turn the lights on, in the morning off. Actions come from “Custom commands”.")
            : Loc.T("Срабатывает, пока ScrapTune запущен и подключён к серверу.", "Works while ScrapTune is running and connected to the server.");

        // Facepunch stopped sending vending machines to Rust+ (6 August 2026); search stays off until they bring it back.
        ShopsState.Text = RustPlusService.RemovedByFacepunch;

        var team = RustPlusService.Team.OrderByDescending(t => t.Online).ThenBy(t => t.Name).ToList();
        Team.ItemsSource = team.Select(t => new TeamRow(t, RustPlusService.RoleOf(t.SteamId))).ToList();
        RolesHint.Visibility = team.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var p = d.Prefix;
        BuiltInHint.Text =
            Loc.T($"Встроенные команды (знак вызова «{p}», ответы на {(d.Lang == "en" ? "английском" : "русском")}{(d.ChatMuted ? ", уведомления в чат выключены через !mute" : "")}):\n", $"Built-in commands (command sign “{p}”, replies in {(d.Lang == "en" ? "English" : "Russian")}{(d.ChatMuted ? ", chat notifications muted with !mute" : "")}):\n") +
            Loc.T($"{p}help — список, {p}help <команда> — подробнее · {p}pop · {p}time · {p}wipe · {p}seed\n", $"{p}help — list, {p}help <command> — details · {p}pop · {p}time · {p}wipe · {p}seed\n") +
            Loc.T($"{p}online · {p}alive · {p}prox · {p}afk · {p}steamid · {p}timer 15 печки · {p}devices · {p}on/{p}off/{p}toggle <имя>\n", $"{p}online · {p}alive · {p}prox · {p}afk · {p}steamid · {p}timer 15 heaters · {p}devices · {p}on/{p}off/{p}toggle <name>\n") +
            Loc.T($"{p}craft · {p}recycle · {p}item · {p}decay <что> · {p}upkeep\n", $"{p}craft · {p}recycle · {p}item · {p}decay <what> · {p}upkeep\n") +
            Loc.T($"Слежка: {p}spy <id|ссылка> · {p}spylist · {p}enemies · {p}spydel · {p}spygroupadd/{p}spygroupdel/{p}spygrouplist · {p}find · {p}findid · {p}cfind · {p}cspy\n", $"Tracking: {p}spy <id|link> · {p}spylist · {p}enemies · {p}spydel · {p}spygroupadd/{p}spygroupdel/{p}spygrouplist · {p}find · {p}findid · {p}cfind · {p}cspy\n") +
            Loc.T("Старые русские слова (!онлайн, !время, !вкл…) тоже работают. Всё работает, пока ScrapTune запущен (можно свёрнутым в трей).", "Russian command words (!онлайн, !время, !вкл…) work too. Everything works while ScrapTune is running (it can be minimized to the tray).");
        TeamEmpty.Visibility = team.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var chat = RustPlusService.ChatLines;
        if (chat.Count != _chatCount)
        {
            _chatCount = chat.Count;
            ChatList.ItemsSource = chat;
            ChatScroll.ScrollToEnd();
        }
        ChatEmpty.Visibility = chat.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChatInput.IsEnabled = ChatSend.IsEnabled = online;

        JournalList.ItemsSource = d.Journal.Take(100).ToList();

        foreach (var (ev, boxes) in _routeBoxes)
        {
            var route = RustPlusService.RouteOf(ev);
            boxes.Windows.IsChecked = route.Windows;
            boxes.Chat.IsChecked = route.Chat;
        }
        if (!UpkeepHours.IsKeyboardFocused) UpkeepHours.Text = d.UpkeepWarnHours.ToString();
        NChat.IsChecked = d.ChatCommands;
        _loading = false;
    }

    async void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = Loc.T("Файл доступа Rust+ (rustplus.config.json)|*.json", "Rust+ access file (rustplus.config.json)|*.json"),
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            RustPlusService.ImportConfig(dialog.FileName);
            await RustPlusService.StartPushAsync();
            Dialogs.Info("Rust+", Loc.T("Готово. Теперь в игре: ESC → Rust+ → «Привязать сервер» — сервер появится в ScrapTune.\n\nФайл rustplus.config.json можно удалить: ScrapTune сохранил нужное у себя в зашифрованном виде.", "Done. Now in game: ESC → Rust+ → “Pair server”, and the server appears in ScrapTune.\n\nYou can delete rustplus.config.json: ScrapTune keeps what it needs, encrypted."));
        }
        catch (Exception ex)
        {
            Log.Error("rust+ import", ex);
            Dialogs.Error("Rust+", ex.Message);
        }
        Refresh();
    }

    bool _signingIn;

    async void OnSignIn(object sender, RoutedEventArgs e)
    {
        _signingIn = true;
        SignInButton.IsEnabled = false;
        SignInState.Text = Loc.T("Открываем окно браузера: войдите в Steam и подтвердите вход в Rust+. Окно закроется само.", "Opening a browser window: sign in to Steam and confirm the Rust+ sign-in. The window closes by itself.");
        try
        {
            await RustPlusService.SignInWithSteamAsync();
            Dialogs.Info("Rust+", Loc.T("Вход в Rust+ выполнен. Если сервер уже привязан, ScrapTune подключится к нему сам. Если нет: в игре ESC → Rust+ → «Привязать сервер».", "Signed in to Rust+. If a server is already paired, ScrapTune connects to it by itself. If not: in game ESC → Rust+ → “Pair server”."));
        }
        catch (Exception ex)
        {
            Log.Error("rust+ steam sign-in", ex);
            Dialogs.Error(Loc.T("Вход через Steam", "Steam sign-in"), ex.Message);
        }
        _signingIn = false;
        SignInButton.IsEnabled = true;
        Refresh();
    }

    void OnForget(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(Loc.T("Удалить доступ Rust+?", "Remove Rust+ access?"), Loc.T("Из ScrapTune удалятся доступ, все привязанные серверы, устройства, команды и автоматика. Снова подключиться можно будет через импорт файла.", "ScrapTune will remove the access, all paired servers, devices, commands and automations. You can connect again by importing the file."), Loc.T("Удалить", "Remove"), danger: true)) return;
        RustPlusService.Forget();
        Refresh();
    }

    void OnNode(object sender, RoutedEventArgs e) => Shell.Open("https://nodejs.org/");

    void OnCopyCommand(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(Command);
        AccessState.Text = Loc.T("Команда скопирована: ", "Command copied: ") + Command;
    }

    void OnMap(object sender, RoutedEventArgs e) => MapWindow.ShowSingle();

    void OnMap3D(object sender, RoutedEventArgs e) => Map3DWindow.ShowSingle();

    void OnServerLoaded(object sender, RoutedEventArgs e)
    {
        var rb = (RadioButton)sender;
        _loading = true;
        rb.IsChecked = ((PairedServer)rb.Tag).Id == RustPlusService.Data.ActiveServer;
        _loading = false;
    }

    async void OnActiveServer(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var server = (PairedServer)((RadioButton)sender).Tag;
        if (RustPlusService.Data.ActiveServer == server.Id) return;
        RustPlusService.Data.ActiveServer = server.Id;
        RustPlusService.Save();
        RustPlusService.Disconnect();
        await RustPlusService.ConnectActiveAsync();
    }

    void OnRemoveServer(object sender, RoutedEventArgs e)
    {
        var server = (PairedServer)((Button)sender).Tag;
        if (!Dialogs.Confirm(Loc.T("Убрать сервер?", "Remove the server?"), Loc.T($"«{server.Name}» и его устройства, команды и автоматика будут убраны из ScrapTune.", $"“{server.Name}” and its devices, commands and automations will be removed from ScrapTune."), Loc.T("Убрать", "Remove"), danger: true)) return;
        var d = RustPlusService.Data;
        d.Servers.Remove(server);
        d.Devices.RemoveAll(x => x.ServerId == server.Id);
        d.Commands.RemoveAll(x => x.ServerId == server.Id);
        d.Timers.RemoveAll(x => x.ServerId == server.Id);
        d.Automations.RemoveAll(x => x.ServerId == server.Id);
        if (d.ActiveServer == server.Id)
        {
            d.ActiveServer = d.Servers.FirstOrDefault()?.Id;
            RustPlusService.Disconnect();
        }
        RustPlusService.Save();
    }

    void OnAddCommand(object sender, RoutedEventArgs e)
    {
        if (RustPlusService.Data.ActiveServer is not { } server) return;
        if (CommandEditor.Edit(server, null)) Refresh();
    }

    void OnEditCommand(object sender, RoutedEventArgs e)
    {
        var command = (CustomCommand)((Button)sender).Tag;
        if (CommandEditor.Edit(command.ServerId, command)) Refresh();
    }

    void OnRemoveCommand(object sender, RoutedEventArgs e)
    {
        var command = (CustomCommand)((Button)sender).Tag;
        if (!Dialogs.Confirm(Loc.T("Удалить команду?", "Delete the command?"), Loc.T($"«!{command.Name}» перестанет работать в чате.", $"“!{command.Name}” will stop working in chat."), Loc.T("Удалить", "Delete"), danger: true)) return;
        RustPlusService.RemoveCommand(command);
        Refresh();
    }

    void OnRole(object sender, RoutedEventArgs e)
    {
        var row = (TeamRow)((Button)sender).Tag;
        var next = row.Role switch { BotRole.Everyone => BotRole.Moderator, BotRole.Moderator => BotRole.Admin, _ => BotRole.Everyone };
        RustPlusService.SetRole(row.Member.SteamId, next);
        Refresh();
    }

    void OnAddRule(object sender, RoutedEventArgs e)
    {
        if (RustPlusService.Data.ActiveServer is not { } server) return;
        if (AutomationEditor.Add(server)) Refresh();
    }

    void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        var rule = (AutoRule)((Button)sender).Tag;
        if (!Dialogs.Confirm(Loc.T("Удалить правило?", "Delete the rule?"), RustPlusService.Describe(rule), Loc.T("Удалить", "Delete"), danger: true)) return;
        RustPlusService.RemoveRule(rule);
        Refresh();
    }

    void OnShopSearch(object sender, RoutedEventArgs e)
    {
        var query = ShopQuery.Text.Trim();
        if (query.Length == 0) return;
        if (!RustPlusService.ServerConnected)
        {
            ShopResults.ItemsSource = null;
            ShopsState.Text = Loc.T("Нет подключения к серверу, поэтому автоматы не видны. Они появятся, когда ScrapTune подключится (см. карточку «Серверы»).", "Not connected to a server, so vending machines are not visible. They appear when ScrapTune connects (see the “Servers” card).");
            return;
        }
        if (RustPlusService.Shops.Count == 0)
        {
            ShopResults.ItemsSource = null;
            ShopsState.Text = Loc.T("На карте сейчас нет торговых автоматов игроков.", "There are no player vending machines on the map right now.");
            return;
        }
        var hits = RustPlusService.SearchShops(query);
        ShopResults.ItemsSource = hits.Take(30).ToList();
        ShopsState.Text = hits.Count > 0 ? Loc.T($"Нашлось предложений: {hits.Count}, сначала дешёвые.", $"Offers found: {hits.Count}, cheapest first.")
            : RustItems.Find(query).Count == 0 ? Loc.T($"Не знаю предмет «{query}». Попробуйте английское название из игры.", $"Unknown item “{query}”. Try the English name from the game.")
            : Loc.T($"«{query}» сейчас никто не продаёт.", $"Nobody is selling “{query}” right now.");
    }

    void OnShopKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnShopSearch(sender, e);
    }

    async void OnChatSend(object sender, RoutedEventArgs e)
    {
        var text = ChatInput.Text.Trim();
        if (text.Length == 0) return;
        ChatInput.IsEnabled = false;
        if (await RustPlusService.SendChatAsync(text)) ChatInput.Clear();
        else Dialogs.Error(Loc.T("Командный чат", "Team chat"), Loc.T("Не удалось отправить. Проверьте, что ScrapTune подключён к серверу.", "Could not send. Check that ScrapTune is connected to the server."));
        ChatInput.IsEnabled = true;
        ChatInput.Focus();
    }

    void OnChatKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnChatSend(sender, e);
    }

    async void OnSwitch(object sender, RoutedEventArgs e)
    {
        var box = (CheckBox)sender;
        var row = (DeviceRow)box.Tag;
        bool want = row.Device.IsOn != true;
        if (!await RustPlusService.SetSwitchAsync(row.Device, want))
            Dialogs.Error("Rust+", Loc.T("Не удалось переключить. Проверьте, что ScrapTune подключён к серверу.", "Could not switch. Check that ScrapTune is connected to the server."));
        Refresh();
    }

    void OnUpkeepHours(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(UpkeepHours.Text.Trim(), out var h) && h is >= 1 and <= 72)
        {
            RustPlusService.Data.UpkeepWarnHours = h;
            RustPlusService.Save();
        }
        else UpkeepHours.Text = RustPlusService.Data.UpkeepWarnHours.ToString();
    }

    void OnUpkeepKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnUpkeepHours(sender, e);
    }

    void OnChatCommandsFlag(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RustPlusService.Data.ChatCommands = NChat.IsChecked == true;
        RustPlusService.Save();
    }
}
