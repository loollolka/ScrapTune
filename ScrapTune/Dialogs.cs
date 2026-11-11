using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ScrapTune.Core;

namespace ScrapTune;

public static class Dialogs
{
    static Window? Owner => Application.Current?.MainWindow is { IsLoaded: true } w ? w : null;

    /// <summary>Asks before an action. <paramref name="danger"/> paints the main button red for deletions.</summary>
    public static bool Confirm(string title, string text, string? yes = null, string? no = null, bool danger = false) =>
        AppDialog.Show(danger ? DialogKind.Danger : DialogKind.Question, title, text, yes ?? Loc.T("Да", "Yes"), no ?? Loc.T("Отмена", "Cancel"));

    public static void Info(string title, string text) => AppDialog.Show(DialogKind.Info, title, text, Loc.T("Понятно", "Got it"), null);

    public static void Error(string title, string text) => AppDialog.Show(DialogKind.Error, title, text, Loc.T("Понятно", "Got it"), null);

    /// <summary>Rust rewrites client.cfg and keys.cfg when it exits, so changes made while it runs are lost.</summary>
    public static bool EnsureRustClosed()
    {
        var problem = RustGame.Check(RustGame.Folder);
        if (problem != RustFolderProblem.None)
        {
            Error(Loc.T("Rust не найден", "Rust not found"), RustGame.Describe(problem));
            return false;
        }
        if (!RustGame.IsRunning) return true;
        if (!Confirm(Loc.T("Rust запущен", "Rust is running"), Loc.T("Пока игра запущена, изменения не сохранятся: при выходе Rust перезапишет свои файлы настроек.\n\nЗакрыть Rust и продолжить?", "While the game is running, changes will not stick: when it exits, Rust overwrites its settings files.\n\nClose Rust and continue?"), Loc.T("Закрыть Rust", "Close Rust")))
            return false;
        if (RustGame.Close(TimeSpan.FromSeconds(10))) return true;
        Error(Loc.T("Не удалось закрыть Rust", "Could not close Rust"), Loc.T("Закройте игру вручную и повторите.", "Close the game manually and try again."));
        return false;
    }

    public static string? Prompt(string title, string label, string initial = "")
    {
        var box = new TextBox { Text = initial };
        var ok = AppDialog.Show(DialogKind.Edit, title, label, Loc.T("Сохранить", "Save"), Loc.T("Отмена", "Cancel"), box, () => { box.Focus(); box.SelectAll(); });
        return ok && !string.IsNullOrWhiteSpace(box.Text) ? box.Text.Trim() : null;
    }

    /// <summary>For the few bigger windows (command catalogue, Twitch sign-in): app colours with a matching title bar.</summary>
    public static Window Themed(Window w)
    {
        w.Owner = Owner;
        w.WindowStartupLocation = Owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        w.Background = (Brush)Application.Current.FindResource("Panel");
        w.FontFamily = (FontFamily)Application.Current.FindResource("UiFont");
        w.Foreground = (Brush)Application.Current.FindResource("Text");
        w.ShowInTaskbar = false;
        w.SourceInitialized += (_, _) => DarkTitleBar(w, "PanelColor");
        return w;
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Dark title bar; on Windows 11 also paints it in the app's own colours.</summary>
    public static void DarkTitleBar(Window w, string captionColorKey = "BgColor")
    {
        const int UseDarkMode = 20, BorderColor = 34, CaptionColor = 35, TextColor = 36;
        var handle = new WindowInteropHelper(w).Handle;
        int on = 1;
        DwmSetWindowAttribute(handle, UseDarkMode, ref on, sizeof(int));
        Set(CaptionColor, captionColorKey);
        Set(TextColor, "TextColor");
        Set(BorderColor, "BorderColor");

        void Set(int attribute, string key)
        {
            if (Application.Current.TryFindResource(key) is not Color c) return;
            int colorRef = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(handle, attribute, ref colorRef, sizeof(int));
        }
    }
}
