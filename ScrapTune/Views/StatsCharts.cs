using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using ScrapTune.Core;

namespace ScrapTune.Views;

/// <summary>Small drawings for the statistics page: tiles, gauges, the play-style radar, the activity calendar and day bars.</summary>
public static class StatsCharts
{
    static readonly CultureInfo Ru = CultureInfo.GetCultureInfo(Loc.En ? "en-US" : "ru-RU");
    static readonly Color Amber = Color.FromRgb(0xF5, 0x9E, 0x0B);

    static Brush B(string key) => (Brush)Application.Current.Resources[key];
    static Style S(string key) => (Style)Application.Current.Resources[key];
    static Brush Solid(Color c, double opacity = 1) => new SolidColorBrush(c) { Opacity = opacity };

    /// <summary>Level 0 weak (red), 1 normal (amber), 2 good (green), 3 suspiciously high (red).</summary>
    static Brush LevelBrush(int level) => level switch { 1 => Solid(Amber), 2 => B("Good"), _ => B("Bad") };

    public static Border Tile(string value, string title, Brush? valueBrush = null, object? tip = null, Brush? background = null, UIElement? extra = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = value, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = valueBrush ?? B("Text"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        text.Children.Add(new TextBlock { Text = title, Style = S("SubText"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        var content = new DockPanel();
        if (extra != null)
        {
            DockPanel.SetDock(extra, Dock.Right);
            content.Children.Add(extra);
        }
        content.Children.Add(text);
        return new Border
        {
            Background = background ?? B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 8, 8), Child = content, ToolTip = tip, MinHeight = 58,
        };
    }

    public static TextBlock SectionTitle(string text) =>
        new() { Text = text, Style = S("H2"), Margin = new Thickness(2, 10, 0, 10) };

    // ---- gauge ------------------------------------------------------------------------------------

    public static FrameworkElement Gauge(GaugeValue g)
    {
        const double w = 190, h = 112, cx = 95, cy = 98, r = 66, thickness = 11;
        var canvas = new Canvas { Width = w, Height = h };
        canvas.Children.Add(Arc(cx, cy, r, 1, B("Track"), thickness));
        double part = g.Max > 0 ? Math.Clamp(g.Value / g.Max, 0, 1) : 0;
        if (part > 0.01) canvas.Children.Add(Arc(cx, cy, r, part, LevelBrush(g.Level), thickness));
        var value = new TextBlock { Text = g.Text, FontSize = 22, FontWeight = FontWeights.SemiBold, Width = w, TextAlignment = TextAlignment.Center };
        Canvas.SetTop(value, cy - 34);
        canvas.Children.Add(value);

        var panel = new StackPanel { ToolTip = g.Detail };
        panel.Children.Add(new TextBlock { Text = g.Title, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 0, 0, 6) });
        // The card can be narrower than the drawing; shrink the dial rather than clip it.
        panel.Children.Add(new Viewbox { Child = canvas, StretchDirection = StretchDirection.DownOnly, MaxWidth = w });
        panel.Children.Add(new TextBlock { Text = g.Verdict, Foreground = LevelBrush(g.Level), FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
        return panel;
    }

    /// <summary>The upper half-circle from the left end, filled up to <paramref name="part"/> of the way.</summary>
    static Path Arc(double cx, double cy, double r, double part, Brush stroke, double thickness)
    {
        double angle = Math.PI * (1 - part);
        var figure = new PathFigure { StartPoint = new Point(cx - r, cy), IsClosed = false };
        figure.Segments.Add(new ArcSegment(new Point(cx + r * Math.Cos(angle), cy - r * Math.Sin(angle)), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        return new Path
        {
            Data = new PathGeometry(new[] { figure }), Stroke = stroke, StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
        };
    }

    // ---- play-style radar -----------------------------------------------------------------------

    public static FrameworkElement Radar(List<RadarAxis> axes)
    {
        const double w = 300, h = 236, cx = 150, cy = 118, r = 76;
        var canvas = new Canvas { Width = w, Height = h };
        Point At(int i, double k) { double a = -Math.PI / 2 + i * 2 * Math.PI / axes.Count; return new Point(cx + r * k * Math.Cos(a), cy + r * k * Math.Sin(a)); }

        foreach (var ring in new[] { 0.34, 0.67, 1.0 })
            canvas.Children.Add(new Polygon { Points = new PointCollection(Enumerable.Range(0, axes.Count).Select(i => At(i, ring))), Stroke = B("Line"), StrokeThickness = 1 });
        for (int i = 0; i < axes.Count; i++)
        {
            var p = At(i, 1);
            canvas.Children.Add(new Line { X1 = cx, Y1 = cy, X2 = p.X, Y2 = p.Y, Stroke = B("Line"), StrokeThickness = 1 });
        }

        // A tiny floor keeps the shape visible when every score is near zero.
        var shape = Enumerable.Range(0, axes.Count).Select(i => At(i, Math.Max(0.06, axes[i].Score))).ToList();
        canvas.Children.Add(new Polygon { Points = new PointCollection(shape), Fill = B("AccentSoft"), Stroke = B("Accent"), StrokeThickness = 2 });
        for (int i = 0; i < axes.Count; i++)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Fill = B("Accent"), ToolTip = Loc.T($"{axes[i].Title}: {axes[i].Score * 100:0} из 100 · {axes[i].Detail}", $"{axes[i].Title}: {axes[i].Score * 100:0} of 100 · {axes[i].Detail}") };
            Canvas.SetLeft(dot, shape[i].X - 3.5);
            Canvas.SetTop(dot, shape[i].Y - 3.5);
            canvas.Children.Add(dot);

            var at = At(i, 1.2);
            var label = new TextBlock { Text = axes[i].Title, Style = S("SubText"), Width = 90, ToolTip = axes[i].Detail };
            double cos = Math.Cos(-Math.PI / 2 + i * 2 * Math.PI / axes.Count);
            label.TextAlignment = cos > 0.3 ? TextAlignment.Left : cos < -0.3 ? TextAlignment.Right : TextAlignment.Center;
            Canvas.SetLeft(label, cos > 0.3 ? at.X : cos < -0.3 ? at.X - 90 : at.X - 45);
            Canvas.SetTop(label, at.Y - 8);
            canvas.Children.Add(label);
        }
        return canvas;
    }

    // ---- hits figure ----------------------------------------------------------------------------

    /// <summary>A simple figure: the head glows by the share of hits that were headshots, the body by the rest.</summary>
    public static FrameworkElement HitFigure(double headShare, double shots)
    {
        var canvas = new Canvas { Width = 150, Height = 196 };
        Brush head = Solid(((SolidColorBrush)B("Accent")).Color, 0.25 + 0.75 * Math.Clamp(headShare / 0.5, 0, 1));
        Brush body = Solid(((SolidColorBrush)B("Sub")).Color, 0.45);
        void Add(Shape s, double x, double y) { Canvas.SetLeft(s, x); Canvas.SetTop(s, y); canvas.Children.Add(s); }
        Rectangle Part(double w, double h, Brush fill, double radius) => new() { Width = w, Height = h, Fill = fill, RadiusX = radius, RadiusY = radius };

        Add(new Ellipse { Width = 30, Height = 32, Fill = head }, 31, 0);
        Add(Part(12, 8, body, 3), 40, 31);        // neck
        Add(Part(44, 62, body, 12), 24, 38);      // torso
        Add(Part(12, 62, body, 6), 9, 40);        // arms
        Add(Part(12, 62, body, 6), 71, 40);
        Add(Part(18, 78, body, 8), 26, 102);      // legs
        Add(Part(18, 78, body, 8), 48, 102);

        var headText = new TextBlock { Text = Loc.T($"голова {headShare:P0}", $"head {headShare:P0}"), Foreground = B("Accent"), FontSize = 12, FontWeight = FontWeights.SemiBold };
        Canvas.SetLeft(headText, 92);
        Canvas.SetTop(headText, 8);
        canvas.Children.Add(headText);
        var bodyText = new TextBlock { Text = Loc.T($"тело {1 - headShare:P0}", $"body {1 - headShare:P0}"), Style = S("SubText") };
        Canvas.SetLeft(bodyText, 92);
        Canvas.SetTop(bodyText, 62);
        canvas.Children.Add(bodyText);

        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, ToolTip = Loc.T("Куда приходятся попадания по игрокам. Steam считает только попадания в голову, остальное — тело. Выстрелы — пули, без стрел и дроби.", "Where player hits land. Steam only counts headshots; the rest is body. Shots are bullets, without arrows and shotgun shells.") };
        panel.Children.Add(canvas);
        panel.Children.Add(new TextBlock { Text = Loc.T($"Выстрелов: {shots.ToString("N0", Ru)}", $"Shots: {shots.ToString("N0", Ru)}"), TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 0) });
        return panel;
    }

    // ---- resources ------------------------------------------------------------------------------

    public static Border Resource(ResourceValue r)
    {
        var bar = new Grid { Height = 12, Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < 3; i++) bar.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < 3; i++)
        {
            double from = i / 3.0, to = (i + 1) / 3.0;
            var track = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B("Track"), Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(track, i);
            bar.Children.Add(track);
            // The segment the player's rate falls into is lit: low is red, typical amber, high green.
            if (r.Position >= from && (r.Position < to || i == 2))
                track.Background = i == 0 ? B("Bad") : i == 1 ? Solid(Amber) : B("Good");
        }
        var marker = new Border { Width = 3, Height = 12, CornerRadius = new CornerRadius(1.5), Background = B("Text"), HorizontalAlignment = HorizontalAlignment.Left };
        var markerHost = new Grid();
        markerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, r.Position), GridUnitType.Star) });
        markerHost.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - r.Position), GridUnitType.Star) });
        Grid.SetColumn(marker, 1);
        markerHost.Children.Add(marker);
        Grid.SetColumnSpan(markerHost, 3);
        bar.Children.Add(markerHost);

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = r.Amount.ToString("N0", Ru), FontSize = 17, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = r.Title, Style = S("SubText") });
        panel.Children.Add(bar);
        return new Border
        {
            Background = B("Panel"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 8, 8), Child = panel,
            ToolTip = Loc.T($"{r.PerHour.ToString("N0", Ru)} в час игры. Полоса: мало — обычно — много.", $"{r.PerHour.ToString("N0", Ru)} per hour of play. Bar: low — typical — high."),
        };
    }

    // ---- activity calendar ----------------------------------------------------------------------

    /// <summary>The last 53 weeks, one small square per day, brighter for more hours in Rust.</summary>
    public static FrameworkElement Heatmap(Dictionary<DateTime, double> hoursByDay)
    {
        const int weeks = 53;
        const double cell = 12, gap = 3, left = 26, top = 18;
        var canvas = new Canvas { Width = left + weeks * (cell + gap), Height = top + 7 * (cell + gap) };
        var today = DateTime.Today;
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var start = monday.AddDays(-7 * (weeks - 1));
        var good = ((SolidColorBrush)B("Good")).Color;

        string[] dayNames = { Loc.T("Пн", "Mon"), Loc.T("Вт", "Tue"), Loc.T("Ср", "Wed"), Loc.T("Чт", "Thu"), Loc.T("Пт", "Fri"), Loc.T("Сб", "Sat"), Loc.T("Вс", "Sun") };
        for (int d = 0; d < 7; d++)
        {
            var name = new TextBlock { Text = dayNames[d], Style = S("SubText"), FontSize = 10 };
            Canvas.SetTop(name, top + d * (cell + gap) - 1);
            canvas.Children.Add(name);
        }
        int lastMonth = -1;
        for (int w = 0; w < weeks; w++)
        {
            var weekStart = start.AddDays(7 * w);
            if (weekStart.Month != lastMonth && weekStart.Day <= 7)
            {
                lastMonth = weekStart.Month;
                var month = new TextBlock { Text = Ru.DateTimeFormat.GetAbbreviatedMonthName(weekStart.Month).TrimEnd('.'), Style = S("SubText"), FontSize = 10 };
                Canvas.SetLeft(month, left + w * (cell + gap));
                canvas.Children.Add(month);
            }
            for (int d = 0; d < 7; d++)
            {
                var day = weekStart.AddDays(d);
                if (day > today) continue;
                double hours = hoursByDay.GetValueOrDefault(day);
                double level = hours <= 0 ? 0 : hours < 1 ? 0.3 : hours < 3 ? 0.5 : hours < 6 ? 0.75 : 1;
                var square = new Rectangle
                {
                    Width = cell, Height = cell, RadiusX = 3, RadiusY = 3,
                    Fill = level == 0 ? B("CardHover") : Solid(good, level),
                    ToolTip = Loc.T($"{day.ToString("d MMMM", Ru)} — {(hours > 0 ? PlayerAnalysis.FormatHours(TimeSpan.FromHours(hours)) : "не играл")}", $"{day.ToString("MMMM d", Ru)} — {(hours > 0 ? PlayerAnalysis.FormatHours(TimeSpan.FromHours(hours)) : "did not play")}"),
                };
                Canvas.SetLeft(square, left + w * (cell + gap));
                Canvas.SetTop(square, top + d * (cell + gap));
                canvas.Children.Add(square);
            }
        }
        return canvas;
    }

    // ---- sessions per day -----------------------------------------------------------------------

    /// <summary>One bar per day for the last <paramref name="days"/> days: time on the server that day.</summary>
    public static FrameworkElement DayBars(IEnumerable<PlaySession> sessions, int days)
    {
        var today = DateTime.Today;
        var perDay = new double[days];
        foreach (var s in sessions)
        {
            var start = s.StartUtc.ToLocalTime();
            var end = start + s.Length;
            for (var t = start; t < end;)
            {
                var next = t.Date.AddDays(1);
                var until = next < end ? next : end;
                int index = days - 1 - (today - t.Date).Days;
                if (index >= 0 && index < days) perDay[index] += (until - t).TotalHours;
                t = until;
            }
        }

        const double height = 96, axis = 46;
        double max = Math.Max(perDay.Max(), 0.25);
        var grid = new Grid { Height = height + 20 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(axis) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var labels = new Canvas { Height = height };
        for (int i = 0; i <= 3; i++)
        {
            var t = TimeSpan.FromHours(max * (3 - i) / 3);
            var label = new TextBlock { Text = $"{(int)t.TotalHours}:{t.Minutes:00}", Style = S("SubText"), FontSize = 10 };
            Canvas.SetTop(label, i * (height - 12) / 3);
            labels.Children.Add(label);
        }
        grid.Children.Add(labels);

        var bars = new Grid { Height = height, VerticalAlignment = VerticalAlignment.Top, Background = B("Panel") };
        for (int i = 0; i < days; i++) bars.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < days; i++)
        {
            if (perDay[i] <= 0) continue;
            var day = today.AddDays(i - (days - 1));
            var bar = new Border
            {
                Background = B("Accent"), CornerRadius = new CornerRadius(3, 3, 0, 0), VerticalAlignment = VerticalAlignment.Bottom,
                Height = Math.Max(3, height * perDay[i] / max), Margin = new Thickness(days > 10 ? 2 : 8, 0, days > 10 ? 2 : 8, 0),
                ToolTip = $"{day.ToString(Loc.T("d MMMM", "MMMM d"), Ru)} — {PlayerAnalysis.FormatHours(TimeSpan.FromHours(perDay[i]))}",
            };
            Grid.SetColumn(bar, i);
            bars.Children.Add(bar);
        }
        var area = new StackPanel();
        area.Children.Add(new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = bars });
        var ends = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        var last = new TextBlock { Text = Loc.T("сегодня", "today"), Style = S("SubText"), FontSize = 10 };
        DockPanel.SetDock(last, Dock.Right);
        ends.Children.Add(last);
        ends.Children.Add(new TextBlock { Text = Loc.T($"{days} дн. назад", $"{days} days ago"), Style = S("SubText"), FontSize = 10 });
        area.Children.Add(ends);
        Grid.SetColumn(area, 1);
        grid.Children.Add(area);
        return grid;
    }
}
