using System.Windows;
using System.Windows.Controls;
using ScrapTune.Core;

namespace ScrapTune.Views;

/// <summary>The form for a new automation rule: what starts it and which custom command it runs.</summary>
public static class AutomationEditor
{
    public static bool Add(Guid server)
    {
        var res = Application.Current.Resources;
        TextBlock Label(string text) => new() { Text = text, Style = (Style)res["SubText"], Margin = new Thickness(0, 12, 0, 4) };
        TextBlock Hint(string text) => new() { Text = text, Style = (Style)res["SubText"] };
        var group = Guid.NewGuid().ToString("N");

        var byAlarm = new RadioButton { Content = Loc.T("Сработала сигнализация", "An alarm fired"), GroupName = "t" + group, Style = (Style)res["Segment"], IsChecked = true };
        var byNight = new RadioButton { Content = Loc.T("Ночь и утро", "Night and morning"), GroupName = "t" + group, Style = (Style)res["Segment"] };
        var triggerPanel = new WrapPanel { Children = { byAlarm, byNight } };

        var alarms = RustPlusService.Data.Devices.Where(d => d.ServerId == server && d.Type == 2).ToList();
        var alarmRadios = alarms.Select(a => new RadioButton { Content = a.Name, Tag = a.EntityId, GroupName = "a" + group, Style = (Style)res["Segment"] }).ToList();
        if (alarmRadios.Count > 0) alarmRadios[0].IsChecked = true;
        var alarmList = new WrapPanel();
        alarmRadios.ForEach(r => alarmList.Children.Add(r));
        var alarmPanel = new StackPanel
        {
            Children =
            {
                Label(Loc.T("Какая сигнализация", "Which alarm")),
                alarmRadios.Count > 0 ? alarmList : Hint(Loc.T("На этом сервере нет привязанных смарт-сигнализаций. Привяжите её в игре: посмотрите на сигнализацию, удерживайте E → «Привязать».", "There are no paired smart alarms on this server. Pair one in game: look at the alarm, hold E → “Pair”.")),
            },
        };

        var commands = RustPlusService.CommandsFor(server);
        var commandRadios = commands.Select(c => new RadioButton { Content = "!" + c.Name, Tag = c, GroupName = "c" + group, Style = (Style)res["Segment"], ToolTip = RustPlusService.Describe(c) }).ToList();
        var commandList = new WrapPanel();
        commandRadios.ForEach(r => commandList.Children.Add(r));
        var commandHint = Hint("");
        var commandPanel = new StackPanel { Children = { Label(Loc.T("Что сделать — своя команда", "What to do: your command")), commandRadios.Count > 0 ? commandList : Hint(Loc.T("Сначала создайте команду в «Своих командах», например «!база» — включить турели.", "First create a command in “Custom commands”, for example “!base” to turn on the turrets.")), commandHint } };

        void Update()
        {
            bool night = byNight.IsChecked == true;
            alarmPanel.Visibility = night ? Visibility.Collapsed : Visibility.Visible;
            foreach (var r in commandRadios) r.IsEnabled = !night || ((CustomCommand)r.Tag).Action != CommandAction.Text;
            commandHint.Text = night
                ? Loc.T("Ночью устройства команды включатся, утром выключатся.", "At night the command's devices turn on, in the morning they turn off.")
                : Loc.T("Команда выполнится, как будто её написали в чат; ответ придёт в чат и в уведомления, как выбрано в таблице «Уведомления».", "The command runs as if it was typed in chat; the reply goes to chat and notifications as set in the “Notifications” table.");
            commandHint.Margin = new Thickness(0, 8, 0, 0);
        }
        byAlarm.Checked += (_, _) => Update();
        byNight.Checked += (_, _) => Update();
        Update();

        var form = new StackPanel { Children = { Label(Loc.T("Когда", "When")), triggerPanel, alarmPanel, commandPanel } };
        ((TextBlock)form.Children[0]).Margin = new Thickness(0, 0, 0, 4);

        AutoRule? result = null;
        string? Validate()
        {
            bool night = byNight.IsChecked == true;
            if (!night && alarmRadios.FirstOrDefault(r => r.IsChecked == true) is not { } alarm) return Loc.T("Выберите сигнализацию.", "Pick an alarm.");
            if (commandRadios.FirstOrDefault(r => r.IsChecked == true && r.IsEnabled)?.Tag is not CustomCommand command) return Loc.T("Выберите команду.", "Pick a command.");
            result = new AutoRule
            {
                ServerId = server,
                Trigger = night ? AutoTrigger.Night : AutoTrigger.Alarm,
                AlarmId = night ? 0 : (ulong)alarmRadios.First(r => r.IsChecked == true).Tag,
                Command = command.Name,
            };
            return null;
        }

        if (!AppDialog.Show(DialogKind.Edit, Loc.T("Новое правило", "New rule"), "", Loc.T("Сохранить", "Save"), Loc.T("Отмена", "Cancel"), form, null, Validate, 560) || result == null) return false;
        RustPlusService.SaveRule(result);
        return true;
    }
}
