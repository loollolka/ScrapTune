using System.Windows;
using System.Windows.Threading;
using ScrapTune.Core;

namespace ScrapTune;

public partial class App : Application
{
    // Two copies would each keep their own settings in memory and overwrite each other's saves
    // (that is how a saved Steam key once got lost), so a second launch only shows the first window.
    const string MutexName = @"Local\ScrapTune.SingleInstance";
    const string ShowEventName = @"Local\ScrapTune.Show";
    Mutex? _mutex;
    EventWaitHandle? _showEvent;

    protected override void OnStartup(StartupEventArgs e)
    {
#if DEBUG
        // UI check: no single-instance lock, tray or background jobs, so it can run next to the user's own copy
        // (a second Rust+ client would take push messages meant for theirs).
        if (e.Args.Contains("--ui-demo"))
        {
            StartUiDemo(e.Args);
            return;
        }
#endif
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        Loc.Init(Settings.Current.Language);
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(Tray.ShowMainWindow);
        }) { IsBackground = true }.Start();

        Log.Write($"Start ScrapTune {typeof(App).Assembly.GetName().Version}, admin={Elevation.IsAdmin}");
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);

        Tray.Init();
        MainWindow = new MainWindow();
        MainWindow.Show();
        Background.Start();
    }

#if DEBUG
    void StartUiDemo(string[] args)
    {
        // --lang=ru|en; read from the argument, not from settings, so the user's real settings file stays untouched
        Loc.Init(args.FirstOrDefault(a => a.StartsWith("--lang="))?["--lang=".Length..]);
        DispatcherUnhandledException += OnUnhandled;
        var live = args.FirstOrDefault(a => a.StartsWith("--live="))?["--live=".Length..];
        if (live != null) UseDataCopy();
        // --pages=<folder>: every page rendered to a PNG, on an empty data folder (no user data read or written)
        var pages = args.FirstOrDefault(a => a.StartsWith("--pages="))?["--pages=".Length..];
        if (pages != null)
        {
            AppPaths.TestRoot = Path.Combine(Path.GetTempPath(), "st-pages-" + Guid.NewGuid().ToString("N")[..6]);
            RustPlusService.NoPush = true;
            RustPlusService.SeedDemo();
        }
        MainWindow = new MainWindow();
        MainWindow.Show();
        var map3d = args.FirstOrDefault(a => a.StartsWith("--map3d="))?["--map3d=".Length..];
        if (pages != null)
        {
            _ = map3d != null ? Map3DSnapshotAsync(map3d, pages) : PageSnapshotsAsync(pages);
            return;
        }
        if (live != null && map3d != null)
        {
            _ = Map3DSnapshotAsync(map3d, live);
            return;
        }
        var stats = args.FirstOrDefault(a => a.StartsWith("--stats="))?["--stats=".Length..];
        if (live != null && stats != null)
        {
            _ = StatsSnapshotAsync(stats, live, args.Contains("--fake-history"));
            return;
        }
        if (live != null)
        {
            _ = LiveSnapshotsAsync(live);
            return;
        }
        AppDialog.SnapshotPath = args.FirstOrDefault(a => a.StartsWith("--snap="))?["--snap=".Length..];
        var dialog = args.FirstOrDefault(a => a.StartsWith("--dialog"));
        if (dialog == null) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (dialog == "--dialog=rule")
            {
                (MainWindow as MainWindow)?.Navigate("NavRustPlus");
                Views.AutomationEditor.Add(RustPlusService.Data.ActiveServer ?? Guid.Empty);
            }
            else if (dialog == "--dialog=command")
            {
                (MainWindow as MainWindow)?.Navigate("NavRustPlus");
                Views.CommandEditor.Edit(RustPlusService.Data.ActiveServer ?? Guid.Empty, null);
            }
            else Dialogs.Confirm(Loc.T("Убрать из слежки?", "Stop tracking?"), Loc.T("Nickname больше не будет отслеживаться. Журнал событий останется.", "Nickname will no longer be tracked. The event log stays."), Loc.T("Убрать", "Stop tracking"), danger: true);
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Live UI check on a copy of the user's Rust+ file in a temp folder: nothing is written to their data,
    /// no push listener runs next to theirs, and nothing is sent to the team chat.
    /// </summary>
    static void UseDataCopy()
    {
        var source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScrapTune");
        var root = Path.Combine(Path.GetTempPath(), "st-live-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(root, "Roaming"));
        if (Directory.Exists(source))
            foreach (var file in Directory.GetFiles(source, "*.json"))
                File.Copy(file, Path.Combine(root, "Roaming", Path.GetFileName(file)));
        AppPaths.TestRoot = root;
        RustPlusService.NoPush = true;
        RustPlusService.Data.ChatCommands = false;
        foreach (var route in RustPlusService.Data.Routes.Values) route.Chat = route.Windows = false;
        RustPlusService.Data.Timers.Clear();
        RustPlusService.Data.Automations.Clear();
    }

    async Task PageSnapshotsAsync(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string[] navs = { "NavBackup", "NavSettings", "NavTweaks", "NavGraphics", "NavBinds", "NavOptimization", "NavDrops",
                              "NavStats", "NavTracking", "NavServers", "NavRustPlus", "NavCameras", "NavTools" };
            foreach (var nav in navs)
            {
                (MainWindow as MainWindow)?.Navigate(nav);
                await Task.Delay(1500);
                SaveWindow(MainWindow!, Path.Combine(folder, nav + ".png"));
            }
        }
        catch (Exception e)
        {
            Log.Error("ui-demo pages", e);
        }
        Tray.ExitRequested = true;
        Shutdown();
    }

    async Task LiveSnapshotsAsync(string folder)
    {
        try
        {
            (MainWindow as MainWindow)?.Navigate("NavRustPlus");
            await RustPlusService.ConnectActiveAsync();
            for (int i = 0; i < 2; i++)
            {
                await RustPlusService.PollAsync(CancellationToken.None);
                await Task.Delay(2000);
            }
            Views.MapWindow.ShowSingle();
            await Task.Delay(3000);
            Directory.CreateDirectory(folder);
            foreach (Window w in Windows)
                SaveWindow(w, Path.Combine(folder, (w is MainWindow ? "main" : "map") + ".png"));
            Log.Write("ui-demo live: snapshots saved");
        }
        catch (Exception e)
        {
            Log.Error("ui-demo live", e);
        }
        RustPlusService.Disconnect();
        Tray.ExitRequested = true; // close for real, without the "still running in the tray" notice
        Shutdown();
    }

    /// <summary>Statistics page for one player, rendered at full height. With fake history the activity sections have data to show.</summary>
    async Task StatsSnapshotAsync(string steamId, string folder, bool fakeHistory)
    {
        try
        {
            if (fakeHistory) SeedDemoSessions(steamId);
            (MainWindow as MainWindow)?.OpenStats(steamId);
            await Task.Delay(9000);
            Directory.CreateDirectory(folder);
            if ((MainWindow as MainWindow)?.CurrentPage is Views.StatsView view) view.SaveSnapshot(Path.Combine(folder, fakeHistory ? "stats-history.png" : "stats.png"));
            Log.Write("ui-demo stats: snapshot saved");
        }
        catch (Exception e)
        {
            Log.Error("ui-demo stats", e);
        }
        Tray.ExitRequested = true;
        Shutdown();
    }

    /// <summary>Two months of made-up sessions on a few servers, written into the temp copy only.</summary>
    static void SeedDemoSessions(string steamId)
    {
        (string Address, string Name, int Every, double Hours)[] servers =
        {
            ("185.248.134.199:28015", "Rusticated.com - EU Premium Medium", 2, 3.5), ("176.118.33.3:28015", "Rustopia.gg - EU Large", 5, 2.2),
            ("51.89.1.1:28015", "RustReborn.gg EU - Bedwars | AimTrain | Creative", 4, 0.6), ("51.89.1.2:28015", "UKN.GG - EU Training Grounds - Main", 9, 0.4),
            ("51.89.1.3:28015", "KoalaKopters - Minicopter / Helicopter Training", 13, 0.5), ("51.89.1.4:28015", "Bestrust Solo/Duo 2x #4 - Weekly", 7, 1.8),
        };
        var list = new List<PlaySession>();
        var random = new Random(7);
        for (int day = 60; day >= 0; day--)
            foreach (var (address, name, every, hours) in servers)
            {
                if ((day + address.Length) % every != 0) continue;
                var start = DateTime.UtcNow.Date.AddDays(-day).AddHours(16 + random.Next(0, 5)).AddMinutes(random.Next(0, 60));
                if (start > DateTime.UtcNow) continue;
                list.Add(new PlaySession { Server = address, ServerName = name, StartUtc = start, LastSeenUtc = start.AddHours(hours * (0.5 + random.NextDouble())), Closed = true });
            }
        JsonStore.Save(Path.Combine(AppPaths.Roaming, "sessions.json"), new Dictionary<string, List<PlaySession>> { [steamId] = list.OrderBy(s => s.StartUtc).ToList() });
    }

    async Task Map3DSnapshotAsync(string file, string folder)
    {
        try
        {
            Views.Map3DWindow.ShowSingle(file);
            await Task.Delay(12000);
            Directory.CreateDirectory(folder);
            foreach (Window w in Windows)
                if (w is Views.Map3DWindow) SaveWindow(w, Path.Combine(folder, "map3d.png"));
        }
        catch (Exception e) { Log.Error("ui-demo 3d", e); }
        Tray.ExitRequested = true;
        Shutdown();
    }

    static void SaveWindow(Window w, string path)
    {
        if (w.Content is not FrameworkElement content) return;
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        // The window background is not part of its content: paint it first, or text over it comes out pale.
        var back = new System.Windows.Media.DrawingVisual();
        using (var dc = back.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
        bmp.Render(back);
        bmp.Render(content);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        png.Save(file);
    }
#endif

    protected override void OnExit(ExitEventArgs e)
    {
        if (_showEvent != null)
        {
            if (Gamma.IsBoosted) Gamma.Reset();
            Background.Stop();
            RustPlusService.StopPush();
            RustPlusService.Disconnect();
            Views.DropsEngine.Instance.Shutdown();
            Sensors.Close();
            Tray.Dispose();
            Log.Write("Exit");
        }
        base.OnExit(e);
    }

    static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled", e.Exception);
        Dialogs.Error(Loc.T("Ошибка", "Error"), e.Exception.Message);
        e.Handled = true;
    }
}
