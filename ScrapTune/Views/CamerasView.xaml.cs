using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class CamerasView : UserControl
{
    static readonly string Custom = Loc.T("Мои камеры", "My cameras");

    public CamerasView()
    {
        InitializeComponent();
        Show();
    }

    void Show()
    {
        var q = Search.Text.Trim();
        Groups.ItemsSource = Settings.Current.CustomCameraCodes
            .Select(c => new CameraCode { Monument = Custom + (c.Monument.Length > 0 ? $": {c.Monument}" : ""), Code = c.Code })
            .Concat(CameraCodes.BuiltIn)
            .Where(c => q.Length == 0 || c.Code.Contains(q, StringComparison.OrdinalIgnoreCase) || c.Monument.Contains(q, StringComparison.OrdinalIgnoreCase))
            .GroupBy(c => c.Monument)
            .ToList();
    }

    void OnSearch(object sender, TextChangedEventArgs e) => Show();

    void OnCopy(object sender, RoutedEventArgs e)
    {
        var code = (CameraCode)((Button)sender).Tag;
        Clipboard.SetText(code.Code);
        Copied.Text = Loc.T($"Скопировано: {code.Code}", $"Copied: {code.Code}");
    }

    void OnAdd(object sender, RoutedEventArgs e)
    {
        var code = NewCode.Text.Trim().ToUpperInvariant();
        if (code.Length == 0) return;
        Settings.Current.CustomCameraCodes.Add(new CameraCode { Monument = NewPlace.Text.Trim(), Code = code });
        Settings.Save();
        NewCode.Clear();
        NewPlace.Clear();
        Show();
    }

    void OnRemove(object sender, MouseButtonEventArgs e)
    {
        var code = (CameraCode)((Button)sender).Tag;
        if (!code.Monument.StartsWith(Custom)) return;
        if (!Dialogs.Confirm(Loc.T("Удалить код?", "Delete the code?"), Loc.T($"Код {code.Code} будет удалён из списка.", $"The code {code.Code} will be removed from the list."), Loc.T("Удалить", "Delete"), danger: true)) return;
        Settings.Current.CustomCameraCodes.RemoveAll(c => c.Code == code.Code);
        Settings.Save();
        Show();
    }
}
