using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class TrackingView : UserControl, IRefreshable
{
    public TrackingView()
    {
        InitializeComponent();
        var d = PlayerTracker.Data;
        OnRust.IsChecked = d.OnRust;
        OnServer.IsChecked = d.OnServer;
        OnName.IsChecked = d.OnName;
        OnSteam.IsChecked = d.OnSteam;
        PlayerTracker.Changed += () => Dispatcher.BeginInvoke(Refresh);
        Refresh();
    }

    public void Refresh()
    {
        var d = PlayerTracker.Data;
        var view = new ListCollectionView(d.Players.OrderBy(p => p.Group.Length == 0).ThenBy(p => p.Group).ThenBy(p => p.Name).ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(TrackedPlayer.GroupTitle)));
        Players.ItemsSource = view;
        Journal.ItemsSource = d.Events.Take(200).ToList();

        if (SteamWeb.Key == null) Status.Text = Loc.T("Нужен ключ Steam API — сохраните его в разделе «Статистика».", "A Steam API key is needed. Save it in the “Statistics” section.");
        else if (PlayerTracker.LastError != null) Status.Text = Loc.T("Последняя проверка не удалась: ", "The last check failed: ") + PlayerTracker.LastError;
        else if (PlayerTracker.LastPoll is { } t) Status.Text = Loc.T($"Игроков в слежке: {d.Players.Count}. Последняя проверка: {t:T}.", $"Players tracked: {d.Players.Count}. Last check: {t:T}.");
        else Status.Text = Loc.T($"Игроков в слежке: {d.Players.Count}.", $"Players tracked: {d.Players.Count}.");
    }

    async void OnAdd(object sender, RoutedEventArgs e)
    {
        var key = SteamWeb.Key;
        if (key == null)
        {
            Status.Text = Loc.T("Нужен ключ Steam API — сохраните его в разделе «Статистика».", "A Steam API key is needed. Save it in the “Statistics” section.");
            return;
        }
        var lines = Input.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0) return;

        AddButton.IsEnabled = false;
        var api = new SteamApi(key);
        var found = new List<(string, string)>();
        var failed = new List<string>();
        foreach (var line in lines)
        {
            Status.Text = Loc.T($"Ищем {line}…", $"Looking for {line}…");
            try
            {
                if (await api.ResolveAsync(line) is { } id) found.Add((id, id));
                else failed.Add(line);
            }
            catch (Exception ex)
            {
                Log.Error("tracking resolve", ex);
                failed.Add(line);
            }
        }
        PlayerTracker.Add(found, GroupBox.Text.Trim());
        Input.Clear();
        Status.Text = Loc.T($"Добавлено: {found.Count}.", $"Added: {found.Count}.") + (failed.Count > 0 ? Loc.T(" Не найдены: ", " Not found: ") + string.Join(", ", failed) : "") + Loc.T(" Проверяем статус…", " Checking status…");
        await PlayerTracker.PollAsync(CancellationToken.None);
        AddButton.IsEnabled = true;
    }

    void OnRemove(object sender, RoutedEventArgs e)
    {
        var p = (TrackedPlayer)((Button)sender).Tag;
        if (Dialogs.Confirm(Loc.T("Убрать из слежки?", "Stop tracking?"), Loc.T($"{p.Name} больше не будет отслеживаться. Журнал событий останется.", $"{p.Name} will no longer be tracked. The event log stays."), Loc.T("Убрать", "Stop tracking"), danger: true)) PlayerTracker.Remove(p.SteamId);
    }

    void OnStats(object sender, RoutedEventArgs e)
    {
        var p = (TrackedPlayer)((Button)sender).Tag;
        (Application.Current.MainWindow as MainWindow)?.OpenStats(p.SteamId);
    }

    void OnNotifyToggle(object sender, RoutedEventArgs e) => PlayerTracker.Save();

    void OnEventToggle(object sender, RoutedEventArgs e)
    {
        var d = PlayerTracker.Data;
        d.OnRust = OnRust.IsChecked == true;
        d.OnServer = OnServer.IsChecked == true;
        d.OnName = OnName.IsChecked == true;
        d.OnSteam = OnSteam.IsChecked == true;
        PlayerTracker.Save();
    }
}
