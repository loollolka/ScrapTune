using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class LevelChoice : ObservableObject
{
    public required string Name { get; init; }
    public required string Group { get; init; }
    public required string Values { get; init; }
    [ObservableProperty] bool _isChecked;
}

public sealed class OptionRow
{
    public OptionRow(GraphicsOption option, int current)
    {
        Option = option;
        Original = current;
        Levels = option.Levels.Select((l, i) => new LevelChoice
        {
            Name = l.Name,
            Group = option.Id,
            Values = string.Join("\n", l.Values.Select(v => $"{v.Name} = {v.Value}")),
            IsChecked = i == current,
        }).ToList();
    }

    public GraphicsOption Option { get; }
    public int Original { get; }
    public List<LevelChoice> Levels { get; }
    public string Title => Option.Title;
    public string Description => Option.Description;
    public string CurrentText => Original < 0 ? Loc.T("Сейчас: пользовательское", "Now: custom") : Loc.T($"Сейчас: {Option.Levels[Original].Name}", $"Now: {Option.Levels[Original].Name}");
    public int Selected => Levels.FindIndex(l => l.IsChecked);

    public void Select(int index)
    {
        for (int i = 0; i < Levels.Count; i++) Levels[i].IsChecked = i == index;
    }
}

public partial class CvarRow : ObservableObject
{
    public CvarRow(string name, string value)
    {
        Name = name;
        Original = value;
        _value = value;
    }

    public string Name { get; }
    public string Original { get; }
    [ObservableProperty] string _value;
}

public partial class GraphicsView : UserControl, IRefreshable
{
    List<OptionRow> _options = new();
    List<CvarRow> _cvars = new();

    public GraphicsView()
    {
        InitializeComponent();
        Presets.ItemsSource = GraphicsCatalog.Presets;
        Refresh();
    }

    public void Refresh()
    {
        var problem = RustGame.Check(RustGame.Folder);
        Problem.Visibility = problem == RustFolderProblem.None ? Visibility.Collapsed : Visibility.Visible;
        ProblemText.Text = RustGame.Describe(problem);
        if (problem != RustFolderProblem.None) return;

        var cfg = RustGame.LoadClientCfg();
        _options = GraphicsCatalog.Options.Select(o => new OptionRow(o, o.CurrentLevel(cfg))).ToList();
        Options.ItemsSource = _options;
        _cvars = cfg.Values.OrderBy(v => v.Key).Select(v => new CvarRow(v.Key, v.Value)).ToList();
        AllCvars.ItemsSource = _cvars;
        ApplyFilter();

        var preset = GraphicsCatalog.Presets.FirstOrDefault(p => p.Levels.All(l => _options.First(o => o.Option.Id == l.Key).Original == l.Value));
        Status.Text = preset != null ? Loc.T($"Сейчас стоит пресет «{preset.Name}».", $"The “{preset.Name}” preset is set now.") : Loc.T("Сейчас: пользовательские настройки.", "Now: custom settings.");
    }

    void OnPreset(object sender, RoutedEventArgs e)
    {
        var preset = (GraphicsPreset)((Button)sender).Tag;
        foreach (var row in _options)
            if (preset.Levels.TryGetValue(row.Option.Id, out var level)) row.Select(level);
        Status.Text = Loc.T($"Выбран пресет «{preset.Name}». Нажмите «Применить», чтобы записать в игру.", $"The “{preset.Name}” preset is selected. Press “Apply” to write it to the game.");
    }

    void OnSearch(object sender, TextChangedEventArgs e) => ApplyFilter();

    void ApplyFilter()
    {
        var view = CollectionViewSource.GetDefaultView(AllCvars.ItemsSource);
        if (view == null) return;
        var q = Search.Text.Trim();
        view.Filter = q.Length == 0 ? null : o => ((CvarRow)o).Name.Contains(q, StringComparison.OrdinalIgnoreCase);
    }

    void OnApply(object sender, RoutedEventArgs e)
    {
        if (!Dialogs.EnsureRustClosed()) return;
        var cfg = RustGame.LoadClientCfg();
        int changes = 0;

        // Manual edits first, so a chosen level wins over a stale value typed into the table.
        foreach (var row in _cvars.Where(r => r.Value != r.Original))
        {
            cfg.Set(row.Name, row.Value.Trim());
            changes++;
        }
        foreach (var row in _options)
        {
            var selected = row.Selected;
            if (selected < 0 || selected == row.Original) continue;
            foreach (var v in row.Option.Levels[selected].Values)
                if (cfg.Has(v.Name)) cfg.Set(v.Name, v.Value);
            changes++;
        }

        if (changes == 0)
        {
            Status.Text = Loc.T("Нечего применять: изменений нет.", "Nothing to apply: no changes.");
            return;
        }
        RustGame.SaveClientCfg(cfg);
        Refresh();
        Status.Text = Loc.T($"Сохранено изменений: {changes}. Резервная копия client.cfg сделана.", $"Changes saved: {changes}. A backup of client.cfg was made.");
    }

    void OnReset(object sender, RoutedEventArgs e) => Refresh();
}
