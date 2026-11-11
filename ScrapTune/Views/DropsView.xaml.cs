using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class DropsView : UserControl, IRefreshable
{
    const string RoundUrl = "https://twitch.facepunch.com/";
    readonly List<string> _log = new();
    DropsEngine Engine => DropsEngine.Instance;

    public DropsView()
    {
        InitializeComponent();
        UseFacepunch.IsChecked = Settings.Current.DropsUseFacepunchList;
        Channels.Text = string.Join(Environment.NewLine, Settings.Current.DropChannels);

        Engine.Status += s => Dispatcher.BeginInvoke(() => State.Text = s);
        Engine.LogLine += s => Dispatcher.BeginInvoke(() => AddLog(s));
        Engine.Progress += items => Dispatcher.BeginInvoke(() => ShowProgress(items));

        Loaded += async (_, _) =>
        {
            await InitRoundPageAsync();
            await RefreshLoginAsync();
        };
        UpdateButtons();
    }

    public void Refresh() => _ = RefreshLoginAsync();

    async Task InitRoundPageAsync()
    {
        if (RoundPage.CoreWebView2 != null) return;
        try
        {
            await RoundPage.EnsureCoreWebView2Async(await DropsEngine.Environment);
            RoundPage.CoreWebView2!.IsMuted = true;
            RoundPage.CoreWebView2.Navigate(RoundUrl);
        }
        catch (Exception e)
        {
            Log.Error("WebView2", e);
            RoundPage.Visibility = Visibility.Collapsed;
            RoundError.Visibility = Visibility.Visible;
            RoundError.Text = e is WebView2RuntimeNotFoundException
                ? Loc.T("Не установлен Microsoft Edge WebView2 Runtime. Скачайте его с сайта Microsoft и перезапустите программу.", "Microsoft Edge WebView2 Runtime is not installed. Download it from the Microsoft website and restart the program.")
                : Loc.T("Не удалось открыть страницу: ", "Could not open the page: ") + e.Message;
        }
    }

    async Task RefreshLoginAsync()
    {
        try
        {
            var login = await Engine.GetLoginAsync();
            LoginState.Text = login == null ? Loc.T("Вход не выполнен.", "Not signed in.") : Loc.T($"Вход выполнен: {login}", $"Signed in: {login}");
            LoginButton.Visibility = login == null ? Visibility.Visible : Visibility.Collapsed;
            LogoutButton.Visibility = login == null ? Visibility.Collapsed : Visibility.Visible;
        }
        catch (Exception e)
        {
            Log.Error("drops login state", e);
            LoginState.Text = Loc.T("Не удалось запустить встроенный браузер: ", "Could not start the built-in browser: ") + e.Message;
        }
    }

    void OnReloadRound(object sender, RoutedEventArgs e) => RoundPage.CoreWebView2?.Navigate(RoundUrl);

    void OnLink(object sender, RoutedEventArgs e) => Shell.Open(RoundUrl);

    async void OnLogin(object sender, RoutedEventArgs e)
    {
        var web = new WebView2();
        var win = Dialogs.Themed(new Window { Title = Loc.T("Вход в Twitch", "Sign in to Twitch"), Width = 520, Height = 760, Content = web });
        win.ShowInTaskbar = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += async (_, _) =>
        {
            if (web.CoreWebView2 == null) return;
            var cookies = await web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.twitch.tv");
            if (cookies.Any(c => c.Name == "auth-token"))
            {
                timer.Stop();
                win.Close();
            }
        };
        win.Loaded += async (_, _) =>
        {
            await web.EnsureCoreWebView2Async(await DropsEngine.Environment);
            web.CoreWebView2.Navigate("https://www.twitch.tv/login");
            timer.Start();
        };
        win.Closed += (_, _) => timer.Stop();
        win.ShowDialog();
        await RefreshLoginAsync();
    }

    async void OnLogout(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.Confirm(Loc.T("Выйти из Twitch?", "Sign out of Twitch?"), Loc.T("ScrapTune забудет вход в аккаунт Twitch, дропсы перестанут фармиться.", "ScrapTune will forget the Twitch sign-in, and drops will stop being farmed."), Loc.T("Выйти", "Sign out"))) return;
        Engine.Stop();
        await Engine.SignOutAsync();
        UpdateButtons();
        await RefreshLoginAsync();
    }

    void OnModeChanged(object sender, RoutedEventArgs e)
    {
        Settings.Current.DropsUseFacepunchList = UseFacepunch.IsChecked == true;
        Settings.Current.DropChannels = ChannelList();
        Settings.Save();
    }

    List<string> ChannelList() => Channels.Text
        .Split(new[] { '\r', '\n', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries)
        .Select(c => c.Trim().TrimEnd('/').Split('/').Last())
        .Where(c => c.Length > 0)
        .ToList();

    void OnStart(object sender, RoutedEventArgs e)
    {
        OnModeChanged(sender, e);
        if (UseFacepunch.IsChecked != true && Settings.Current.DropChannels.Count == 0)
        {
            State.Text = Loc.T("Включите автоподбор стримов или впишите свои каналы.", "Turn on automatic stream picking or enter your own channels.");
            return;
        }
        Engine.Start(UseFacepunch.IsChecked == true, Settings.Current.DropChannels);
        UpdateButtons();
    }

    void OnStop(object sender, RoutedEventArgs e)
    {
        Engine.Stop();
        UpdateButtons();
    }

    async void OnInventory(object sender, RoutedEventArgs e)
    {
        State.Text = Loc.T("Открываем инвентарь Twitch…", "Opening the Twitch inventory…");
        try
        {
            await Engine.CheckInventoryAsync(CancellationToken.None);
            State.Text = Engine.Running ? State.Text : Loc.T("Инвентарь проверен.", "Inventory checked.");
        }
        catch (Exception ex)
        {
            Log.Error("drops inventory", ex);
            State.Text = Loc.T("Не удалось открыть инвентарь: ", "Could not open the inventory: ") + ex.Message;
        }
    }

    void UpdateButtons()
    {
        StartButton.Visibility = Engine.Running ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = Engine.Running ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowProgress(List<DropProgress> items)
    {
        ProgressList.ItemsSource = items;
        ProgressEmpty.Text = items.Count == 0 ? Loc.T("Активных дропов нет — возможно, раунд ещё не начался или все награды получены.", "No active drops: the round may not have started yet, or all rewards are claimed.") : "";
    }

    void AddLog(string line)
    {
        _log.Insert(0, $"{DateTime.Now:t} {line}");
        if (_log.Count > 12) _log.RemoveAt(_log.Count - 1);
        LogText.Text = string.Join("\n", _log);
    }
}
