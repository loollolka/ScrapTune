using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ScrapTune.Core;

namespace ScrapTune.Views;

public sealed class BindRow
{
    public string Key { get; set; } = "";
    public string Command { get; set; } = "";
    public string KeyTitle => Key.Trim('[', ']').Replace("+", " + ");
    public string Title => BindCatalog.Describe(Command) ?? Loc.T("Свой бинд", "Custom bind");
}

public partial class BindsView : UserControl, IRefreshable
{
    readonly ObservableCollection<BindRow> _rows = new();
    bool _dirty;

    public BindsView()
    {
        InitializeComponent();
        List.ItemsSource = _rows;
        Ready.ItemsSource = BindCatalog.Ready;
        Refresh();
    }

    public void Refresh()
    {
        if (_dirty) return; // don't drop unsaved edits when switching pages
        var problem = RustGame.Check(RustGame.Folder);
        Problem.Visibility = problem == RustFolderProblem.None ? Visibility.Collapsed : Visibility.Visible;
        ProblemText.Text = RustGame.Describe(problem);
        _rows.Clear();
        if (problem != RustFolderProblem.None) return;
        foreach (var b in RustGame.LoadBinds()) _rows.Add(new BindRow { Key = b.Key, Command = b.Command });
        Status.Text = Loc.T($"Биндов: {_rows.Count}. Изменения сохраняются в keys.cfg с резервной копией.", $"Binds: {_rows.Count}. Changes are saved to keys.cfg with a backup.");
        ApplyFilter();
        OnNew(this, new RoutedEventArgs());
    }

    void MarkDirty()
    {
        _dirty = true;
        Status.Text = Loc.T("Есть несохранённые изменения — нажмите «Сохранить в игру».", "There are unsaved changes: press “Save to game”.");
        CollectionViewSource.GetDefaultView(_rows).Refresh();
    }

    void OnSearch(object sender, TextChangedEventArgs e) => ApplyFilter();

    void ApplyFilter()
    {
        var q = Search.Text.Trim();
        CollectionViewSource.GetDefaultView(_rows).Filter = q.Length == 0 ? null : o =>
        {
            var r = (BindRow)o;
            return r.Key.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Command.Contains(q, StringComparison.OrdinalIgnoreCase)
                || r.Title.Contains(q, StringComparison.OrdinalIgnoreCase);
        };
    }

    void OnFindByKey(object sender, RoutedEventArgs e)
    {
        if (KeyCapture.Show() is { } key) Search.Text = key;
    }

    void OnCaptureKey(object sender, RoutedEventArgs e)
    {
        if (KeyCapture.Show() is { } key) KeyBox.Text = key;
    }

    void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is not BindRow row) return;
        KeyBox.Text = row.Key;
        CommandBox.Text = row.Command;
        EditorTitle.Text = Loc.T($"Бинд {row.KeyTitle}", $"Bind {row.KeyTitle}");
        DeleteButton.IsEnabled = true;
    }

    void OnNew(object sender, RoutedEventArgs e)
    {
        List.SelectedItem = null;
        KeyBox.Text = "";
        CommandBox.Text = "";
        EditorTitle.Text = Loc.T("Новый бинд", "New bind");
        DeleteButton.IsEnabled = false;
    }

    void OnUpsert(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Text.Trim().ToLowerInvariant();
        var command = CommandBox.Text.Trim();
        if (key.Length == 0 || command.Length == 0)
        {
            Dialogs.Error(Loc.T("Бинд", "Bind"), Loc.T("Укажите клавишу и команду.", "Set a key and a command."));
            return;
        }

        var selected = List.SelectedItem as BindRow;
        var clash = _rows.FirstOrDefault(r => r != selected && r.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
        if (clash != null)
        {
            if (!Dialogs.Confirm(Loc.T("Клавиша занята", "Key already used"), Loc.T($"На {clash.KeyTitle} уже назначено: {clash.Title} ({clash.Command}). Заменить?", $"{clash.KeyTitle} is already bound to: {clash.Title} ({clash.Command}). Replace it?"), Loc.T("Заменить", "Replace"))) return;
            _rows.Remove(clash);
        }

        if (selected != null)
        {
            selected.Key = key;
            selected.Command = command;
        }
        else
        {
            selected = new BindRow { Key = key, Command = command };
            _rows.Add(selected);
        }
        MarkDirty();
        List.SelectedItem = selected;
        List.ScrollIntoView(selected);
    }

    void OnDelete(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not BindRow row) return;
        _rows.Remove(row);
        MarkDirty();
        OnNew(sender, e);
    }

    void OnCatalog(object sender, RoutedEventArgs e)
    {
        var list = new ListBox { Height = 420, Width = 460 };
        var view = new ListCollectionView(BindCatalog.Commands.ToList());
        view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CommandInfo.Category)));
        list.ItemsSource = view;
        list.DisplayMemberPath = nameof(CommandInfo.Title);
        list.GroupStyle.Add(new GroupStyle
        {
            HeaderTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse(
                "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                "<TextBlock Text='{Binding Name}' FontWeight='SemiBold' Foreground='{DynamicResource Accent}' Margin='4,10,0,4'/></DataTemplate>"),
        });
        var ok = new Button { Content = Loc.T("Добавить", "Add"), IsDefault = true, Style = (Style)FindResource("Primary"), Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
        var win = Dialogs.Themed(new Window { Title = Loc.T("Каталог команд", "Command catalog"), SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize });
        ok.Click += (_, _) => win.DialogResult = list.SelectedItem != null;
        list.MouseDoubleClick += (_, _) => win.DialogResult = list.SelectedItem != null;
        win.Content = new StackPanel { Margin = new Thickness(16), Children = { list, ok } };
        if (win.ShowDialog() != true || list.SelectedItem is not CommandInfo cmd) return;
        CommandBox.Text = CommandBox.Text.Trim().Length == 0 ? cmd.Command : CommandBox.Text.TrimEnd(';', ' ') + ";" + cmd.Command;
    }

    void OnReady(object sender, RoutedEventArgs e)
    {
        var ready = (ReadyBind)((Button)sender).Tag;
        int count = ready.DefaultCount;
        if (ready.CountLabel != null)
        {
            var input = Dialogs.Prompt(ready.Title, ready.CountLabel, ready.DefaultCount.ToString());
            if (input == null || !int.TryParse(input, out count) || count <= 0) return;
        }
        OnNew(sender, e);
        CommandBox.Text = ready.Build(count);
        EditorTitle.Text = ready.Title;
        Status.Text = Loc.T("Назначьте клавишу и нажмите «Сохранить бинд».", "Assign a key and press “Save bind”.");
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.EnsureRustClosed()) return;
        RustGame.SaveBinds(_rows.Select(r => new Bind { Key = r.Key, Command = r.Command }));
        _dirty = false;
        Refresh();
        Status.Text = Loc.T("Бинды сохранены в keys.cfg.", "Binds saved to keys.cfg.");
    }

    void OnReset(object sender, RoutedEventArgs e)
    {
        _dirty = false;
        Refresh();
    }
}

/// <summary>Waits for a key, mouse button or wheel and returns its name in keys.cfg format.</summary>
public static class KeyCapture
{
    static readonly Dictionary<Key, string> Names = new()
    {
        [Key.Space] = "space", [Key.Enter] = "enter", [Key.Tab] = "tab", [Key.Escape] = "escape", [Key.Back] = "backspace",
        [Key.Delete] = "delete", [Key.Insert] = "insert", [Key.Home] = "home", [Key.End] = "end",
        [Key.PageUp] = "pageup", [Key.PageDown] = "pagedown", [Key.Up] = "uparrow", [Key.Down] = "downarrow",
        [Key.Left] = "leftarrow", [Key.Right] = "rightarrow", [Key.LeftShift] = "leftshift", [Key.RightShift] = "rightshift",
        [Key.LeftCtrl] = "leftctrl", [Key.RightCtrl] = "rightctrl", [Key.LeftAlt] = "leftalt", [Key.RightAlt] = "rightalt",
        [Key.CapsLock] = "capslock", [Key.OemTilde] = "backquote", [Key.OemMinus] = "minus", [Key.OemPlus] = "equals",
        [Key.OemOpenBrackets] = "leftbracket", [Key.Oem6] = "rightbracket", [Key.Oem1] = "semicolon", [Key.Oem7] = "quote",
        [Key.OemComma] = "comma", [Key.OemPeriod] = "period", [Key.Oem2] = "slash", [Key.Oem5] = "backslash",
        [Key.Add] = "numpadplus", [Key.Subtract] = "numpadminus", [Key.Multiply] = "numpadmultiply", [Key.Divide] = "numpaddivide",
        [Key.Decimal] = "numpadperiod",
    };

    static string? Name(Key key)
    {
        if (key is >= Key.A and <= Key.Z) return key.ToString().ToLowerInvariant();
        if (key is >= Key.D0 and <= Key.D9) return ((int)(key - Key.D0)).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return "numpad" + (int)(key - Key.NumPad0);
        if (key is >= Key.F1 and <= Key.F24) return "f" + ((int)(key - Key.F1) + 1);
        return Names.TryGetValue(key, out var n) ? n : null;
    }

    static bool IsModifier(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt;

    static string WithModifiers(string main)
    {
        var mods = new List<string>();
        if (Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl)) mods.Add("leftctrl");
        if (Keyboard.IsKeyDown(Key.LeftShift) || Keyboard.IsKeyDown(Key.RightShift)) mods.Add("leftshift");
        if (Keyboard.IsKeyDown(Key.LeftAlt) || Keyboard.IsKeyDown(Key.RightAlt)) mods.Add("leftalt");
        return mods.Count == 0 ? main : $"[{string.Join('+', mods)}+{main}]";
    }

    public static string? Show()
    {
        string? result = null;
        Key? pendingModifier = null;
        var text = new TextBlock
        {
            Text = Loc.T("Нажмите клавишу, кнопку мыши или прокрутите колесо.\nДля сочетания держите Ctrl, Shift или Alt.\nEsc — отмена.", "Press a key, a mouse button or scroll the wheel.\nFor a combination hold Ctrl, Shift or Alt.\nEsc cancels."),
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(30),
        };
        var win = Dialogs.Themed(new Window { Title = Loc.T("Задайте клавишу", "Set a key"), Width = 420, Height = 200, ResizeMode = ResizeMode.NoResize, Content = text });

        win.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && pendingModifier == null) { win.Close(); return; }
            if (IsModifier(key)) { pendingModifier = key; return; }
            pendingModifier = null;
            if (Name(key) is { } name) { result = WithModifiers(name); win.Close(); }
        };
        win.PreviewKeyUp += (_, e) =>
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (pendingModifier == key && Name(key) is { } name) { result = name; win.Close(); }
        };
        win.PreviewMouseDown += (_, e) =>
        {
            e.Handled = true;
            var name = e.ChangedButton switch
            {
                MouseButton.Left => "mouse0", MouseButton.Right => "mouse1", MouseButton.Middle => "mouse2",
                MouseButton.XButton1 => "mouse3", MouseButton.XButton2 => "mouse4", _ => null,
            };
            if (name != null) { result = WithModifiers(name); win.Close(); }
        };
        win.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            result = WithModifiers(e.Delta > 0 ? "mousewheelup" : "mousewheeldown");
            win.Close();
        };
        win.ShowDialog();
        return result;
    }
}
