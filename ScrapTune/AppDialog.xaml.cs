using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace ScrapTune;

public enum DialogKind { Question, Danger, Info, Error, Edit }

/// <summary>The app's own confirmation and message window, used instead of the Windows message box.</summary>
public partial class AppDialog : Window
{
    AppDialog()
    {
        InitializeComponent();
        Root.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => Animate();
#if DEBUG
        Loaded += (_, _) =>
        {
            if (SnapshotPath == null) return;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            timer.Tick += (_, _) => { timer.Stop(); SaveSnapshot(); };
            timer.Start();
        };
#endif
    }

    /// <summary>Shows the dialog modally; true when the main button was pressed.</summary>
    /// <param name="validate">Checked when the main button is pressed: an error message keeps the dialog open and is shown in it.</param>
    public static bool Show(DialogKind kind, string title, string text, string ok, string? cancel, UIElement? extra = null, Action? loaded = null,
        Func<string?>? validate = null, double width = 460)
    {
        var app = Application.Current;
        if (app == null) return false;
        if (!app.Dispatcher.CheckAccess())
            return app.Dispatcher.Invoke(() => Show(kind, title, text, ok, cancel, extra, loaded, validate, width));

        var dialog = new AppDialog { Width = width, _validate = validate };
        dialog.Fill(kind, title, text, ok, cancel, extra);
        if (loaded != null) dialog.Loaded += (_, _) => loaded();

        var main = app.MainWindow as MainWindow;
        var owner = main is { IsLoaded: true, IsVisible: true } && main.WindowState != WindowState.Minimized ? main : null;
        if (owner != null)
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            // Hidden in the tray: show on top of whatever the user is doing.
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
        }

        owner?.SetDimmed(true);
        try { return dialog.ShowDialog() == true; }
        finally { owner?.SetDimmed(false); }
    }

    void Fill(DialogKind kind, string title, string text, string ok, string? cancel, UIElement? extra)
    {
        var (glyph, tint, soft) = kind switch
        {
            DialogKind.Danger => ("", "Bad", "BadSoft"),
            DialogKind.Error => ("", "Bad", "BadSoft"),
            DialogKind.Info => ("", "Accent", "AccentSoft"),
            DialogKind.Edit => ("", "Accent", "AccentSoft"),
            _ => ("", "Accent", "AccentSoft"),
        };
        IconGlyph.Text = glyph;
        IconGlyph.Foreground = (Brush)FindResource(tint);
        IconTile.Background = (Brush)FindResource(soft);

        Title = title;
        TitleText.Text = title;
        BodyText.Text = text;
        BodyText.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        // Short messages read best centred under the title; lists and long explanations stay left-aligned.
        BodyText.TextAlignment = text.Contains('\n') || text.Length > 150 ? TextAlignment.Left : TextAlignment.Center;

        if (extra != null)
        {
            Extra.Content = extra;
            Extra.Visibility = Visibility.Visible;
        }

        OkButton.Content = ok;
        if (kind == DialogKind.Danger) OkButton.Style = (Style)FindResource("Danger");
        if (cancel == null)
        {
            // A single button: it spans the row and Esc closes the dialog too.
            CancelButton.Visibility = Visibility.Collapsed;
            Grid.SetColumn(OkButton, 0);
            Grid.SetColumnSpan(OkButton, 3);
            OkButton.IsCancel = true;
        }
        else CancelButton.Content = cancel;
    }

    void Animate()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(140);
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.96, 1, time) { EasingFunction = ease });
        Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.96, 1, time) { EasingFunction = ease });
        if (Extra.Content is not UIElement) OkButton.Focus();
    }

#if DEBUG
    /// <summary>UI check: draws the dimmed main window with this dialog on top into a PNG, then quits.</summary>
    public static string? SnapshotPath { get; set; }

    void SaveSnapshot()
    {
        try { WriteSnapshot(); }
        catch (Exception e) { Core.Log.Error("ui-demo snapshot", e); }
        DialogResult = false;
        Application.Current.Shutdown();
    }

    void WriteSnapshot()
    {
        Core.Log.Write($"ui-demo: snapshot, owner={Owner != null}");
        if (Owner is not { Content: FrameworkElement main } || SnapshotPath == null) return;
        static RenderTargetBitmap Render(FrameworkElement e)
        {
            // Rendering keeps the element's margin offset, so the bitmap needs room for it on both sides.
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(e.ActualWidth + e.Margin.Left + e.Margin.Right),
                (int)Math.Ceiling(e.ActualHeight + e.Margin.Top + e.Margin.Bottom), 96, 96, PixelFormats.Pbgra32);
            bmp.Render(e);
            return bmp;
        }
        var back = Render(main);
        var front = Render((FrameworkElement)Content);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(back, new Rect(0, 0, back.Width, back.Height));
            dc.DrawImage(front, new Rect((back.Width - front.Width) / 2, (back.Height - front.Height) / 2, front.Width, front.Height));
        }
        var all = new RenderTargetBitmap(back.PixelWidth, back.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        all.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(all));
        using (var file = File.Create(SnapshotPath)) png.Save(file);
    }
#endif

    Func<string?>? _validate;

    void OnOk(object sender, RoutedEventArgs e)
    {
        if (_validate?.Invoke() is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        DialogResult = true;
    }

    void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
