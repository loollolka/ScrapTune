using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using ScrapTune.Core;

namespace ScrapTune.Views;

public partial class TweakRow : ObservableObject
{
    public TweakRow(RustTweak tweak, bool? state, bool available)
    {
        Tweak = tweak;
        Original = state;
        _isOn = state;
        Available = available;
    }

    public RustTweak Tweak { get; }
    public bool? Original { get; }
    public bool Available { get; }
    public string Title => Tweak.Title;
    public string Description => Available ? Tweak.Description : Loc.T("В вашей версии Rust нет этих параметров.", "Your version of Rust does not have these settings.");
    public string Technical => string.Join("  ", Tweak.Changes.Select(c => $"{c.Name} {c.Value}"));

    [ObservableProperty] bool? _isOn;

    public bool Changed => IsOn != null && IsOn != Original;
}

public sealed record TweakGroup(string Name, string Description, List<TweakRow> Rows);

public partial class TweaksView : UserControl, IRefreshable
{
    static readonly Dictionary<string, string> GroupText = new()
    {
        [RustTweaks.Recommended] = Loc.T("Стоит включить почти всем: больше FPS и меньше мешающих эффектов.", "Worth turning on for almost everyone: more FPS and fewer distracting effects."),
        [RustTweaks.Visual] = Loc.T("Анимации и отображение объектов.", "Animations and how objects are shown."),
        [RustTweaks.Interface] = Loc.T("Удобства интерфейса и меню.", "Interface and menu conveniences."),
        [RustTweaks.Experimental] = Loc.T("Меняют привычное поведение игры — читайте описание.", "They change how the game usually behaves: read the description."),
    };

    public TweaksView()
    {
        InitializeComponent();
        Refresh();
    }

    public void Refresh()
    {
        var problem = RustGame.Check(RustGame.Folder);
        Problem.Visibility = problem == RustFolderProblem.None ? Visibility.Collapsed : Visibility.Visible;
        ProblemText.Text = RustGame.Describe(problem);
        if (problem != RustFolderProblem.None)
        {
            Groups.ItemsSource = null;
            return;
        }

        var cfg = RustGame.LoadClientCfg();
        Groups.ItemsSource = RustTweaks.Groups.Select(g => new TweakGroup(g, GroupText[g],
            RustTweaks.All.Where(t => t.Group == g)
                .Select(t => new TweakRow(t, t.State(cfg) ?? false, t.Changes.Any(c => cfg.Has(c.Name))))
                .ToList())).ToList();
    }

    IEnumerable<TweakRow> Rows => (Groups.ItemsSource as IEnumerable<TweakGroup>)?.SelectMany(g => g.Rows) ?? Enumerable.Empty<TweakRow>();

    void OnApply(object sender, RoutedEventArgs e)
    {
        var changed = Rows.Where(r => r.Changed).ToList();
        if (changed.Count == 0)
        {
            Status.Text = Loc.T("Нечего применять: изменений нет.", "Nothing to apply: no changes.");
            return;
        }
        if (!Dialogs.EnsureRustClosed()) return;

        var cfg = RustGame.LoadClientCfg();
        foreach (var row in changed) RustTweakState.Apply(cfg, row.Tweak, row.IsOn == true);
        RustGame.SaveClientCfg(cfg);
        Status.Text = Loc.T($"Готово: изменено твиков — {changed.Count}. Резервная копия client.cfg сохранена.", $"Done: tweaks changed: {changed.Count}. A backup of client.cfg was saved.");
        Refresh();
    }

    void OnReset(object sender, RoutedEventArgs e)
    {
        Refresh();
        Status.Text = Loc.T("Изменения отменены.", "Changes undone.");
    }
}
