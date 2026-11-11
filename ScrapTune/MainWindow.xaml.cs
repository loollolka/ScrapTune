using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ScrapTune.Core;
using ScrapTune.Views;

namespace ScrapTune;

public partial class MainWindow : Window
{
    const int GammaHotkey = 0x5355;
    readonly Dictionary<string, UserControl> _pages = new();
    readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            Dialogs.DarkTitleBar(this);
            RegisterHotkeys();
        };
        Loaded += (_, _) =>
        {
            NavTweaks.IsChecked = true;
            UpdateStatus();
            _ = CreateFirstRestorePointAsync();
        };
        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
    }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    void RegisterHotkeys()
    {
        const uint ModControl = 0x0002, ModNoRepeat = 0x4000;
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WndProc);
        if (!RegisterHotKey(handle, GammaHotkey, ModControl | ModNoRepeat, 0x7A)) Log.Write("Ctrl+F11 is taken by another program");
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (msg != WmHotkey) return IntPtr.Zero;
        if (wParam.ToInt32() == GammaHotkey)
        {
            handled = true;
            if (Gamma.IsBoosted) Gamma.Reset();
            else Gamma.Apply(Settings.Current.Gamma);
            (_pages.GetValueOrDefault(nameof(NavTools)) as ToolsView)?.UpdateGamma();
        }
        return IntPtr.Zero;
    }

    void OnNav(object sender, RoutedEventArgs e)
    {
        var nav = (RadioButton)sender;
        PageTitle.Text = nav.Content.ToString();
        var existed = _pages.ContainsKey(nav.Name);
        var page = GetPage(nav.Name);
        if (existed && page is IRefreshable r) r.Refresh();
        Page.Content = page;
    }

    UserControl GetPage(string name)
    {
        if (!_pages.TryGetValue(name, out var page))
        {
            page = name switch
            {
                nameof(NavTweaks) => new TweaksView(),
                nameof(NavGraphics) => new GraphicsView(),
                nameof(NavBinds) => new BindsView(),
                nameof(NavOptimization) => new OptimizationView(),
                nameof(NavDrops) => new DropsView(),
                nameof(NavStats) => new StatsView(),
                nameof(NavTracking) => new TrackingView(),
                nameof(NavServers) => new ServersView(),
                nameof(NavRustPlus) => new RustPlusView(),
                nameof(NavCameras) => new CamerasView(),
                nameof(NavTools) => new ToolsView(),
                nameof(NavBackup) => new BackupView(),
                _ => new SettingsView(),
            };
            _pages[name] = page;
        }
        return page;
    }

    /// <summary>Opens a section by the name of its menu button, e.g. «NavRustPlus».</summary>
    public void Navigate(string navName)
    {
        if (FindName(navName) is RadioButton nav) nav.IsChecked = true;
    }

    public UserControl? CurrentPage => Page.Content as UserControl;

    public void OpenStats(string steamId)
    {
        NavStats.IsChecked = true;
        (GetPage(nameof(NavStats)) as StatsView)?.Lookup(steamId);
    }

    /// <summary>So there is always a state to go back to, even if the user never creates a point.</summary>
    static async Task CreateFirstRestorePointAsync()
    {
        try
        {
            if (RestorePoints.List().Count > 0) return;
            await Task.Run(() => RestorePoints.Create(Loc.T("Исходные настройки", "Original settings"), auto: true));
        }
        catch (Exception e)
        {
            Log.Error("first restore point", e);
        }
    }

    void UpdateStatus()
    {
        var problem = RustGame.Check(RustGame.Folder);
        var running = problem == RustFolderProblem.None && RustGame.IsRunning;
        RustStatus.Text = problem != RustFolderProblem.None ? Loc.T("Rust не найден", "Rust not found") : running ? Loc.T("Rust запущен", "Rust is running") : Loc.T("Rust не запущен", "Rust is not running");
        RustDot.Fill = (System.Windows.Media.Brush)FindResource(problem != RustFolderProblem.None ? "Bad" : running ? "Good" : "Sub");
    }

    int _dimCount;

    /// <summary>Darkens the window behind the app's own dialogs; counted so nested dialogs don't undim too early.</summary>
    public void SetDimmed(bool on)
    {
        _dimCount = Math.Max(0, _dimCount + (on ? 1 : -1));
        DimLayer.Visibility = _dimCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnLaunchRust(object sender, RoutedEventArgs e) => SteamLocator.LaunchRust();

    /// <summary>Closing hides to the tray so tracking and Rust+ alerts keep working; «Выход» in the tray menu quits.</summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (Tray.ExitRequested) return;
        if (!Settings.Current.MinimizeToTray)
        {
            Tray.Exit();
            return;
        }
        e.Cancel = true;
        Hide();
        if (!Settings.Current.TrayHintShown)
        {
            Settings.Current.TrayHintShown = true;
            Settings.Save();
            Tray.Notify(Loc.T("ScrapTune работает в фоне", "ScrapTune is running in the background"), Loc.T("Слежка и уведомления продолжают работать. Открыть или выйти — через значок у часов.", "Tracking and notifications keep working. Open or quit from the icon next to the clock."));
        }
    }
}

/// <summary>Pages that re-read game files when the user comes back to them.</summary>
public interface IRefreshable
{
    void Refresh();
}
