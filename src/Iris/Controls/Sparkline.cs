using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Iris.Controls;

// Grafana-style graphs drawn on a Canvas, shared by the dashboard and the XENEON EDGE window.
// A graph's shapes are created the first time it is drawn and kept on the canvas (in Tag); later
// redraws only replace their points and colours.
internal static class Sparkline
{
    // Graphs average the visible span down to at most this many points so long spans stay smooth and cheap.
    public const int MaxPlotPoints = 120;

    private const double PaddingY = 2;

    public static readonly Color DownloadColor = Color.FromRgb(0x73, 0xBF, 0x69);
    public static readonly Color UploadColor = Color.FromRgb(0xB8, 0x77, 0xD9);

    private static readonly Brush WarningLineBrush = CreateFrozenBrush(Color.FromArgb(0x70, 0xFF, 0x98, 0x30));

    // The last spanSeconds points, averaged into at most MaxPlotPoints buckets.
    public static List<double> Window(IReadOnlyList<double> history, int spanSeconds, int maxHistoryPoints)
    {
        int span = Math.Clamp(spanSeconds, 30, maxHistoryPoints);
        int start = Math.Max(0, history.Count - span);
        int count = history.Count - start;
        if (count <= MaxPlotPoints)
        {
            var copy = new List<double>(count);
            for (int i = start; i < history.Count; i++)
            {
                copy.Add(history[i]);
            }

            return copy;
        }

        var points = new List<double>(MaxPlotPoints);
        for (int bucket = 0; bucket < MaxPlotPoints; bucket++)
        {
            int from = start + (int)((long)bucket * count / MaxPlotPoints);
            int to = start + (int)((long)(bucket + 1) * count / MaxPlotPoints);
            double sum = 0;
            for (int i = from; i < to; i++)
            {
                sum += history[i];
            }

            points.Add(sum / Math.Max(1, to - from));
        }

        return points;
    }

    // Average of the last five readings; colours follow this so a one-second spike doesn't flash a card amber.
    public static double RecentAverage(IReadOnlyList<double> history)
    {
        const int window = 5;
        if (history.Count == 0)
        {
            return 0;
        }

        int start = Math.Max(0, history.Count - window);
        double sum = 0;
        for (int i = start; i < history.Count; i++)
        {
            sum += history[i];
        }

        return sum / (history.Count - start);
    }

    public static (Color stroke, Color fill) ThresholdColors(double currentVal, double warningVal, double criticalVal)
    {
        if (currentVal >= criticalVal)
        {
            Color red = Color.FromRgb(0xF2, 0x49, 0x5C);
            return (red, Color.FromArgb(0x45, 0xF2, 0x49, 0x5C));
        }
        if (currentVal >= warningVal)
        {
            Color orange = Color.FromRgb(0xFF, 0x98, 0x30);
            return (orange, Color.FromArgb(0x45, 0xFF, 0x98, 0x30));
        }
        Color blue = Color.FromRgb(0x57, 0x94, 0xF2);
        return (blue, Color.FromArgb(0x35, 0x57, 0x94, 0xF2));
    }

    // Neutral blue for metrics that never change colour (GPU load, FPS).
    public static (Color stroke, Color fill) NeutralColors() =>
        ThresholdColors(0, double.PositiveInfinity, double.PositiveInfinity);

    // Temperatures rarely leave the 30–90°C band, so a fixed 0–100 scale flattens them. Follow the
    // observed values instead, but keep at least a 20°C span so sensor jitter doesn't fill the graph.
    public static (double min, double max) TemperatureRange(IReadOnlyList<double> history)
    {
        const double minimumSpan = 20;
        if (history.Count == 0)
        {
            return (20, 100);
        }

        double low = history.Min() - 5;
        double high = history.Max() + 5;
        if (high - low < minimumSpan)
        {
            double center = (low + high) / 2;
            low = center - (minimumSpan / 2);
            high = center + (minimumSpan / 2);
        }

        return (Math.Max(0, Math.Floor(low)), Math.Ceiling(high));
    }

    public static void Render(Canvas canvas, IReadOnlyList<double> history, double minVal, double maxVal, Color strokeColor, Color fillColor, double? warningThreshold = null, double strokeThickness = 1.8)
    {
        GraphShapes shapes = GetShapes(canvas, seriesCount: 1, strokeThickness);
        double width = canvas.ActualWidth;
        double height = canvas.ActualHeight;
        if (history.Count < 2 || width <= 0 || height <= 0)
        {
            shapes.WarningLine.Visibility = Visibility.Collapsed;
            shapes.Series[0].Hide();
            return;
        }

        double range = maxVal - minVal;
        if (range <= 0)
        {
            range = 1;
        }

        // Warning threshold line, only when it falls inside the visible range
        if (warningThreshold is double threshold && threshold > minVal && threshold < maxVal)
        {
            double warnY = height - PaddingY - ((threshold - minVal) / range * (height - (PaddingY * 2)));
            shapes.WarningLine.X1 = 0;
            shapes.WarningLine.X2 = width;
            shapes.WarningLine.Y1 = warnY;
            shapes.WarningLine.Y2 = warnY;
            shapes.WarningLine.Visibility = Visibility.Visible;
        }
        else
        {
            shapes.WarningLine.Visibility = Visibility.Collapsed;
        }

        shapes.Series[0].Update(history, width, height, value => (value - minVal) / range, strokeColor, fillColor);
    }

    // Download (solid) and upload (dashed) on one shared scale.
    public static void RenderDual(Canvas canvas, IReadOnlyList<double> download, IReadOnlyList<double> upload, double strokeThickness = 1.8)
    {
        GraphShapes shapes = GetShapes(canvas, seriesCount: 2, strokeThickness);
        double width = canvas.ActualWidth;
        double height = canvas.ActualHeight;
        if (Math.Max(download.Count, upload.Count) < 2 || width <= 0 || height <= 0)
        {
            shapes.Series[0].Hide();
            shapes.Series[1].Hide();
            return;
        }

        double max1 = download.Count > 0 ? download.Max() : 0;
        double max2 = upload.Count > 0 ? upload.Max() : 0;
        double peakObserved = Math.Max(max1, max2);
        // A 100 KB/s floor keeps idle background traffic from looking like activity.
        double maxVal = Math.Max(peakObserved * 1.25d, 100d);

        UpdateOrHide(shapes.Series[0], download, width, height, maxVal, DownloadColor, Color.FromArgb(0x30, DownloadColor.R, DownloadColor.G, DownloadColor.B));
        UpdateOrHide(shapes.Series[1], upload, width, height, maxVal, UploadColor, Color.FromArgb(0x20, UploadColor.R, UploadColor.G, UploadColor.B));
    }

    private static void UpdateOrHide(Series series, IReadOnlyList<double> history, double width, double height, double maxVal, Color strokeColor, Color fillColor)
    {
        if (history.Count < 2)
        {
            series.Hide();
            return;
        }

        series.Update(history, width, height, value => value / maxVal, strokeColor, fillColor);
    }

    private static GraphShapes GetShapes(Canvas canvas, int seriesCount, double strokeThickness)
    {
        if (canvas.Tag is GraphShapes existing)
        {
            return existing;
        }

        canvas.Children.Clear();
        var warningLine = new Line
        {
            Stroke = WarningLineBrush,
            StrokeThickness = Math.Max(0.8, strokeThickness * 0.45),
            StrokeDashArray = new DoubleCollection { 3, 2 },
            Visibility = Visibility.Collapsed
        };
        canvas.Children.Add(warningLine);

        var series = new Series[seriesCount];
        for (int i = 0; i < seriesCount; i++)
        {
            // The second series of the network graph (upload) is dashed.
            series[i] = new Series(canvas, dashed: i == 1, strokeThickness);
        }

        var shapes = new GraphShapes(warningLine, series);
        canvas.Tag = shapes;
        return shapes;
    }

    private sealed record GraphShapes(Line WarningLine, Series[] Series);

    // One line with a gradient area underneath.
    private sealed class Series
    {
        private readonly Polygon area;
        private readonly Polyline line;
        private readonly SolidColorBrush stroke = new();
        private readonly GradientStop fillTop = new(Colors.Transparent, 0.0);
        private readonly GradientStop fillBottom = new(Colors.Transparent, 1.0);

        public Series(Canvas canvas, bool dashed, double strokeThickness)
        {
            area = new Polygon
            {
                Fill = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops = new GradientStopCollection { fillTop, fillBottom }
                }
            };
            line = new Polyline
            {
                Stroke = stroke,
                StrokeThickness = strokeThickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeStartLineCap = PenLineCap.Round
            };
            if (dashed)
            {
                line.StrokeDashArray = new DoubleCollection { 3, 2 };
            }

            canvas.Children.Add(area);
            canvas.Children.Add(line);
        }

        public void Hide()
        {
            area.Visibility = Visibility.Collapsed;
            line.Visibility = Visibility.Collapsed;
        }

        // normalize maps a value to 0..1 of the graph height (clamped).
        public void Update(IReadOnlyList<double> history, double width, double height, Func<double, double> normalize, Color strokeColor, Color fillColor)
        {
            double usableHeight = height - (PaddingY * 2);
            double stepX = width / (history.Count - 1);
            var linePoints = new PointCollection(history.Count);
            var areaPoints = new PointCollection(history.Count + 2) { new Point(0, height) };
            for (int i = 0; i < history.Count; i++)
            {
                double y = height - PaddingY - (Math.Clamp(normalize(history[i]), 0, 1) * usableHeight);
                var point = new Point(i * stepX, y);
                linePoints.Add(point);
                areaPoints.Add(point);
            }

            areaPoints.Add(new Point(width, height));
            linePoints.Freeze();
            areaPoints.Freeze();

            line.Points = linePoints;
            area.Points = areaPoints;
            stroke.Color = strokeColor;
            fillTop.Color = fillColor;
            fillBottom.Color = Color.FromArgb(0, fillColor.R, fillColor.G, fillColor.B);
            area.Visibility = Visibility.Visible;
            line.Visibility = Visibility.Visible;
        }
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

// Text formatting shared by the dashboard and the XENEON EDGE window.
internal static class Format
{
    public static string Metric(double? value, string suffix) => value is null ? "--" : $"{value:0}{suffix}";

    public static string Power(double? watts) => watts is double value ? $"{value:0} W" : string.Empty;

    public static string Rate(double value, string unit)
    {
        if (value >= 1024 * 1024)
        {
            return $"{value / (1024d * 1024d):0.#} GB/s";
        }

        if (value >= 1024)
        {
            double mb = value / 1024d;
            return mb >= 100 ? $"{mb:0} MB/s" : $"{mb:0.#} MB/s";
        }

        // One decimal for small rates so light traffic doesn't read as "0 KB/s".
        return value < 10 ? $"{value:0.0} {unit}" : $"{value:0} {unit}";
    }

    public static string SpanLabel(int seconds) => seconds < 60
        ? string.Create(CultureInfo.InvariantCulture, $"{seconds} s")
        : string.Create(CultureInfo.InvariantCulture, $"{seconds / 60} min");
}
