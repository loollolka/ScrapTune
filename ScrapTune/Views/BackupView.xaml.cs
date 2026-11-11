using System.Windows;
using System.Windows.Controls;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class BackupView : UserControl, IRefreshable
{
    RestoreDiff? _diff;
    int _diffRequest;

    public BackupView()
    {
        InitializeComponent();
        Refresh();
    }

    public void Refresh()
    {
        var selectedId = (Points.SelectedItem as RestorePoint)?.Id;
        var list = RestorePoints.List();
        Points.ItemsSource = list;
        Points.SelectedItem = list.FirstOrDefault(p => p.Id == selectedId) ?? list.FirstOrDefault();
        Status.Text = list.Count == 0 ? Loc.T("Точек пока нет.", "No points yet.") : Loc.T($"Точек: {list.Count}.", $"Points: {list.Count}.");
    }

    RestorePoint? Selected
    {
        get
        {
            if (Points.SelectedItem is RestorePoint p) return p;
            Dialogs.Info(Loc.T("Бэкап", "Backup"), Loc.T("Выберите точку в списке.", "Pick a point in the list."));
            return null;
        }
    }

    async void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        _diff = null;
        if (Points.SelectedItem is not RestorePoint p)
        {
            DiffText.Text = Loc.T("Выберите точку слева.", "Pick a point on the left.");
            return;
        }
        int request = ++_diffRequest;
        DiffText.Text = Loc.T("Сравниваем с текущими настройками…", "Comparing with the current settings…");
        try
        {
            var diff = await Task.Run(() => RestorePoints.Diff(p));
            if (request != _diffRequest) return; // the user picked another point meanwhile
            _diff = diff;
            DiffText.Text = diff.Describe(40);
        }
        catch (Exception ex)
        {
            Log.Error("restore diff", ex);
            DiffText.Text = Loc.T("Не удалось сравнить: ", "Could not compare: ") + ex.Message;
        }
    }

    async void OnCreate(object sender, RoutedEventArgs e)
    {
        var name = Dialogs.Prompt(Loc.T("Точка восстановления", "Restore point"), Loc.T("Название (например «До твиков»)", "Name (for example “Before tweaks”)"), Loc.T($"Точка {DateTime.Now:g}", $"Point {DateTime.Now:g}"));
        if (name == null) return;
        CreateButton.IsEnabled = false;
        Status.Text = Loc.T("Сохраняем настройки…", "Saving settings…");
        try
        {
            var p = await Task.Run(() => RestorePoints.Create(name));
            Refresh();
            Points.SelectedItem = (Points.ItemsSource as List<RestorePoint>)?.FirstOrDefault(x => x.Id == p.Id);
            Status.Text = Loc.T($"Точка «{name}» создана: {p.Contents}.", $"Point “{name}” created: {p.Contents}.");
        }
        catch (Exception ex)
        {
            Log.Error("restore point create", ex);
            Status.Text = Loc.T("Не удалось создать точку: ", "Could not create the point: ") + ex.Message;
        }
        CreateButton.IsEnabled = true;
    }

    async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p) return;
        var diff = _diff ?? await Task.Run(() => RestorePoints.Diff(p));
        if (diff.IsEmpty)
        {
            Dialogs.Info(Loc.T("Откат", "Rollback"), diff.Describe());
            return;
        }
        if (!Dialogs.Confirm(Loc.T("Откатить настройки?", "Roll back settings?"), Loc.T($"Вернуть настройки к точке «{p.Name}» от {p.Created:g}.\n\n{diff.Describe(6)}\n\nТекущее состояние сначала сохранится отдельной точкой, так что откат тоже можно будет отменить.", $"Return settings to the point “{p.Name}” from {p.Created:g}.\n\n{diff.Describe(6)}\n\nThe current state is saved as a separate point first, so the rollback can be undone too."), Loc.T("Откатить", "Roll back")))
            return;

        if ((diff.ClientCfg.Count > 0 || diff.Binds.Count > 0) && !Dialogs.EnsureRustClosed()) return;
        if (diff.LaunchTo != null && SteamLocator.IsSteamRunning)
        {
            if (!Dialogs.Confirm(Loc.T("Закрыть Steam?", "Close Steam?"), Loc.T("Параметры запуска хранятся в Steam, и он перезапишет их при выходе.", "Launch options are stored in Steam, and it overwrites them when it exits."), Loc.T("Закрыть Steam", "Close Steam"))) return;
            if (!await Task.Run(() => SteamLocator.ShutdownSteam(TimeSpan.FromSeconds(30))))
            {
                Dialogs.Error(Loc.T("Steam не закрылся", "Steam did not close"), Loc.T("Закройте Steam вручную и повторите.", "Close Steam manually and try again."));
                return;
            }
        }
        if (diff.HasWindows && !Elevation.IsAdmin)
        {
            Dialogs.Error(Loc.T("Нужны права администратора", "Administrator rights needed"), Loc.T("Чтобы вернуть настройки Windows, перезапустите ScrapTune от имени администратора.", "To restore Windows settings, restart ScrapTune as administrator."));
            return;
        }

        RestoreButton.IsEnabled = false;
        Status.Text = Loc.T("Откатываем…", "Rolling back…");
        try
        {
            var safety = await Task.Run(() => RestorePoints.Create(Loc.T($"Перед откатом к «{p.Name}»", $"Before rolling back to “{p.Name}”"), auto: true));
            var failed = await Task.Run(() => RestorePoints.Restore(p, diff));
            Refresh();
            if (failed.Count == 0)
            {
                Status.Text = Loc.T($"Готово. Состояние до отката сохранено как «{safety.Name}».", $"Done. The state before the rollback is saved as “{safety.Name}”.");
                Dialogs.Info(Loc.T("Откат", "Rollback"), Loc.T("Настройки возвращены.", "Settings restored.") + (diff.HasWindows ? Loc.T("\n\nЧасть настроек Windows (файл подкачки, HAGS, HVCI, MPO) вступит в силу после перезагрузки.", "\n\nSome Windows settings (page file, HAGS, HVCI, MPO) take effect after a restart.") : ""));
            }
            else
            {
                Status.Text = Loc.T("Часть настроек вернуть не удалось.", "Some settings could not be restored.");
                Dialogs.Error(Loc.T("Откат", "Rollback"), Loc.T("Не удалось вернуть:\n", "Could not restore:\n") + string.Join("\n", failed));
            }
        }
        catch (Exception ex)
        {
            Log.Error("restore point", ex);
            Dialogs.Error(Loc.T("Откат", "Rollback"), ex.Message);
        }
        RestoreButton.IsEnabled = true;
    }

    void OnRename(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p || Dialogs.Prompt(Loc.T("Переименовать", "Rename"), Loc.T("Новое название", "New name"), p.Name) is not { } name) return;
        RestorePoints.Rename(p, name);
        Refresh();
    }

    void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } p || !Dialogs.Confirm(Loc.T("Удалить точку?", "Delete the point?"), Loc.T($"Точка «{p.Name}» будет удалена, вернуться к ней будет нельзя.", $"The point “{p.Name}” will be deleted, and you will not be able to return to it."), Loc.T("Удалить", "Delete"), danger: true)) return;
        RestorePoints.Delete(p);
        Refresh();
    }
}
