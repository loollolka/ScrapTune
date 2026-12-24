using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class StatsView : UserControl
{
    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo(Loc.En ? "en-US" : "ru-RU");

    public StatsView()
    {
        InitializeComponent();
        KeyCard.Visibility = Settings.Current.SteamApiKey == null ? Visibility.Visible : Visibility.Collapsed;
        MeButton.Visibility = MySteamId() == null ? Visibility.Collapsed : Visibility.Visible;
        ShowRecent();
    }

    /// <summary>The user's own account, known from a Rust+ pairing.</summary>
    static string? MySteamId() =>
        RustPlusService.Data.Servers.Select(s => s.PlayerId).FirstOrDefault(id => id > 0) is var id and > 0 ? id.ToString() : null;

    void OnKeyHelp(object sender, RoutedEventArgs e) => Shell.Open("https://steamcommunity.com/dev/apikey");

    void OnSaveKey(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Password.Trim();
        if (key.Length != 32)
        {
            Dialogs.Error(Loc.T("Ключ", "Key"), Loc.T("Ключ Steam Web API — 32 символа из цифр и букв A–F.", "A Steam Web API key is 32 characters of digits and letters A–F."));
            return;
        }
        Settings.Current.SteamApiKey = key;
        Settings.Save();
        KeyBox.Clear();
        KeyCard.Visibility = Visibility.Collapsed;
        SearchState.Text = Loc.T("Ключ сохранён. Можно искать игроков.", "Key saved. You can search for players.");
    }

    void ShowRecent()
    {
        Recent.Children.Clear();
        foreach (var item in Settings.Current.StatsHistory.Take(10))
        {
            var parts = item.Split('|', 2);
            var b = new Button { Content = parts.Length > 1 ? parts[1] : parts[0], Tag = parts[0], Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4) };
            b.Click += (_, _) => Lookup((string)b.Tag);
            Recent.Children.Add(b);
        }
    }

    void OnMe(object sender, RoutedEventArgs e)
    {
        if (MySteamId() is { } id) Lookup(id);
    }

    async void OnFind(object sender, RoutedEventArgs e)
    {
        var key = Settings.Current.SteamApiKey;
        if (key == null)
        {
            KeyCard.Visibility = Visibility.Visible;
            SearchState.Text = Loc.T("Сначала сохраните ключ Steam Web API.", "Save the Steam Web API key first.");
            return;
        }
        if (Query.Text.Trim().Length == 0) return;

        FindButton.IsEnabled = false;
        SearchState.Text = Loc.T("Загружаем профиль…", "Loading the profile…");
        Result.Children.Clear();
        try
        {
            var api = new SteamApi(key);
            var id = await api.ResolveAsync(Query.Text) ?? throw new InvalidOperationException(Loc.T("Профиль не найден.", "Profile not found."));
            var profile = await api.LoadAsync(id);
            Show(profile);
            Settings.Current.StatsHistory.RemoveAll(h => h.StartsWith(id));
            Settings.Current.StatsHistory.Insert(0, $"{id}|{profile.Name}");
            if (Settings.Current.StatsHistory.Count > 30) Settings.Current.StatsHistory.RemoveRange(30, Settings.Current.StatsHistory.Count - 30);
            Settings.Save();
            ShowRecent();
            SearchState.Text = profile.IsPublic ? "" : Loc.T("Профиль скрыт: Steam отдаёт только имя, статус и баны.", "The profile is private: Steam only gives the name, status and bans.");
        }
        catch (System.Net.Http.HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            SearchState.Text = Loc.T("Steam отклонил ключ. Проверьте его и сохраните заново.", "Steam rejected the key. Check it and save it again.");
            KeyCard.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            Log.Error("stats", ex);
            SearchState.Text = ex.Message;
        }
        FindButton.IsEnabled = true;
    }

    /// <summary>Opens a player's stats from another page (e.g. «Слежка»).</summary>
    public void Lookup(string steamId)
    {
        Query.Text = steamId;
        OnFind(this, new RoutedEventArgs());
    }

#if DEBUG
    /// <summary>UI check: the whole page, however tall, as a PNG.</summary>
    public void SaveSnapshot(string path)
    {
        var content = (FrameworkElement)Result.Parent;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(B("Bg"), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        }
        var bmp = new RenderTargetBitmap((int)content.ActualWidth, (int)Math.Min(content.ActualHeight, 12000), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        png.Save(file);
    }
#endif

    // ---- building blocks ----------------------------------------------------------------------------

    Style S(string key) => (Style)FindResource(key);
    Brush B(string key) => (Brush)FindResource(key);
    static Brush Soft(Brush brush, double opacity) => new SolidColorBrush(((SolidColorBrush)brush).Color) { Opacity = opacity };

    Border Card(params UIElement[] children)
    {
        var sp = new StackPanel();
        foreach (var c in children) sp.Children.Add(c);
        return new Border { Style = S("CardBox"), Child = sp };
    }

    static UniformGrid Columns(int columns, IEnumerable<UIElement> items)
    {
        var grid = new UniformGrid { Columns = columns, Margin = new Thickness(0, 0, -8, 0) };
        foreach (var item in items) grid.Children.Add(item);
        return grid;
    }

    /// <summary>A list in the app's own dialog (friends, nicknames, sessions).</summary>
    static void ListDialog(string title, string text, IEnumerable<UIElement> rows)
    {
        var list = new StackPanel();
        foreach (var row in rows) list.Children.Add(row);
        var scroll = new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        AppDialog.Show(DialogKind.Info, title, text, Loc.T("Закрыть", "Close"), null, scroll, width: 540);
    }

    // ---- the page -----------------------------------------------------------------------------------

    void Show(PlayerProfile p)
    {
        Result.Children.Clear();
        var activity = PlayerAnalysis.Activity(p.SteamId);
        Result.Children.Add(Overview(p, activity));
        if (p.IsPublic && p.Stats.Count > 0)
        {
            Result.Children.Add(StatsCharts.SectionTitle(Loc.T("Бой", "Combat")));
            Result.Children.Add(Combat(p));
            var resources = PlayerAnalysis.Resources(p);
            if (resources.Count > 0)
            {
                Result.Children.Add(StatsCharts.SectionTitle(Loc.T("Ресурсы", "Resources")));
                Result.Children.Add(Columns(4, resources.Select(StatsCharts.Resource)));
            }
        }
        else if (p.IsPublic)
        {
            Result.Children.Add(Card(new TextBlock { Text = Loc.T("Статистика Rust скрыта", "Rust stats are hidden"), Style = S("H2") },
                new TextBlock { Text = Loc.T("Игрок закрыл «Детали игр» в настройках приватности Steam.", "The player hid “Game details” in Steam privacy settings."), Style = S("SubText") }));
        }

        Result.Children.Add(StatsCharts.SectionTitle(Loc.T("Активность", "Activity")));
        if (activity != null) ShowActivity(p, activity);
        else Result.Children.Add(NoHistory(p));

        if (p.IsPublic && p.Stats.Count > 0)
        {
            var signs = KdCheck.Analyze(p);
            if (signs.Count > 0) Result.Children.Add(Honesty(signs));
            Result.Children.Add(AllStats(p));
        }
    }

    UIElement Overview(PlayerProfile p, ActivityReport? activity)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(214) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        // Profile card.
        var profile = new StackPanel();
        if (Uri.TryCreate(p.Avatar, UriKind.Absolute, out var avatar))
            profile.Children.Add(new Border
            {
                Width = 76, Height = 76, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Left,
                Background = new ImageBrush(new BitmapImage(avatar)) { Stretch = Stretch.UniformToFill },
            });
        profile.Children.Add(new TextBlock { Text = p.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        var id = new Button { Content = p.SteamId, Style = S("Link"), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Loc.T("Скопировать SteamID", "Copy SteamID"), FontSize = 12 };
        id.Click += (_, _) => { Clipboard.SetText(p.SteamId); SearchState.Text = Loc.T("SteamID скопирован.", "SteamID copied."); };
        profile.Children.Add(id);

        var open = new Button { Content = Loc.T("Профиль в Steam", "Steam profile"), Margin = new Thickness(0, 12, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        open.Click += (_, _) => Shell.Open(p.ProfileUrl);
        profile.Children.Add(open);
        var names = new Button { Content = Loc.T("История ников", "Name history"), Margin = new Thickness(0, 8, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center };
        names.Click += (_, _) => ShowNames(p);
        profile.Children.Add(names);

        bool tracked = PlayerTracker.Data.Players.Any(t => t.SteamId == p.SteamId);
        var track = new Button
        {
            Content = tracked ? Loc.T("В слежке", "Tracked") : Loc.T("Следить за игроком", "Track this player"), IsEnabled = !tracked, Style = S("Primary"),
            Margin = new Thickness(0, 8, 0, 0), HorizontalContentAlignment = HorizontalAlignment.Center,
            ToolTip = Loc.T("Слежка сообщает, когда игрок заходит в Rust и на сервер, и копит историю его сессий", "Tracking tells you when the player starts Rust or joins a server, and builds a history of their sessions"),
        };
        track.Click += (_, _) => StartTracking(p);
        profile.Children.Add(track);
        grid.Children.Add(new Border { Style = S("CardBox"), Child = profile, Margin = new Thickness(0, 0, 8, 8) });

        // Tiles.
        double kills = PlayerAnalysis.Kills(p), deaths = PlayerAnalysis.Deaths(p);
        var friends = StatsCharts.Tile(p.Friends.Count > 0 ? Loc.T($"{p.Friends.Count} друзей", $"{p.Friends.Count} friends") : "—", p.Friends.Count > 0 ? Loc.T("Показать всех", "Show all") : Loc.T("Друзья скрыты", "Friends hidden"));
        if (p.Friends.Count > 0)
        {
            friends.Cursor = Cursors.Hand;
            friends.MouseLeftButtonUp += (_, _) => ShowFriends(p);
        }
        var tiles = new List<UIElement>
        {
            StatsCharts.Tile(p.RustHours is { } h ? Loc.T($"{h:0} ч", $"{h:0} h") : Loc.T("скрыто", "hidden"), Loc.T("Наиграно в Rust", "Played in Rust")),
            StatsCharts.Tile(p.Created?.ToString("d") ?? Loc.T("скрыта", "hidden"), Loc.T("Дата регистрации", "Registered")),
            StatsCharts.Tile(activity != null ? "≈ " + PlayerAnalysis.FormatHours(activity.OnServers) : "—", Loc.T("Часов на серверах", "Hours on servers"),
                tip: activity != null ? Loc.T($"По слежке ScrapTune с {activity.Since:d}", $"From ScrapTune tracking since {activity.Since:d}") : Loc.T("Считается по слежке ScrapTune — добавьте игрока в слежку", "Counted by ScrapTune tracking: add the player to tracking")),
            StatsCharts.Tile(p.SteamLevel?.ToString() ?? "—", Loc.T("Уровень Steam", "Steam level")),
            StatsCharts.Tile(deaths > 0 ? (kills / deaths).ToString("0.00") : "—", Loc.T("К/Д", "K/D")),
            StatsCharts.Tile(p.RustHours2Weeks is { } w ? Loc.T($"{w:0.#} ч", $"{w:0.#} h") : "—", Loc.T("За последние 2 недели", "Last 2 weeks")),
            StatsCharts.Tile(p.IsPublic ? Loc.T("Публичный", "Public") : Loc.T("Закрытый", "Private"), Loc.T("Тип профиля", "Profile type")),
            friends,
            StatsCharts.Tile(p.Status + (p.CurrentGame != null && p.ServerName == null ? $" · {p.CurrentGame}" : ""), Loc.T("Статус", "Status")),
            StatsCharts.Tile(p.ServerName ?? Loc.T("Нет активных серверов", "No active servers"), Loc.T("Активный сервер", "Active server"), tip: p.ServerAddress),
        };
        var right = new StackPanel();
        right.Children.Add(Columns(4, tiles.Take(8)));
        right.Children.Add(Columns(2, tiles.Skip(8)));

        bool clean = !p.VacBanned && p.GameBans == 0 && !p.CommunityBanned && p.EconomyBan == "none";
        var banText = clean ? Loc.T("Блокировки не обнаружены", "No bans found")
            : string.Join(" · ", new[]
            {
                p.VacBans > 0 ? $"VAC: {p.VacBans}" : null, p.GameBans > 0 ? Loc.T($"игровых: {p.GameBans}", $"game: {p.GameBans}") : null,
                p.CommunityBanned ? Loc.T("бан сообщества", "community ban") : null, p.EconomyBan != "none" ? Loc.T("трейд-бан", "trade ban") : null,
                p.VacBans + p.GameBans > 0 ? Loc.T($"последний {p.DaysSinceLastBan} дн. назад", $"last one {p.DaysSinceLastBan} days ago") : null,
            }.Where(x => x != null));
        var risk = PlayerAnalysis.Risk(p);
        var riskBrush = risk.Level == 2 ? B("Accent") : risk.Level == 1 ? new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)) : B("Bad");
        right.Children.Add(Columns(2, new UIElement[]
        {
            StatsCharts.Tile(clean ? Loc.T("Блокировок нет", "No bans") : Loc.T("Есть блокировки", "Has bans"), banText, B(clean ? "Good" : "Bad"),
                Loc.T("Баны Steam: VAC и игровые (в Rust это бан EAC). Баны на отдельных серверах Steam не хранит.", "Steam bans: VAC and game bans (in Rust a game ban is an EAC ban). Steam does not store bans on individual servers."), Soft(B(clean ? "Good" : "Bad"), 0.16)),
            StatsCharts.Tile(Loc.T($"Риск-скор: {risk.Score}", $"Risk score: {risk.Score}"), risk.Verdict, riskBrush,
                Loc.T("Примерная оценка от 0 до 100 по банам, возрасту аккаунта и странностям в статистике:\n", "A rough score from 0 to 100 based on bans, account age and oddities in the stats:\n") + string.Join("\n", risk.Reasons), Soft(riskBrush, 0.16)),
        }));
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        return grid;
    }

    UIElement Combat(PlayerProfile p)
    {
        var axes = PlayerAnalysis.Radar(p);
        double hits = PlayerAnalysis.PlayerHits(p), heads = PlayerAnalysis.Headshots(p);

        var figure = new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = StatsCharts.HitFigure(hits > 0 ? heads / hits : 0, PlayerAnalysis.ShotsFired(p)) };

        var radar = new StackPanel();
        radar.Children.Add(StatsCharts.Radar(axes));
        var type = new TextBlock { TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        type.Inlines.Add(new System.Windows.Documents.Run(Loc.T("Тип игрока: ", "Player type: ")) { Foreground = B("Sub") });
        type.Inlines.Add(new System.Windows.Documents.Run(PlayerAnalysis.PlayerType(axes)) { FontWeight = FontWeights.SemiBold });
        radar.Children.Add(type);
        var radarCard = new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = radar, ToolTip = Loc.T("Стиль игры по статистике Steam, каждая ось от 0 до 100. Наведите на точку, чтобы увидеть цифры.", "Play style from Steam stats; each axis goes from 0 to 100. Hover a dot to see the numbers.") };

        var gauges = PlayerAnalysis.Gauges(p);
        var right = new StackPanel();
        right.Children.Add(Columns(3, gauges.Select(g => (UIElement)new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = StatsCharts.Gauge(g) })));
        right.Children.Add(Columns(3, new UIElement[]
        {
            StatsCharts.Tile(PlayerAnalysis.Deaths(p).ToString("N0", Ru), Loc.T("Смерти", "Deaths")),
            StatsCharts.Tile(PlayerAnalysis.Kills(p).ToString("N0", Ru), Loc.T("Убийства", "Kills")),
            StatsCharts.Tile(heads.ToString("N0", Ru), Loc.T("В голову", "Headshots")),
        }));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(radarCard, 1);
        Grid.SetColumn(right, 2);
        grid.Children.Add(figure);
        grid.Children.Add(radarCard);
        grid.Children.Add(right);
        return grid;
    }

    UIElement NoHistory(PlayerProfile p)
    {
        bool tracked = PlayerTracker.Data.Players.Any(t => t.SteamId == p.SteamId);
        var text = new TextBlock
        {
            Style = S("SubText"), Margin = new Thickness(0, 4, 0, 0),
            Text = tracked
                ? Loc.T("Игрок уже в слежке, но сессий пока не записано. Календарь, топ серверов и графики появятся, как только он зайдёт в Rust при запущенном ScrapTune.", "The player is already tracked, but no sessions are recorded yet. The calendar, top servers and charts appear as soon as they start Rust while ScrapTune is running.")
                : Loc.T("Календарь активности, топ серверов, тренировочные серверы и история сессий собираются слежкой ScrapTune: бесплатного источника прошлых сессий нет. Добавьте игрока в слежку, и история начнёт копиться с этого момента (сервер виден, если у игрока открыты «Детали игр» в Steam).", "The activity calendar, top servers, training servers and session history are collected by ScrapTune tracking: there is no free source of past sessions. Add the player to tracking, and the history starts building from now (the server is visible if the player has “Game details” public in Steam)."),
        };
        var card = Card(new TextBlock { Text = tracked ? Loc.T("Истории пока нет", "No history yet") : Loc.T("История ещё не собирается", "History is not being collected yet"), Style = S("H2") }, text);
        if (!tracked)
        {
            var start = new Button { Content = Loc.T("Начать копить историю", "Start building history"), Style = S("Primary"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
            start.Click += (_, _) => StartTracking(p);
            ((StackPanel)card.Child).Children.Add(start);
        }
        return card;
    }

    void StartTracking(PlayerProfile p)
    {
        PlayerTracker.Add(new[] { (p.SteamId, p.Name) }, "");
        // Following yourself is only for the history: no notifications about your own logins.
        if (p.SteamId == MySteamId() && PlayerTracker.Data.Players.FirstOrDefault(t => t.SteamId == p.SteamId) is { } me)
        {
            me.Notify = false;
            PlayerTracker.Save();
        }
        _ = PlayerTracker.PollAsync(CancellationToken.None);
        Show(p);
    }

    void ShowActivity(PlayerProfile p, ActivityReport a)
    {
        var calendar = new ScrollViewer { Content = StatsCharts.Heatmap(a.HoursByDay), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Result.Children.Add(Card(
            new TextBlock { Text = Loc.T($"Календарь активности · по слежке ScrapTune с {a.Since:d}", $"Activity calendar · from ScrapTune tracking since {a.Since:d}"), Style = S("SubText"), Margin = new Thickness(0, 0, 0, 8) },
            calendar));
        Result.Children.Add(Columns(4, new UIElement[]
        {
            StatsCharts.Tile(a.Peak is { } peak ? $"{peak.Day.ToString(Loc.T("d MMMM", "MMMM d"), Ru)}, {PlayerAnalysis.FormatHours(TimeSpan.FromHours(peak.Hours))}" : "—", Loc.T("Пик активности", "Peak activity")),
            StatsCharts.Tile(a.BusyDays.Length > 0 ? a.BusyDays : "—", Loc.T("Чаще всего играет", "Plays most often")),
            StatsCharts.Tile(a.UsualHours.Length > 0 ? a.UsualHours : "—", Loc.T("Обычное время игры", "Usual play time")),
            StatsCharts.Tile(PlayerAnalysis.FormatHours(a.InRust), Loc.T("В Rust за время слежки", "In Rust while tracked")),
        }));

        if (a.Servers.Count == 0)
        {
            Result.Children.Add(Card(new TextBlock { Text = Loc.T("Серверы не видны", "Servers are not visible"), Style = S("H2") },
                new TextBlock { Text = Loc.T("Steam показывает, что игрок в Rust, но не показывает сервер: у него закрыты «Детали игр».", "Steam shows the player is in Rust, but not the server: their “Game details” are private."), Style = S("SubText") }));
            return;
        }

        UIElement ServerRow(int number, ServerHours s)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 16, 4), ToolTip = Loc.T($"{s.Name}\n{s.Address}\nпервый раз {s.FirstSeen:d}, последний {s.LastSeen:g}", $"{s.Name}\n{s.Address}\nfirst seen {s.FirstSeen:d}, last seen {s.LastSeen:g}") };
            var hours = new TextBlock { Text = PlayerAnalysis.FormatHours(s.Played), Style = S("SubText"), Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(hours, Dock.Right);
            row.Children.Add(hours);
            row.Children.Add(new TextBlock { Text = $"{number}. {s.Name}", TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
            return row;
        }

        var normal = a.Servers.Where(s => s.Mode == null).ToList();
        if (normal.Count > 0)
            Result.Children.Add(Card(new TextBlock { Text = Loc.T("Топ серверов игрока", "Player's top servers"), Style = S("H2"), Margin = new Thickness(0, 0, 0, 8) },
                Columns(2, normal.Take(10).Select((s, i) => ServerRow(i + 1, s)))));

        var training = a.Servers.Where(s => s.Mode != null).ToList();
        if (training.Count > 0)
        {
            Result.Children.Add(StatsCharts.SectionTitle(Loc.T("Тренировки", "Training")));
            var modes = training.GroupBy(s => s.Mode!).Select(g => (Mode: g.Key, Played: TimeSpan.FromTicks(g.Sum(s => s.Played.Ticks)))).OrderByDescending(m => m.Played).ToList();
            UIElement Pair(string left, string right)
            {
                var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var value = new TextBlock { Text = right, Style = S("SubText") };
                DockPanel.SetDock(value, Dock.Right);
                row.Children.Add(value);
                row.Children.Add(new TextBlock { Text = left });
                return row;
            }
            var list = new StackPanel();
            foreach (var (s, i) in training.Take(6).Select((s, i) => (s, i))) list.Children.Add(ServerRow(i + 1, s));
            var totals = new StackPanel
            {
                Children =
                {
                    Pair(Loc.T("Всего на тренировочных", "Total on training servers"), PlayerAnalysis.FormatHours(TimeSpan.FromTicks(training.Sum(s => s.Played.Ticks)))),
                    Pair(Loc.T("Режимов", "Modes"), modes.Count.ToString()),
                    Pair(Loc.T("Любимый режим", "Favorite mode"), modes[0].Mode),
                },
            };
            var byMode = new StackPanel();
            foreach (var m in modes) byMode.Children.Add(Pair(m.Mode, PlayerAnalysis.FormatHours(m.Played)));
            Result.Children.Add(Columns(3, new UIElement[]
            {
                new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = new StackPanel { Children = { new TextBlock { Text = Loc.T("Тренировочные серверы", "Training servers"), Style = S("H2"), Margin = new Thickness(0, 0, 0, 8) }, list } } },
                new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = new StackPanel { Children = { new TextBlock { Text = Loc.T("Итого", "Total"), Style = S("H2"), Margin = new Thickness(0, 0, 0, 8) }, totals } } },
                new Border { Style = S("CardBox"), Margin = new Thickness(0, 0, 8, 8), Child = new StackPanel { Children = { new TextBlock { Text = Loc.T("По режимам", "By mode"), Style = S("H2"), Margin = new Thickness(0, 0, 0, 8) }, byMode } } },
            }));
        }

        Result.Children.Add(StatsCharts.SectionTitle(Loc.T("История сессий", "Session history")));
        Result.Children.Add(Columns(2, a.Servers.Take(4).Select(SessionCard)));
    }

    UIElement SessionCard(ServerHours s)
    {
        var chart = new ContentControl { Content = StatsCharts.DayBars(s.Sessions, 30), Margin = new Thickness(0, 12, 0, 0) };
        var group = Guid.NewGuid().ToString("N");
        var month = new RadioButton { Content = Loc.T("1М", "1M"), GroupName = group, Style = S("Segment"), IsChecked = true, Margin = new Thickness(0, 0, 4, 0), ToolTip = Loc.T("Последние 30 дней", "Last 30 days") };
        var week = new RadioButton { Content = Loc.T("7ДН", "7D"), GroupName = group, Style = S("Segment"), Margin = new Thickness(0), ToolTip = Loc.T("Последние 7 дней", "Last 7 days") };
        month.Checked += (_, _) => chart.Content = StatsCharts.DayBars(s.Sessions, 30);
        week.Checked += (_, _) => chart.Content = StatsCharts.DayBars(s.Sessions, 7);

        var header = new DockPanel();
        var toggle = new StackPanel { Orientation = Orientation.Horizontal };
        toggle.Children.Add(month);
        toggle.Children.Add(week);
        DockPanel.SetDock(toggle, Dock.Right);
        header.Children.Add(toggle);
        header.Children.Add(new TextBlock { Text = s.Name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, ToolTip = s.Name });

        var all = new Button { Content = Loc.T("История сессий", "Session history"), Margin = new Thickness(0, 12, 0, 12), HorizontalContentAlignment = HorizontalAlignment.Center };
        all.Click += (_, _) => ListDialog(s.Name, Loc.T($"Сессий: {s.Sessions.Count}, всего {PlayerAnalysis.FormatHours(s.Played)}", $"Sessions: {s.Sessions.Count}, {PlayerAnalysis.FormatHours(s.Played)} in total"),
            s.Sessions.AsEnumerable().Reverse().Take(200).Select(x =>
            {
                var start = x.StartUtc.ToLocalTime();
                var row = new DockPanel { Margin = new Thickness(0, 4, 8, 4) };
                var length = new TextBlock { Text = RustPlusService.FormatDuration(TimeSpan.FromMinutes(Math.Max(1, Math.Round(x.Length.TotalMinutes))), Loc.En), Style = S("SubText") };
                DockPanel.SetDock(length, Dock.Right);
                row.Children.Add(length);
                row.Children.Add(new TextBlock { Text = Loc.T($"{start:g} — {(x.Closed ? (start + x.Length).ToString("t") : "сейчас")}", $"{start:g} — {(x.Closed ? (start + x.Length).ToString("t") : "now")}") });
                return (UIElement)row;
            }));

        var card = Card(header, chart, all, Columns(3, new UIElement[]
        {
            StatsCharts.Tile(s.FirstSeen.ToString("d"), Loc.T("Первое появление", "First seen")),
            StatsCharts.Tile(PlayerAnalysis.FormatHours(s.Played), Loc.T("Всего наиграно", "Total played")),
            StatsCharts.Tile(s.LastSeen.ToString("d"), Loc.T("Последний раз", "Last seen")),
        }));
        card.Margin = new Thickness(0, 0, 8, 8);
        return card;
    }

    UIElement Honesty(List<KdSign> signs)
    {
        var list = new StackPanel();
        foreach (var s in signs)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var mark = new TextBlock
            {
                Text = s.Suspicious ? "" : "",
                FontFamily = (FontFamily)FindResource("Icons"),
                Foreground = B(s.Suspicious ? "Bad" : "Good"),
                Width = 26,
            };
            DockPanel.SetDock(mark, Dock.Left);
            row.Children.Add(mark);
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = s.Title });
            texts.Children.Add(new TextBlock { Text = s.Text, Style = S("SubText") });
            row.Children.Add(texts);
            list.Children.Add(row);
        }
        bool any = signs.Any(s => s.Suspicious);
        return Card(
            new TextBlock { Text = any ? Loc.T("Честность K/D: есть подозрения", "K/D honesty: suspicious") : Loc.T("Честность K/D: выглядит честно", "K/D honesty: looks fair"), Style = S("H2"), Foreground = B(any ? "Bad" : "Good") },
            new TextBlock { Text = Loc.T("Примерная оценка по статистике Steam, не доказательство. Нафармленный K/D обычно выдают убийства почти без стрельбы или слишком много убийств на час игры.", "A rough estimate from Steam stats, not proof. Farmed K/D usually shows as kills with almost no shooting or too many kills per hour of play."), Style = S("SubText") },
            list);
    }

    UIElement AllStats(PlayerProfile p)
    {
        var groupsPanel = new StackPanel { Visibility = Visibility.Collapsed };
        var groups = p.Stats
            .Select(s => (Info: RustStatNames.Describe(s.Key, p.StatNames.GetValueOrDefault(s.Key)), Raw: s.Key, Value: s.Value))
            .GroupBy(s => s.Info.Group)
            .OrderBy(g => Array.IndexOf(RustStatNames.GroupOrder, g.Key));
        foreach (var group in groups)
        {
            var grid = new UniformGrid { Columns = 2 };
            foreach (var stat in group.OrderByDescending(s => s.Value))
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 24, 2), ToolTip = stat.Raw };
                var v = new TextBlock { Text = stat.Value.ToString("#,0", Ru), HorizontalAlignment = HorizontalAlignment.Right };
                DockPanel.SetDock(v, Dock.Right);
                row.Children.Add(v);
                row.Children.Add(new TextBlock { Text = stat.Info.Title, Style = S("SubText") });
                grid.Children.Add(row);
            }
            groupsPanel.Children.Add(Card(new TextBlock { Text = group.Key, Style = S("H2"), Margin = new Thickness(0, 0, 0, 8) }, grid));
        }
        var toggle = new Button { Content = Loc.T($"Показать все показатели ({p.Stats.Count})", $"Show all stats ({p.Stats.Count})"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 12) };
        toggle.Click += (_, _) =>
        {
            bool show = groupsPanel.Visibility != Visibility.Visible;
            groupsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = show ? Loc.T("Скрыть все показатели", "Hide all stats") : Loc.T($"Показать все показатели ({p.Stats.Count})", $"Show all stats ({p.Stats.Count})");
        };
        return new StackPanel { Children = { toggle, groupsPanel } };
    }

    void ShowFriends(PlayerProfile p)
    {
        ListDialog(Loc.T($"Друзья {p.Name}", $"{p.Name}'s friends"), Loc.T($"Всего {p.Friends.Count}. Нажмите на друга, чтобы открыть его статистику.", $"{p.Friends.Count} in total. Click a friend to open their stats."),
            p.Friends.OrderBy(f => f.Since).Select(f =>
            {
                var b = new Button { HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 8, 12, 8) };
                var row = new DockPanel();
                var since = new TextBlock { Text = Loc.T($"с {f.Since:d}", $"since {f.Since:d}"), Style = S("SubText"), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(since, Dock.Right);
                row.Children.Add(since);
                row.Children.Add(new TextBlock { Text = f.Name, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
                b.Content = row;
                b.Click += (_, _) =>
                {
                    Window.GetWindow(b)?.Close();
                    Lookup(f.SteamId);
                };
                return (UIElement)b;
            }));
    }

    void ShowNames(PlayerProfile p)
    {
        var rows = new List<(string Name, DateTime? When, string Source)>();
        rows.AddRange(p.Aliases.Select(a => (a.Name, a.When, "Steam")));
        if (PlayerTracker.Data.Players.FirstOrDefault(t => t.SteamId == p.SteamId) is { } tracked)
            rows.AddRange(tracked.Names.Select(n => (n.Name, (DateTime?)n.Time, Loc.T("слежка", "tracking"))));
        var unique = rows.GroupBy(r => r.Name).Select(g => g.OrderByDescending(r => r.When ?? DateTime.MinValue).First())
            .OrderByDescending(r => r.When ?? DateTime.MinValue).ToList();
        if (unique.Count == 0)
        {
            Dialogs.Info(Loc.T("История ников", "Name history"), Loc.T($"Других ников у {p.Name} не найдено. Steam хранит только недавние смены, а ScrapTune запоминает их для игроков в слежке.", $"No other names found for {p.Name}. Steam keeps only recent changes, and ScrapTune remembers them for tracked players."));
            return;
        }
        ListDialog(Loc.T("История ников", "Name history"), Loc.T("Из профиля Steam и из слежки ScrapTune, новые сверху.", "From the Steam profile and ScrapTune tracking, newest first."), unique.Select(r =>
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 8, 4) };
            var when = new TextBlock { Text = (r.When?.ToString("d") ?? Loc.T("дата неизвестна", "date unknown")) + $" · {r.Source}", Style = S("SubText") };
            DockPanel.SetDock(when, Dock.Right);
            row.Children.Add(when);
            row.Children.Add(new TextBlock { Text = r.Name });
            return (UIElement)row;
        }));
    }
}
