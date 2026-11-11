using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
        GammaSlider.Value = Settings.Current.Gamma;
        Links.ItemsSource = UsefulLinks.All;
        UpdateGamma();
        OnZapretCheck(this, new RoutedEventArgs());
    }

    void OnGammaChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsInitialized) return;
        Settings.Current.Gamma = Math.Round(e.NewValue, 1);
        Settings.Save();
        if (Gamma.IsBoosted) Gamma.Apply(Settings.Current.Gamma);
        UpdateGamma();
    }

    void OnGammaToggle(object sender, RoutedEventArgs e)
    {
        if (Gamma.IsBoosted) Gamma.Reset();
        else if (!Gamma.Apply(Settings.Current.Gamma))
            Dialogs.Error(Loc.T("Калибровка", "Calibration"), Loc.T("Windows не разрешила изменить гамму. Попробуйте значение поменьше.", "Windows did not allow changing the gamma. Try a smaller value."));
        UpdateGamma();
    }

    public void UpdateGamma()
    {
        GammaValue.Text = Settings.Current.Gamma.ToString("0.0");
        GammaButton.Content = Gamma.IsBoosted ? Loc.T("Выключить", "Turn off") : Loc.T("Включить", "Turn on");
    }

    void OnZapretCheck(object sender, RoutedEventArgs e)
    {
        var services = ZapretFix.DriverServices();
        ZapretState.Text = (ZapretFix.WinwsRunning ? Loc.T("Zapret (winws.exe) запущен. ", "Zapret (winws.exe) is running. ") : Loc.T("Zapret (winws.exe) не запущен. ", "Zapret (winws.exe) is not running. "))
            + (services.Count > 0 ? Loc.T("Найдена служба: ", "Service found: ") + string.Join(", ", services) : Loc.T("Служба WinDivert не найдена.", "The WinDivert service was not found."));
    }

    void OnZapret(object sender, RoutedEventArgs e)
    {
        if (!Elevation.IsAdmin)
        {
            Dialogs.Error(Loc.T("Фикс Zapret", "Zapret fix"), Loc.T("Нужны права администратора — перезапустите программу от администратора.", "Administrator rights needed: restart the program as administrator."));
            return;
        }
        if (!ZapretFix.WinwsRunning && !Dialogs.Confirm(Loc.T("Zapret не запущен", "Zapret is not running"), Loc.T("Инструмент нужен, когда Zapret работает. Всё равно удалить службу WinDivert?", "This tool is for when Zapret is running. Remove the WinDivert service anyway?"), Loc.T("Удалить службу", "Remove service"), danger: true))
            return;
        Dialogs.Info(Loc.T("Фикс Zapret", "Zapret fix"), ZapretFix.Run());
        OnZapretCheck(sender, e);
    }

    void OnLink(object sender, RoutedEventArgs e) => Shell.Open((string)((Button)sender).Tag);
}
