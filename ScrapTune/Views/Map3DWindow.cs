using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Microsoft.Win32;
using ScrapTune.Core;
using AppMarkerType = RustPlusContracts.AppMarkerType;

namespace ScrapTune.Views;

/// <summary>
/// The island in 3D from Rust's own map file, coloured with the Rust+ map picture when connected.
/// Fly with WASD, Space/C for up/down, Shift to go faster, hold the right (or left) mouse button to look around.
/// </summary>
public sealed class Map3DWindow : Window
{
    static Map3DWindow? _open;
    const int GridSize = 321;

    readonly Viewport3D _view = new() { ClipToBounds = true };
    readonly PerspectiveCamera _camera = new() { FieldOfView = 70, NearPlaneDistance = 2, FarPlaneDistance = 20000, UpDirection = new Vector3D(0, 1, 0) };
    readonly ModelVisual3D _terrainVisual = new(), _markerVisual = new();
    readonly Canvas _labels = new() { IsHitTestVisible = false };
    readonly TextBlock _status = new() { Margin = new Thickness(0, 6, 0, 0) };
    readonly Slider _exaggeration = new() { Minimum = 1, Maximum = 4, Value = 1.5, Width = 140, VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.T("Высота рельефа", "Terrain height") };
    readonly HashSet<Key> _keys = new();
    readonly List<(Point3D At, string Text, Brush Brush)> _labelPoints = new();
    Terrain? _terrain;
    double _yaw = 45, _pitch = -25, _speed = 120;
    Point? _lookFrom;
    DateTime _lastFrame = DateTime.Now;

    public static void ShowSingle(string? file = null)
    {
        if (_open == null)
        {
            _open = new Map3DWindow();
            if (Application.Current.MainWindow is { IsVisible: true } main) _open.Owner = main;
            _open.Show();
        }
        else _open.Activate();
        _ = _open.LoadAsync(file);
    }

    Map3DWindow()
    {
        Title = Loc.T("3D-карта — ScrapTune", "3D map — ScrapTune");
        Width = 1100;
        Height = 760;
        Background = (Brush)FindResource("Bg");
        Foreground = (Brush)FindResource("Text");
        FontFamily = (FontFamily)FindResource("UiFont");
        SourceInitialized += (_, _) => Dialogs.DarkTitleBar(this);

        _view.Camera = _camera;
        _view.Children.Add(new ModelVisual3D
        {
            Content = new Model3DGroup
            {
                Children =
                {
                    new AmbientLight(Color.FromRgb(0x70, 0x70, 0x70)),
                    new DirectionalLight(Color.FromRgb(0xC8, 0xC8, 0xC0), new Vector3D(-0.4, -1, -0.3)),
                },
            },
        });
        _view.Children.Add(_terrainVisual);
        _view.Children.Add(_markerVisual);

        var current = new Button { Content = Loc.T("Карта текущего сервера", "Current server map"), Margin = new Thickness(0, 0, 8, 0) };
        current.Click += (_, _) => _ = LoadAsync(null);
        var pick = new Button { Content = Loc.T("Открыть файл карты…", "Open map file…"), Margin = new Thickness(0, 0, 16, 0) };
        pick.Click += (_, _) => PickFile();
        _exaggeration.ValueChanged += (_, _) => BuildTerrain();
        var bar = new StackPanel { Orientation = Orientation.Horizontal };
        bar.Children.Add(current);
        bar.Children.Add(pick);
        bar.Children.Add(new TextBlock { Text = Loc.T("Высота рельефа", "Terrain height"), Style = (Style)FindResource("SubText"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        bar.Children.Add(_exaggeration);
        var top = new Border
        {
            Background = (Brush)FindResource("Panel"), BorderBrush = (Brush)FindResource("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 10, 16, 10),
            Child = new StackPanel
            {
                Children =
                {
                    bar, _status,
                    new TextBlock { Style = (Style)FindResource("SubText"), Margin = new Thickness(0, 4, 0, 0),
                        Text = Loc.T("Полёт: W A S D, вверх — Пробел, вниз — C, быстрее — Shift. Обзор: зажмите правую или левую кнопку мыши и двигайте. Колесо — скорость.", "Fly: W A S D, up is Space, down is C, faster is Shift. Look around: hold the right or left mouse button and move. Wheel changes speed.") },
                },
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        var stage = new Grid { Background = new SolidColorBrush(Color.FromRgb(0x0B, 0x22, 0x35)), Focusable = true };
        stage.Children.Add(_view);
        stage.Children.Add(_labels);
        Content = new DockPanel { Children = { top, stage } };

        stage.MouseDown += (_, e) => { stage.Focus(); _lookFrom = e.GetPosition(stage); stage.CaptureMouse(); };
        stage.MouseUp += (_, _) => { _lookFrom = null; stage.ReleaseMouseCapture(); };
        stage.MouseMove += (_, e) =>
        {
            if (_lookFrom is not { } from) return;
            var now = e.GetPosition(stage);
            _yaw += (now.X - from.X) * 0.25;
            _pitch = Math.Clamp(_pitch - (now.Y - from.Y) * 0.25, -89, 89);
            _lookFrom = now;
        };
        stage.MouseWheel += (_, e) => _speed = Math.Clamp(_speed * (e.Delta > 0 ? 1.25 : 0.8), 10, 2000);
        PreviewKeyDown += (_, e) => { _keys.Add(e.Key == Key.System ? e.SystemKey : e.Key); e.Handled = e.Key is Key.Space; };
        PreviewKeyUp += (_, e) => _keys.Remove(e.Key == Key.System ? e.SystemKey : e.Key);
        Deactivated += (_, _) => _keys.Clear();

        CompositionTarget.Rendering += OnFrame;
        Action onChange = () => Dispatcher.BeginInvoke(BuildMarkers);
        RustPlusService.Changed += onChange;
        Closed += (_, _) => { CompositionTarget.Rendering -= OnFrame; RustPlusService.Changed -= onChange; _open = null; };
    }

    void PickFile()
    {
        var dialog = new OpenFileDialog { Filter = Loc.T("Карта Rust (*.map)|*.map", "Rust map (*.map)|*.map"), InitialDirectory = RustMapFile.MapsFolder ?? "" };
        if (dialog.ShowDialog(this) == true) _ = LoadAsync(dialog.FileName);
    }

    async Task LoadAsync(string? file)
    {
        try
        {
            if (file == null)
            {
                int size = RustPlusService.Map?.WorldSize ?? 0;
                if (size <= 0)
                {
                    _status.Text = Loc.T("Нет подключения к серверу через Rust+. Нажмите «Открыть файл карты…» и выберите карту из папки Rust\\maps.", "Not connected to a server through Rust+. Press “Open map file…” and pick a map from the Rust\\maps folder.");
                    return;
                }
                _status.Text = Loc.T("Ищем файл карты…", "Looking for the map file…");
                var found = await Task.Run(() => RustMapFile.FindFor(size, RustPlusService.WipeUtc));
                if (found == null)
                {
                    _status.Text = Loc.T($"Файл карты размером {size} не найден. Rust сохраняет его, когда вы заходите на сервер: зайдите на этот сервер после вайпа и откройте 3D-карту снова.", $"No map file of size {size} was found. Rust saves it when you join a server: join this server after the wipe and open the 3D map again.");
                    return;
                }
                file = found.FullName;
            }
            _status.Text = Loc.T("Читаем рельеф…", "Reading terrain…");
            var path = file;
            _terrain = await Task.Run(() => RustMapFile.Load(path, GridSize));
            BuildTerrain();
            BuildMarkers();
            var s = _terrain.WorldSize;
            _camera.Position = new Point3D(-s * 0.45, 600, s * 0.45);
            _yaw = 45;
            _pitch = -25;
            bool textured = RustPlusService.Map is { } m && m.WorldSize == s;
            _status.Text = Loc.T($"{Path.GetFileName(file)} · {s}×{s} м", $"{Path.GetFileName(file)} · {s}×{s} m") + (textured ? Loc.T(" · текстура с карты Rust+", " · texture from the Rust+ map") : Loc.T(" · цвета по высоте (текстура появится при подключении к серверу через Rust+)", " · colors by height (the texture appears when connected to the server through Rust+)"));
        }
        catch (Exception e)
        {
            Log.Error("3d map", e);
            _status.Text = Loc.T("Не удалось прочитать файл карты: ", "Could not read the map file: ") + e.Message;
        }
    }

    // ---- scene --------------------------------------------------------------------------------------

    /// <summary>Rust+ coordinates (0…size, Y to the north) to the scene: X east, Y up, Z south.</summary>
    Point3D World(double x, double y, double height) => new(x - _terrain!.WorldSize / 2.0, height * _exaggeration.Value, _terrain.WorldSize / 2.0 - y);

    double GroundAt(float x, float y)
    {
        var t = _terrain!;
        int c = Math.Clamp((int)Math.Round(x / t.WorldSize * (t.N - 1)), 0, t.N - 1), r = Math.Clamp((int)Math.Round(y / t.WorldSize * (t.N - 1)), 0, t.N - 1);
        return Math.Max(0, t.At(r, c));
    }

    void BuildTerrain()
    {
        if (_terrain is not { } t) return;
        int n = t.N;
        double size = t.WorldSize;
        var mesh = new MeshGeometry3D();
        var positions = new Point3DCollection(n * n);
        var uv = new PointCollection(n * n);
        var map = RustPlusService.Map is { } m && m.WorldSize == t.WorldSize ? m : null;
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                double x = c * size / (n - 1), y = r * size / (n - 1);
                positions.Add(World(x, y, t.At(r, c)));
                if (map != null)
                {
                    var (px, py) = RustPlusService.ToPixel(map, (float)x, (float)y);
                    uv.Add(new Point(px / map.Width, py / map.Height));
                }
                else uv.Add(new Point(c / (double)(n - 1), 1 - r / (double)(n - 1)));
            }
        var indices = new Int32Collection((n - 1) * (n - 1) * 6);
        for (int r = 0; r < n - 1; r++)
            for (int c = 0; c < n - 1; c++)
            {
                int a = r * n + c, b = a + 1, d = a + n, e = d + 1;
                indices.Add(a); indices.Add(d); indices.Add(b);
                indices.Add(b); indices.Add(d); indices.Add(e);
            }
        mesh.Positions = positions;
        mesh.TextureCoordinates = uv;
        mesh.TriangleIndices = indices;
        mesh.Freeze();

        Brush texture = map != null ? new ImageBrush(Picture(map.Jpg)) : new ImageBrush(HeightColours(t));
        texture.Freeze();
        var material = new DiffuseMaterial(texture);
        var group = new Model3DGroup();
        group.Children.Add(new GeometryModel3D(mesh, material) { BackMaterial = material });

        // Sea level.
        var water = new MeshGeometry3D();
        double w = size * 1.5;
        foreach (var p in new[] { new Point3D(-w, 0.5, -w), new Point3D(w, 0.5, -w), new Point3D(w, 0.5, w), new Point3D(-w, 0.5, w) }) water.Positions.Add(p);
        foreach (var i in new[] { 0, 2, 1, 0, 3, 2 }) water.TriangleIndices.Add(i);
        var sea = new DiffuseMaterial(new SolidColorBrush(Color.FromArgb(0x8C, 0x14, 0x4E, 0x78)));
        group.Children.Add(new GeometryModel3D(water, sea) { BackMaterial = sea });
        _terrainVisual.Content = group;
        BuildMarkers();
    }

    static BitmapImage Picture(byte[] jpg)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(jpg);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Without Rust+: sand, grass, rock and snow by height, sea floor in blue.</summary>
    static BitmapSource HeightColours(Terrain t)
    {
        int n = t.N;
        var pixels = new byte[n * n * 4];
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                float h = t.At(r, c);
                (byte R, byte G, byte B) col = h < 0 ? ((byte)20, (byte)60, (byte)Math.Clamp(150 + h, 60, 150))
                    : h < 4 ? ((byte)200, (byte)185, (byte)130)
                    : h < 60 ? ((byte)(70 + h), (byte)(120 + h * 0.5), (byte)50)
                    : h < 110 ? ((byte)125, (byte)120, (byte)105)
                    : ((byte)235, (byte)235, (byte)240);
                int i = ((n - 1 - r) * n + c) * 4;
                pixels[i] = col.B; pixels[i + 1] = col.G; pixels[i + 2] = col.R; pixels[i + 3] = 255;
            }
        var bmp = BitmapSource.Create(n, n, 96, 96, PixelFormats.Bgra32, null, pixels, n * 4);
        bmp.Freeze();
        return bmp;
    }

    void BuildMarkers()
    {
        _labelPoints.Clear();
        if (_terrain == null) { _markerVisual.Content = null; return; }
        var group = new Model3DGroup();
        void Pin(float x, float y, Color colour, string text, double height)
        {
            double ground = GroundAt(x, y);
            var bottom = World(x, y, ground);
            var top = new Point3D(bottom.X, bottom.Y + height, bottom.Z);
            group.Children.Add(Box(bottom, top, 6, colour));
            _labelPoints.Add((top, text, new SolidColorBrush(colour)));
        }
        bool sameMap = RustPlusService.Map?.WorldSize == _terrain.WorldSize;
        if (sameMap)
        {
            foreach (var m in RustPlusService.Team)
                Pin(m.X, m.Y, !m.Alive ? Color.FromRgb(0xF8, 0x71, 0x71) : m.Online ? Color.FromRgb(0x4A, 0xDE, 0x80) : Color.FromRgb(0x87, 0x96, 0xB5), m.Name, 60);
            foreach (var p in RustPlusService.Points)
            {
                var (text, colour, h) = p.Type switch
                {
                    AppMarkerType.CargoShip => (Loc.T("Карго", "Cargo"), Color.FromRgb(0xF5, 0x9E, 0x0B), 50.0),
                    AppMarkerType.PatrolHelicopter => (Loc.T("Вертолёт", "Helicopter"), Color.FromRgb(0xEF, 0x44, 0x44), 120.0),
                    AppMarkerType.Ch47 => (Loc.T("Чинук", "Chinook"), Color.FromRgb(0xA7, 0x8B, 0xFA), 120.0),
                    AppMarkerType.Explosion => (Loc.T("Обломки", "Debris"), Color.FromRgb(0xFB, 0x92, 0x3C), 40.0),
                    AppMarkerType.Crate => (Loc.T("Ящик", "Crate"), Color.FromRgb(0xFD, 0xE0, 0x47), 30.0),
                    _ => ("", Colors.Transparent, 0.0),
                };
                if (text.Length > 0) Pin(p.X, p.Y, colour, text, h);
            }
        }
        _markerVisual.Content = group;
    }

    static GeometryModel3D Box(Point3D bottom, Point3D top, double half, Color colour)
    {
        var mesh = new MeshGeometry3D();
        double[] xs = { -half, half }, zs = { -half, half };
        foreach (var y in new[] { bottom.Y, top.Y })
            foreach (var x in xs)
                foreach (var z in zs)
                    mesh.Positions.Add(new Point3D(bottom.X + x, y, bottom.Z + z));
        int[] faces = { 0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3 };
        foreach (var i in faces) mesh.TriangleIndices.Add(i);
        var material = new EmissiveMaterial(new SolidColorBrush(colour));
        return new GeometryModel3D(mesh, new DiffuseMaterial(new SolidColorBrush(colour))) { BackMaterial = material };
    }

    // ---- flying -------------------------------------------------------------------------------------

    void OnFrame(object? sender, EventArgs e)
    {
        var now = DateTime.Now;
        double dt = Math.Min(0.1, (now - _lastFrame).TotalSeconds);
        _lastFrame = now;
        double yaw = _yaw * Math.PI / 180, pitch = _pitch * Math.PI / 180;
        var look = new Vector3D(Math.Cos(pitch) * Math.Sin(yaw), Math.Sin(pitch), -Math.Cos(pitch) * Math.Cos(yaw));
        var forward = new Vector3D(Math.Sin(yaw), 0, -Math.Cos(yaw));
        var right = new Vector3D(Math.Cos(yaw), 0, Math.Sin(yaw));
        var move = new Vector3D();
        if (_keys.Contains(Key.W) || _keys.Contains(Key.Up)) move += look;
        if (_keys.Contains(Key.S) || _keys.Contains(Key.Down)) move -= look;
        if (_keys.Contains(Key.D) || _keys.Contains(Key.Right)) move += right;
        if (_keys.Contains(Key.A) || _keys.Contains(Key.Left)) move -= right;
        if (_keys.Contains(Key.Space) || _keys.Contains(Key.E)) move += new Vector3D(0, 1, 0);
        if (_keys.Contains(Key.C) || _keys.Contains(Key.Q)) move -= new Vector3D(0, 1, 0);
        if (move.Length > 0)
        {
            move.Normalize();
            double boost = _keys.Contains(Key.LeftShift) || _keys.Contains(Key.RightShift) ? 4 : 1;
            _camera.Position += move * _speed * boost * dt;
        }
        _ = forward;
        _camera.LookDirection = look;
        DrawLabels(look);
    }

    /// <summary>Names above the pins, projected onto the screen by hand (WPF 3D has no text).</summary>
    void DrawLabels(Vector3D look)
    {
        _labels.Children.Clear();
        double w = _view.ActualWidth, h = _view.ActualHeight;
        if (w <= 0 || _labelPoints.Count == 0) return;
        var f = look; f.Normalize();
        var r = Vector3D.CrossProduct(f, new Vector3D(0, 1, 0)); r.Normalize();
        var u = Vector3D.CrossProduct(r, f);
        double scale = w / 2 / Math.Tan(_camera.FieldOfView * Math.PI / 360);
        foreach (var (at, text, brush) in _labelPoints)
        {
            var d = at - _camera.Position;
            double z = Vector3D.DotProduct(d, f);
            if (z < 5) continue;
            double sx = w / 2 + Vector3D.DotProduct(d, r) / z * scale, sy = h / 2 - Vector3D.DotProduct(d, u) / z * scale;
            if (sx < -100 || sx > w + 100 || sy < -30 || sy > h + 30) continue;
            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x05, 0x08, 0x12)), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1),
                Child = new TextBlock { Text = text, Foreground = brush, FontSize = 12, FontWeight = FontWeights.SemiBold },
            };
            Canvas.SetLeft(label, sx + 4);
            Canvas.SetTop(label, sy - 18);
            _labels.Children.Add(label);
        }
    }
}
