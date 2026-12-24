using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class SettingsView : UserControl, IRefreshable
{
    public SettingsView()
    {
        InitializeComponent();
        About.Text = $"ScrapTune {typeof(App).Assembly.GetName().Version?.ToString(3)} · " +
                     (Elevation.IsAdmin ? Loc.T("запущено от администратора", "running as administrator") : Loc.T("запущено без прав администратора", "running without administrator rights")) +
                     Loc.T($"\nДанные: {AppPaths.Roaming}", $"\nData: {AppPaths.Roaming}");
        TrayToggle.IsChecked = Settings.Current.MinimizeToTray;
        NotifyToggle.IsChecked = Settings.Current.WindowsNotifications;
        (Settings.Current.Language switch { "ru" => LangRu, "auto" => LangAuto, _ => LangEn }).IsChecked = true;
        Refresh();
    }

    void OnLanguage(object sender, RoutedEventArgs e)
    {
        var lang = LangRu.IsChecked == true ? "ru" : LangAuto.IsChecked == true ? "auto" : "en";
        if (lang == (Settings.Current.Language ?? "en")) return;
        Settings.Current.Language = lang;
        Settings.Save();
        Dialogs.Info("Language · Язык", "Restart ScrapTune to change the language.\nПерезапустите ScrapTune, чтобы сменить язык.");
    }

    void OnBackgroundToggle(object sender, RoutedEventArgs e)
    {
        Settings.Current.MinimizeToTray = TrayToggle.IsChecked == true;
        Settings.Current.WindowsNotifications = NotifyToggle.IsChecked == true;
        Settings.Save();
    }

    void OnTestNotify(object sender, RoutedEventArgs e) =>
        Tray.Notify("ScrapTune", Settings.Current.WindowsNotifications ? Loc.T("Уведомления работают.", "Notifications work.") : Loc.T("Уведомления выключены в настройках.", "Notifications are turned off in Settings."));

    public void Refresh()
    {
        var folder = RustGame.Folder;
        RustPath.Text = folder ?? Loc.T("не выбрана", "not selected");
        var problem = RustGame.Check(folder);
        RustProblem.Text = problem == RustFolderProblem.None ? "" : RustGame.Describe(problem);
        try { LaunchOptions.Text = SteamLocator.GetLaunchOptions(); }
        catch (Exception e) { Log.Error("launch options", e); }
        SettingsProfiles.ItemsSource = ProfileStore.List(ProfileStore.SettingsKind);
        BindsProfiles.ItemsSource = ProfileStore.List(ProfileStore.BindsKind);
        OnBackupKind(this, new RoutedEventArgs());
    }

    void SetFolder(string? folder)
    {
        Settings.Current.RustPath = folder;
        Settings.Save();
        Refresh();
    }

    void OnDetect(object sender, RoutedEventArgs e)
    {
        var found = SteamLocator.FindRust();
        if (found == null) Dialogs.Error("Rust", Loc.T("Не удалось найти Rust в библиотеках Steam. Выберите папку вручную.", "Could not find Rust in the Steam libraries. Pick the folder manually."));
        else SetFolder(found);
    }

    void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Папка с Rust (где лежит RustClient.exe)", "Rust folder (the one with RustClient.exe)") };
        if (dialog.ShowDialog() == true) SetFolder(dialog.FolderName);
    }

    void OnOpenRust(object sender, RoutedEventArgs e)
    {
        if (RustGame.Folder is { } f && Directory.Exists(f)) Shell.Open(f);
    }

    void OnSaveLaunch(object sender, RoutedEventArgs e)
    {
        if (SteamLocator.IsSteamRunning)
        {
            if (!Dialogs.Confirm(Loc.T("Закрыть Steam?", "Close Steam?"), Loc.T("Steam перезапишет параметры запуска при выходе, поэтому его нужно закрыть перед сохранением.", "Steam overwrites the launch options when it exits, so it has to be closed before saving."), Loc.T("Закрыть и сохранить", "Close and save"))) return;
            if (!SteamLocator.ShutdownSteam(TimeSpan.FromSeconds(30)))
            {
                Dialogs.Error("Steam", Loc.T("Steam не закрылся. Закройте его вручную.", "Steam did not close. Close it manually."));
                return;
            }
        }
        try
        {
            SteamLocator.SetLaunchOptions(LaunchOptions.Text);
            Dialogs.Info("Steam", Loc.T("Параметры запуска сохранены.", "Launch options saved."));
        }
        catch (Exception ex)
        {
            Dialogs.Error("Steam", ex.Message);
        }
    }

    // ---- profiles -----------------------------------------------------------------------------

    static string KindOf(object sender) => (string)((FrameworkElement)((FrameworkElement)sender).Parent).Tag;

    ListBox ListOf(string kind) => kind == ProfileStore.SettingsKind ? SettingsProfiles : BindsProfiles;

    string? Selected(string kind)
    {
        var name = ListOf(kind).SelectedItem as string;
        if (name == null) Dialogs.Info(Loc.T("Конфиги", "Configs"), Loc.T("Сначала выберите конфиг в списке.", "Pick a config in the list first."));
        return name;
    }

    void Guard(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("profiles", ex);
            Dialogs.Error(Loc.T("Конфиги", "Configs"), ex.Message);
        }
        Refresh();
    }

    void OnProfileSave(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (RustGame.Check(RustGame.Folder) != RustFolderProblem.None) { Dialogs.Error("Rust", RustGame.Describe(RustGame.Check(RustGame.Folder))); return; }
        var name = Dialogs.Prompt(Loc.T("Новый конфиг", "New config"), Loc.T("Название конфига", "Config name"), Loc.T($"Конфиг {DateTime.Now:dd.MM HH-mm}", $"Config {DateTime.Now:yyyy-MM-dd HH-mm}"));
        if (name == null) return;
        if (File.Exists(ProfileStore.PathOf(kind, name)) && !Dialogs.Confirm(Loc.T("Перезаписать конфиг?", "Overwrite the config?"), Loc.T("Конфиг с таким названием уже есть.", "A config with this name already exists."), Loc.T("Перезаписать", "Overwrite"), danger: true)) return;
        Guard(() => ProfileStore.SaveFromGame(kind, name));
    }

    void OnProfileApply(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (Selected(kind) is not { } name || !Dialogs.EnsureRustClosed()) return;
        Guard(() =>
        {
            ProfileStore.ApplyToGame(kind, name);
            Dialogs.Info(Loc.T("Конфиги", "Configs"), Loc.T($"Конфиг «{name}» применён. Текущие файлы игры сохранены в резервные копии.", $"Config “{name}” applied. The current game files are saved as backups."));
        });
    }

    void OnProfileDuplicate(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (Selected(kind) is not { } name || Dialogs.Prompt(Loc.T("Дублировать", "Duplicate"), Loc.T("Название копии", "Copy name"), name + Loc.T(" (копия)", " (copy)")) is not { } copy) return;
        Guard(() => ProfileStore.Duplicate(kind, name, copy));
    }

    void OnProfileRename(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (Selected(kind) is not { } name || Dialogs.Prompt(Loc.T("Переименовать", "Rename"), Loc.T("Новое название", "New name"), name) is not { } newName) return;
        Guard(() => ProfileStore.Rename(kind, name, newName));
    }

    void OnProfileDelete(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (Selected(kind) is not { } name || !Dialogs.Confirm(Loc.T("Удалить конфиг?", "Delete the config?"), Loc.T($"Конфиг «{name}» будет удалён. Это действие нельзя отменить.", $"Config “{name}” will be deleted. This cannot be undone."), Loc.T("Удалить", "Delete"), danger: true)) return;
        Guard(() => ProfileStore.Delete(kind, name));
    }

    void OnProfileExport(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        if (Selected(kind) is not { } name) return;
        var dialog = new SaveFileDialog { FileName = name + ".cfg", Filter = Loc.T("Конфиг Rust (*.cfg)|*.cfg", "Rust config (*.cfg)|*.cfg") };
        if (dialog.ShowDialog() == true) Guard(() => File.Copy(ProfileStore.PathOf(kind, name), dialog.FileName, true));
    }

    void OnProfileImport(object sender, RoutedEventArgs e)
    {
        var kind = KindOf(sender);
        var dialog = new OpenFileDialog { Filter = Loc.T("Конфиг Rust (*.cfg)|*.cfg", "Rust config (*.cfg)|*.cfg") };
        if (dialog.ShowDialog() != true) return;
        var name = Path.GetFileNameWithoutExtension(dialog.FileName);
        Guard(() => File.Copy(dialog.FileName, ProfileStore.PathOf(kind, name), true));
    }

    // ---- backups ------------------------------------------------------------------------------

    string BackupKind => BackupKeys.IsChecked == true ? "keys" : "client";

    void OnBackupKind(object sender, RoutedEventArgs e)
    {
        if (Backups != null) Backups.ItemsSource = BackupStore.List(BackupKind);
    }

    void OnRestoreBackup(object sender, RoutedEventArgs e)
    {
        if (Backups.SelectedItem is not BackupStore.Entry entry)
        {
            Dialogs.Info(Loc.T("Резервные копии", "Backups"), Loc.T("Выберите копию в списке.", "Pick a backup in the list."));
            return;
        }
        if (!Dialogs.EnsureRustClosed()) return;
        var target = BackupKind == "keys" ? RustGame.KeysCfgPath! : RustGame.ClientCfgPath!;
        Guard(() =>
        {
            BackupStore.SaveCopy(target, BackupKind);
            File.Copy(entry.File, target, true);
            Dialogs.Info(Loc.T("Резервные копии", "Backups"), Loc.T($"Восстановлена версия от {entry.Title}.", $"Restored the version from {entry.Title}."));
        });
    }

    void OnOpenData(object sender, RoutedEventArgs e) => Shell.Open(AppPaths.Roaming);
    void OnOpenLogs(object sender, RoutedEventArgs e) => Shell.Open(AppPaths.Logs);

    void OnResetKey(object sender, RoutedEventArgs e)
    {
        Settings.Current.SteamApiKey = null;
        Settings.Save();
        Dialogs.Info("Steam API", Loc.T("Ключ удалён.", "Key removed."));
    }
}
