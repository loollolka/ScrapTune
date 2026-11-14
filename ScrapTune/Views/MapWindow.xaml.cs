using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AppMarkerType = RustPlusContracts.AppMarkerType;
using ScrapTune.Core;

namespace ScrapTune.Views;

/// <summary>Live server map: the island picture with the grid, teammates, cargo, heli, chinook, wrecks and shops.</summary>
public partial class MapWindow : Window
{
    static MapWindow? _open;
    MapImage? _shownMap;
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(700) };
    Point? _dragFrom;
    Point _panAtDrag;

    static readonly (string Title, Color Color)[] Kinds =
    {
        (Loc.T("Тиммейт в игре", "Teammate in game"), Color.FromRgb(0x4A, 0xDE, 0x80)), (Loc.T("Не в сети", "Offline"), Color.FromRgb(0x87, 0x96, 0xB5)), (Loc.T("Мёртв", "Dead"), Color.FromRgb(0xF8, 0x71, 0x71)),
        (Loc.T("Карго", "Cargo"), Color.FromRgb(0xF5, 0x9E, 0x0B)), (Loc.T("Вертолёт", "Helicopter"), Color.FromRgb(0xEF, 0x44, 0x44)), (Loc.T("Чинук", "Chinook"), Color.FromRgb(0xA7, 0x8B, 0xFA)),
        (Loc.T("Обломки", "Debris"), Color.FromRgb(0xFB, 0x92, 0x3C)), (Loc.T("Ящик", "Crate"), Color.FromRgb(0xFD, 0xE0, 0x47)), (Loc.T("Магазин", "Shop"), Color.FromRgb(0x38, 0xBD, 0xF8)),
    };

    public static void ShowSingle()
    {
        if (_open != null)
        {
            if (_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
            return;
        }
        _open = new MapWindow();
        if (Application.Current.MainWindow is { IsVisible: true } main) _open.Owner = main;
        _open.Show();
    }

    MapWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => Dialogs.DarkTitleBar(this);
        // Only teammates still come through Rust+: Facepunch removed shops and events from it on 6 August 2026.
        foreach (var (title, color) in Kinds.Take(3))
        {
            Legend.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(color), Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            Legend.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("SubText"), Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center });
        }
        Legend.Children.Add(new TextBlock
        {
            Text = Loc.T("Магазины, карго, вертолёт и ящики: Facepunch убрал из Rust+", "Shops, cargo, heli and crates: removed from Rust+ by Facepunch"),
            Style = (Style)FindResource("SubText"), Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = RustPlusService.RemovedByFacepunch,
        });

        _redraw.Tick += (_, _) => { _redraw.Stop(); Draw(); };
        Action onChange = () => Dispatcher.BeginInvoke(() => { if (!_redraw.IsEnabled) _redraw.Start(); });
        RustPlusService.Changed += onChange;
        Closed += (_, _) => { RustPlusService.Changed -= onChange; _open = null; };

        Viewport.MouseWheel += OnWheel;
        Viewport.MouseLeftButtonDown += OnDown;
        Viewport.MouseMove += OnMove;
        Viewport.MouseLeftButtonUp += (_, _) => { _dragFrom = null; Viewport.ReleaseMouseCapture(); };
        Loaded += (_, _) => Draw();
    }

    void Draw()
    {
        var map = RustPlusService.Map;
        if (map == null)
        {
            Status.Text = Loc.T("Карта появится после подключения к серверу.", "The map appears after connecting to a server.");
            return;
        }
        if (!ReferenceEquals(map, _shownMap))
        {
            _shownMap = map;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(map.Jpg);
            bmp.EndInit();
            bmp.Freeze();
            MapPicture.Source = bmp;
            Surface.Width = map.Width;
            Surface.Height = map.Height;
            DrawGrid(map);
        }
        DrawMarkers(map);
        var server = RustPlusService.Data.Servers.FirstOrDefault(s => s.Id == RustPlusService.ConnectedServer)?.Name;
        Status.Text = Loc.T($"{server} · обновлено {DateTime.Now:T} · колесо мыши — масштаб, перетаскивание — сдвиг, двойной клик — весь остров", $"{server} · updated {DateTime.Now:T} · mouse wheel zooms, drag to move, double-click shows the whole island");
    }

    double Unit(MapImage map) => map.Width / 150.0;

    void DrawGrid(MapImage map)
    {
        GridLayer.Children.Clear();
        if (map.WorldSize <= 0) return;
        const double cell = 146.3;
        int cells = (int)Math.Ceiling(map.WorldSize / cell);
        var line = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        var label = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
        double u = Unit(map);
        for (int i = 0; i <= cells; i++)
        {
            float w = (float)Math.Min(i * cell, map.WorldSize);
            var (x0, yTop) = RustPlusService.ToPixel(map, w, map.WorldSize);
            var (_, yBottom) = RustPlusService.ToPixel(map, w, 0);
            GridLayer.Children.Add(new Line { X1 = x0, X2 = x0, Y1 = yTop, Y2 = yBottom, Stroke = line, StrokeThickness = u * 0.06 });
            var (xLeft, y0) = RustPlusService.ToPixel(map, 0, map.WorldSize - w);
            var (xRight, _) = RustPlusService.ToPixel(map, map.WorldSize, map.WorldSize - w);
            GridLayer.Children.Add(new Line { X1 = xLeft, X2 = xRight, Y1 = y0, Y2 = y0, Stroke = line, StrokeThickness = u * 0.06 });
        }
        for (int col = 0; col < cells; col++)
            for (int row = 0; row < cells; row++)
            {
                float wx = (float)(col * cell + 2), wy = (float)(map.WorldSize - row * cell - 2);
                var (px, py) = RustPlusService.ToPixel(map, wx, wy);
                var text = new TextBlock { Text = RustPlusService.Grid(wx + 1, wy - 1), FontSize = u * 0.42, Foreground = label };
                Canvas.SetLeft(text, px + u * 0.1);
                Canvas.SetTop(text, py);
                GridLayer.Children.Add(text);
            }
    }

    void DrawMarkers(MapImage map)
    {
        MarkerLayer.Children.Clear();
        double u = Unit(map);
        Brush Of(string kind) => new SolidColorBrush(Kinds.First(k => k.Title == kind).Color);

        void Dot(float x, float y, Brush fill, double size, string? caption, string? tip)
        {
            var (px, py) = RustPlusService.ToPixel(map, x, y);
            var dot = new Ellipse { Width = size, Height = size, Fill = fill, Stroke = Brushes.White, StrokeThickness = u * 0.08, ToolTip = tip };
            Canvas.SetLeft(dot, px - size / 2);
            Canvas.SetTop(dot, py - size / 2);
            MarkerLayer.Children.Add(dot);
            if (caption == null) return;
            var text = new TextBlock
            {
                Text = caption, FontSize = u * 0.6, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0x05, 0x08, 0x12)), Padding = new Thickness(u * 0.15, 0, u * 0.15, 0), IsHitTestVisible = false,
            };
            Canvas.SetLeft(text, px + size / 2 + u * 0.15);
            Canvas.SetTop(text, py - u * 0.45);
            MarkerLayer.Children.Add(text);
        }

        foreach (var shop in RustPlusService.Shops)
        {
            var orders = shop.Orders.Where(o => o.Stock > 0).Take(8)
                .Select(o => Loc.T($"{RustItems.Name(o.ItemId)}{(o.Blueprint ? " (чертёж)" : "")} ×{o.Quantity} — {o.Cost} {RustItems.Name(o.CurrencyId)}", $"{RustItems.Name(o.ItemId)}{(o.Blueprint ? " (blueprint)" : "")} ×{o.Quantity} — {o.Cost} {RustItems.Name(o.CurrencyId)}")).ToList();
            var tip = $"{shop.Name} · {RustPlusService.Grid(shop.X, shop.Y)}\n" + (orders.Count > 0 ? string.Join("\n", orders) : Loc.T("пусто", "empty"));
            Dot(shop.X, shop.Y, Of(Loc.T("Магазин", "Shop")), u * 0.55, null, tip);
        }
        foreach (var p in RustPlusService.Points)
        {
            var kind = p.Type switch
            {
                AppMarkerType.CargoShip => Loc.T("Карго", "Cargo"), AppMarkerType.PatrolHelicopter => Loc.T("Вертолёт", "Helicopter"), AppMarkerType.Ch47 => Loc.T("Чинук", "Chinook"),
                AppMarkerType.Explosion => Loc.T("Обломки", "Debris"), AppMarkerType.Crate => Loc.T("Ящик", "Crate"), _ => null,
            };
            if (kind != null) Dot(p.X, p.Y, Of(kind), u * 0.9, kind, $"{kind} · {RustPlusService.Grid(p.X, p.Y)}");
        }
        foreach (var m in RustPlusService.Team)
        {
            var kind = !m.Alive ? Loc.T("Мёртв", "Dead") : m.Online ? Loc.T("Тиммейт в игре", "Teammate in game") : Loc.T("Не в сети", "Offline");
            Dot(m.X, m.Y, Of(kind), u * 0.85, m.Name, $"{m.Name} · {m.Status}");
        }
    }

    void OnWheel(object sender, MouseWheelEventArgs e)
    {
        var at = e.GetPosition(Viewport);
        double scale = Zoom.ScaleX;
        double next = Math.Clamp(scale * (e.Delta > 0 ? 1.25 : 0.8), 1, 10);
        double f = next / scale;
        Pan.X = at.X - f * (at.X - Pan.X);
        Pan.Y = at.Y - f * (at.Y - Pan.Y);
        Zoom.ScaleX = Zoom.ScaleY = next;
        if (next <= 1.001) Pan.X = Pan.Y = 0;
    }

    void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            Zoom.ScaleX = Zoom.ScaleY = 1;
            Pan.X = Pan.Y = 0;
            return;
        }
        _dragFrom = e.GetPosition(Viewport);
        _panAtDrag = new Point(Pan.X, Pan.Y);
        Viewport.CaptureMouse();
    }

    void OnMove(object sender, MouseEventArgs e)
    {
        if (_dragFrom is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var now = e.GetPosition(Viewport);
        Pan.X = _panAtDrag.X + now.X - from.X;
        Pan.Y = _panAtDrag.Y + now.Y - from.Y;
    }
}
