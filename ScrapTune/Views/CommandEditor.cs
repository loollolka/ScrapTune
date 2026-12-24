using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ScrapTune.Core;

namespace ScrapTune.Views;

/// <summary>The form for making or changing a custom team chat command.</summary>
public static class CommandEditor
{
    static readonly (CommandAction Action, string Title)[] Actions =
    {
        (CommandAction.On, Loc.T("Включить", "Turn on")), (CommandAction.Off, Loc.T("Выключить", "Turn off")), (CommandAction.Toggle, Loc.T("Переключить", "Toggle")),
        (CommandAction.Timed, Loc.T("Включить на время", "Turn on for a while")), (CommandAction.Text, Loc.T("Ответить текстом", "Reply with text")),
    };

    /// <summary>Shows the form; true when the command was saved.</summary>
    public static bool Edit(Guid server, CustomCommand? original)
    {
        var res = Application.Current.Resources;
        TextBlock Label(string text) => new() { Text = text, Style = (Style)res["SubText"], Margin = new Thickness(0, 12, 0, 4) };

        var name = new TextBox { Text = original?.Name ?? "" };
        var namePanel = new DockPanel();
        var bang = new TextBlock { Text = "!", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = (System.Windows.Media.Brush)res["Accent"] };
        DockPanel.SetDock(bang, Dock.Left);
        namePanel.Children.Add(bang);
        namePanel.Children.Add(name);

        var group = "action-" + Guid.NewGuid().ToString("N");
        var actionPanel = new WrapPanel();
        var radios = Actions.Select(a => new RadioButton { Content = a.Title, Tag = a.Action, GroupName = group, Style = (Style)res["Segment"] }).ToList();
        radios.ForEach(r => actionPanel.Children.Add(r));

        var switches = RustPlusService.SwitchesOf(server);
        var deviceList = new StackPanel();
        var boxes = switches.Select(d => new CheckBox { Content = d.Name, Tag = d.EntityId, IsChecked = original?.Devices.Contains(d.EntityId) == true, Margin = new Thickness(0, 2, 0, 4) }).ToList();
        boxes.ForEach(b => deviceList.Children.Add(b));
        if (switches.Count == 0)
            deviceList.Children.Add(new TextBlock { Text = Loc.T("На этом сервере пока нет смарт-переключателей. Привяжите их в игре: посмотрите на переключатель, удерживайте E → «Привязать».", "There are no smart switches on this server yet. Pair them in game: look at the switch, hold E → “Pair”."), Style = (Style)res["SubText"] });
        var devicePanel = new StackPanel { Children = { Label(Loc.T("Устройства", "Devices")), new ScrollViewer { Content = deviceList, MaxHeight = 170, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } } };

        var minutes = new TextBox { Text = ((original?.Seconds ?? 600) / 60.0).ToString("0.##", CultureInfo.CurrentCulture), Width = 90, HorizontalAlignment = HorizontalAlignment.Left };
        var timePanel = new StackPanel
        {
            Children =
            {
                Label(Loc.T("На сколько минут", "For how many minutes")),
                minutes,
                new TextBlock { Style = (Style)res["SubText"], Margin = new Thickness(0, 8, 0, 0), Text = Loc.T("В чате можно указать другое время: «!печки 45» — минуты, «!печки 2ч» или «2h», «!печки 30с» или «30s». «!выкл печки» (или «!off печки») выключит раньше.", "In chat you can give another time: “!heaters 45” is minutes, “!heaters 2h” is hours, “!heaters 30s” is seconds. “!off heaters” turns them off early.") },
            },
        };

        var reply = new TextBox { Text = original?.Text ?? "", MaxLength = 200 };
        var textPanel = new StackPanel { Children = { Label(Loc.T("Текст ответа", "Reply text")), reply } };

        var onlyMe = new CheckBox { Content = Loc.T("Только я — тиммейты не смогут её запускать", "Only me: teammates cannot run it"), IsChecked = original?.OnlyMe == true, Margin = new Thickness(0, 16, 0, 0) };

        var form = new StackPanel
        {
            Children = { Label(Loc.T("Слово в чате", "Word in chat")), namePanel, Label(Loc.T("Что делает", "What it does")), actionPanel, devicePanel, timePanel, textPanel, onlyMe },
        };
        ((TextBlock)form.Children[0]).Margin = new Thickness(0, 0, 0, 4);

        CommandAction Selected() => radios.FirstOrDefault(r => r.IsChecked == true)?.Tag is CommandAction a ? a : CommandAction.On;
        void UpdateVisibility()
        {
            var a = Selected();
            devicePanel.Visibility = a == CommandAction.Text ? Visibility.Collapsed : Visibility.Visible;
            timePanel.Visibility = a == CommandAction.Timed ? Visibility.Visible : Visibility.Collapsed;
            textPanel.Visibility = a == CommandAction.Text ? Visibility.Visible : Visibility.Collapsed;
        }
        radios.First(r => (CommandAction)r.Tag == (original?.Action ?? CommandAction.On)).IsChecked = true;
        radios.ForEach(r => r.Checked += (_, _) => UpdateVisibility());
        UpdateVisibility();

        var draft = new CustomCommand();
        void Collect()
        {
            draft.ServerId = server;
            draft.Name = name.Text.Trim().TrimStart('!');
            draft.Action = Selected();
            draft.Devices = boxes.Where(b => b.IsChecked == true).Select(b => (ulong)b.Tag).ToList();
            draft.Text = reply.Text.Trim();
            draft.OnlyMe = onlyMe.IsChecked == true;
            var m = minutes.Text.Trim().Replace(',', '.');
            draft.Seconds = double.TryParse(m, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? (int)Math.Round(n * 60) : 0;
        }

        string? Validate()
        {
            Collect();
            if (draft.Action == CommandAction.Timed && draft.Seconds <= 0) return Loc.T("Впишите время в минутах, например 10 или 1,5.", "Enter the time in minutes, for example 10 or 1.5.");
            return RustPlusService.Validate(draft, original);
        }

        var title = original == null ? Loc.T("Новая команда", "New command") : Loc.T($"Команда !{original.Name}", $"Command !{original.Name}");
        if (!AppDialog.Show(DialogKind.Edit, title, "", Loc.T("Сохранить", "Save"), Loc.T("Отмена", "Cancel"), form, () => { name.Focus(); name.SelectAll(); }, Validate, 560))
            return false;

        var target = original ?? new CustomCommand();
        target.ServerId = draft.ServerId;
        target.Name = draft.Name;
        target.Action = draft.Action;
        target.Devices = draft.Action == CommandAction.Text ? new() : draft.Devices;
        target.Seconds = draft.Action == CommandAction.Timed ? draft.Seconds : target.Seconds;
        target.Text = draft.Action == CommandAction.Text ? draft.Text : "";
        target.OnlyMe = draft.OnlyMe;
        RustPlusService.SaveCommand(target);
        return true;
    }
}
