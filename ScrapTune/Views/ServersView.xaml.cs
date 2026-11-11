using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class ServerRow : ObservableObject
{
    public ServerRow(RustServer server) => Server = server;

    public RustServer Server { get; }
    public string WipeLine => Loc.T("вайп ", "wipe ") + Server.WipeText;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Star))]
    bool _isFavorite;

    public string Star => IsFavorite ? "" : "";
}

public partial class ServersView : UserControl
{
    List<ServerRow> _rows = new();
    string? _region;

    public ServersView()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (_rows.Count == 0) OnSearch(this, new RoutedEventArgs()); };
    }

    async void OnSearch(object sender, RoutedEventArgs e)
    {
        if (SteamWeb.Key == null)
        {
            Status.Text = Loc.T("Нужен ключ Steam API — сохраните его в разделе «Статистика».", "A Steam API key is needed. Save it in the “Statistics” section.");
            return;
        }
        SearchButton.IsEnabled = false;
        Status.Text = Loc.T("Загружаем список серверов из Steam…", "Loading the server list from Steam…");
        try
        {
            var query = Query.Text.Trim();
            var servers = await SteamServers.ListAsync(query, query.Length > 0 ? 500 : 3000);
            // Favourites that aren't in the current list still need to show under «Только избранные».
            foreach (var fav in Settings.Current.FavoriteServers.Where(f => servers.All(s => s.Address != f)))
                if (await SteamServers.FindAsync(fav) is { } s) servers.Add(s);
            _rows = servers.Select(s => new ServerRow(s) { IsFavorite = Settings.Current.FavoriteServers.Contains(s.Address) }).ToList();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            Log.Error("servers", ex);
            Status.Text = Loc.T("Не удалось загрузить список: ", "Could not load the list: ") + ex.Message;
        }
        SearchButton.IsEnabled = true;
    }

    void OnFilter(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb) _region = rb.Tag as string;
        if (IsLoaded) ApplyFilter();
    }

    void ApplyFilter()
    {
        var shown = _rows.Where(r =>
            (_region == null || r.Server.Region.Equals(_region, StringComparison.OrdinalIgnoreCase)) &&
            (FavOnly.IsChecked != true || r.IsFavorite) &&
            (FreshOnly.IsChecked != true || r.Server.Wiped > DateTime.Now.AddHours(-24)))
            .OrderByDescending(r => r.IsFavorite).ThenByDescending(r => r.Server.Players)
            .Take(400).ToList();
        List.ItemsSource = shown;
        Status.Text = Loc.T($"Серверов: {shown.Count} из {_rows.Count}. Звёздочка — в избранное: ScrapTune сообщит, когда сервер вайпнется.", $"Servers: {shown.Count} of {_rows.Count}. The star adds to favorites: ScrapTune tells you when the server wipes.");
    }

    void OnStar(object sender, RoutedEventArgs e)
    {
        var row = (ServerRow)((Button)sender).Tag;
        row.IsFavorite = !row.IsFavorite;
        Settings.Current.FavoriteServers.Remove(row.Server.Address);
        if (row.IsFavorite) Settings.Current.FavoriteServers.Add(row.Server.Address);
        Settings.Save();
    }

    void OnConnect(object sender, RoutedEventArgs e)
    {
        var row = (ServerRow)((Button)sender).Tag;
        Shell.Open($"steam://connect/{row.Server.Address}");
    }

    void OnCopy(object sender, RoutedEventArgs e)
    {
        var row = (ServerRow)((Button)sender).Tag;
        Clipboard.SetText($"client.connect {row.Server.Address}");
        Status.Text = Loc.T($"Скопировано: client.connect {row.Server.Address} — вставьте в консоль Rust (F1).", $"Copied: client.connect {row.Server.Address}. Paste it into the Rust console (F1).");
    }
}
