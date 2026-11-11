using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class SysTweakRow : ObservableObject
{
    public SysTweakRow(SysTweak tweak) => Tweak = tweak;

    public SysTweak Tweak { get; }
    public string Title => Tweak.Title;
    public string Benefit => Tweak.Benefit;
    public string Details => Tweak.Details;
    public string? Warning => Tweak.Warning;
    public bool HasWarning => Tweak.Warning != null;
    public bool Recommended => Tweak.Recommended;
    public bool NeedsReboot => Tweak.NeedsReboot;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText), nameof(StatusBrush), nameof(CanApply))]
    TweakStatus? _status;

    [ObservableProperty] bool _isSelected;

    public bool CanApply => Elevation.IsAdmin && Status is not (TweakStatus.Applied or TweakStatus.NotNeeded);
    public string StatusText => Status is { } s ? Tweak.StatusText(s) : Loc.T("Проверяем…", "Checking…");
    public Brush StatusBrush => (Brush)Application.Current.FindResource(Status switch
    {
        TweakStatus.Applied or TweakStatus.NotNeeded => "Good",
        TweakStatus.NotApplied or TweakStatus.Partial => "Accent",
        _ => "Sub",
    });
}

public sealed record HealthRow(string Title, string Text, bool Ok)
{
    public string Mark => Ok ? "" : "";
    public Brush Brush => (Brush)Application.Current.FindResource(Ok ? "Good" : "Bad");
}

public partial class OptimizationView : UserControl, IRefreshable
{
    readonly List<SysTweakRow> _rows = SysTweaks.All.Select(t => new SysTweakRow(t)).ToList();

    public OptimizationView()
    {
        InitializeComponent();
        AdminBanner.Visibility = Elevation.IsAdmin ? Visibility.Collapsed : Visibility.Visible;
        ApplyButton.IsEnabled = Elevation.IsAdmin;
        Tweaks.ItemsSource = _rows;
        Refresh();
        OnCheckHealth(this, new RoutedEventArgs());
    }

    public async void Refresh()
    {
        Status.Text = Loc.T("Проверяем состояние системы…", "Checking the system state…");
        foreach (var row in _rows) row.Status = null;
        foreach (var row in _rows)
        {
            row.Status = await Task.Run(() =>
            {
                try { return row.Tweak.Detect(); }
                catch (Exception e) { Log.Error($"detect {row.Tweak.Id}", e); return TweakStatus.Unknown; }
            });
        }
        int todo = _rows.Count(r => r.Status is TweakStatus.NotApplied or TweakStatus.Partial);
        Status.Text = todo == 0 ? Loc.T("Все доступные твики уже применены.", "All available tweaks are already applied.") : Loc.T($"Можно применить ещё: {todo}.", $"Tweaks left to apply: {todo}.");
    }

    async void OnCheckHealth(object sender, RoutedEventArgs e)
    {
        Health.ItemsSource = new[] { new HealthRow(Loc.T("Проверяем…", "Checking…"), Loc.T("Опрашиваем датчики и диски.", "Reading sensors and disks."), true) };
        var items = await Task.Run(() => HealthCheck.Run(Sensors.Read()));
        Health.ItemsSource = items.Select(i => new HealthRow(i.Title, i.Text, i.Ok)).ToList();
    }

    void OnSelectRecommended(object sender, RoutedEventArgs e)
    {
        foreach (var row in _rows) row.IsSelected = row.Recommended && row.CanApply;
    }

    void OnElevate(object sender, RoutedEventArgs e)
    {
        if (Elevation.RestartAsAdmin()) Application.Current.Shutdown();
    }

    async void OnApply(object sender, RoutedEventArgs e)
    {
        var selected = _rows.Where(r => r.IsSelected && r.CanApply).ToList();
        if (selected.Count == 0)
        {
            Status.Text = Loc.T("Ничего не выбрано.", "Nothing selected.");
            return;
        }

        if (selected.Any(r => r.Tweak.Id is "affinity" or "gcbuffer") && !Dialogs.EnsureRustClosed()) return;
        if (selected.Any(r => r.Tweak.NeedsSteamClosed) && SteamLocator.IsSteamRunning)
        {
            if (!Dialogs.Confirm(Loc.T("Закрыть Steam?", "Close Steam?"), Loc.T("Часть настроек хранится в параметрах запуска Steam, и он перезапишет их при выходе.", "Some settings are stored in the Steam launch options, and Steam overwrites them when it exits."), Loc.T("Закрыть Steam", "Close Steam"))) return;
            if (!await Task.Run(() => SteamLocator.ShutdownSteam(TimeSpan.FromSeconds(30))))
            {
                Dialogs.Error(Loc.T("Steam не закрылся", "Steam did not close"), Loc.T("Закройте Steam вручную и повторите.", "Close Steam manually and try again."));
                return;
            }
        }

        ApplyButton.IsEnabled = false;
        Status.Text = Loc.T("Применяем…", "Applying…");
        var backup = new SysBackup();
        var failed = new List<string>();
        foreach (var row in selected)
        {
            try
            {
                await Task.Run(() => row.Tweak.Apply(backup));
                backup.Tweaks.Add(row.Tweak.Title);
                row.IsSelected = false;
            }
            catch (Exception ex)
            {
                Log.Error($"apply {row.Tweak.Id}", ex);
                failed.Add($"{row.Tweak.Title}: {ex.Message}");
            }
        }
        SysTweaks.SaveBackup(backup);
        ApplyButton.IsEnabled = true;
        Refresh();

        if (failed.Count > 0) Dialogs.Error(Loc.T("Часть твиков не применилась", "Some tweaks were not applied"), string.Join("\n", failed));
        if (selected.Any(r => r.Tweak.NeedsReboot && backup.Tweaks.Contains(r.Tweak.Title))
            && Dialogs.Confirm(Loc.T("Перезагрузить компьютер?", "Restart the computer?"), Loc.T("Часть изменений вступит в силу после перезагрузки.", "Some changes take effect after a restart."), Loc.T("Перезагрузить", "Restart"), Loc.T("Позже", "Later")))
        {
            Shell.Run("shutdown", "/r /t 5");
        }
    }

    void OnRollback(object sender, RoutedEventArgs e)
    {
        var backups = SysTweaks.ListBackups().Where(b => b.Backup.Tweaks.Count > 0).ToList();
        if (backups.Count == 0)
        {
            Dialogs.Info(Loc.T("Откат", "Rollback"), Loc.T("Резервных копий пока нет — они появляются после применения твиков.", "No backups yet; they appear after tweaks are applied."));
            return;
        }
        var list = new ListBox
        {
            Width = 520, Height = 320,
            ItemsSource = backups.Select(b => $"{b.Backup.Created:g}  —  {string.Join(", ", b.Backup.Tweaks)}").ToList(),
            SelectedIndex = 0,
        };
        var ok = new Button { Content = Loc.T("Откатить", "Roll back"), Style = (Style)FindResource("Primary"), IsDefault = true, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var win = Dialogs.Themed(new Window { Title = Loc.T("Резервные копии", "Backups"), SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize });
        ok.Click += (_, _) => win.DialogResult = true;
        win.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children = { new TextBlock { Text = Loc.T("Выберите, какое применение отменить:", "Pick which change to undo:"), Margin = new Thickness(0, 0, 0, 8) }, list, ok },
        };
        if (win.ShowDialog() != true || list.SelectedIndex < 0) return;

        var (file, backup) = backups[list.SelectedIndex];
        if (backup.LaunchOptions != null && SteamLocator.IsSteamRunning && !SteamLocator.ShutdownSteam(TimeSpan.FromSeconds(30)))
        {
            Dialogs.Error(Loc.T("Steam не закрылся", "Steam did not close"), Loc.T("Закройте Steam вручную и повторите откат.", "Close Steam manually and try the rollback again."));
            return;
        }
        if (backup.ClientCfg.Count > 0 && !Dialogs.EnsureRustClosed()) return;
        try
        {
            var failed = SysTweaks.Restore(backup);
            if (failed.Count == 0)
            {
                File.Delete(file);
                Dialogs.Info(Loc.T("Откат", "Rollback"), Loc.T("Готово. Изменения отменены. Для части настроек нужна перезагрузка.", "Done. The changes are undone. Some settings need a restart."));
            }
            else Dialogs.Error(Loc.T("Откат", "Rollback"), Loc.T("Не удалось вернуть:\n", "Could not restore:\n") + string.Join("\n", failed));
        }
        catch (Exception ex)
        {
            Dialogs.Error(Loc.T("Откат", "Rollback"), ex.Message);
        }
        Refresh();
    }
}
