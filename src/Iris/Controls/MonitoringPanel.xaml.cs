using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Iris.Models;
using Iris.Services;

namespace Iris.Controls;

// The monitoring tiles, copied from Argus's dashboard and sized for the XENEON EDGE. Shows a status tile
// and Pairs columns of two metric tiles; the most important metrics come first so a narrow panel (the home
// page) keeps CPU, GPU and FPS.
public partial class MonitoringPanel : UserControl
{
    private const double GraphStroke = 3.2;

    // Same thresholds as Argus; temperature thresholds are settings.
    private const double CpuLoadWarning = 85;
    private const double CpuLoadCritical = 95;
    private const double MemoryWarning = 85;
    private const double MemoryCritical = 95;

    private static readonly int[] GraphSpans = { 30, 120, 300, 600 };
    private static readonly Brush PrimaryTextBrush = Frozen(Color.FromRgb(0xF8, 0xFA, 0xFC));
    private static readonly Brush MutedTextBrush = Frozen(Color.FromRgb(0x64, 0x74, 0x8B));

    private readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private TelemetryService? telemetry;
    private IrisSettings? settings;
    private Action? saveSettings;

    public static readonly DependencyProperty PairsProperty = DependencyProperty.Register(
        nameof(Pairs), typeof(int), typeof(MonitoringPanel), new PropertyMetadata(5, (d, _) => ((MonitoringPanel)d).LayoutTiles()));

    // Number of tile columns next to the status tile (each column holds two tiles).
    public int Pairs
    {
        get => (int)GetValue(PairsProperty);
        set => SetValue(PairsProperty, value);
    }

    // Raised when the graph span changes, so other panels can redraw with it.
    public event Action? GraphSpanChanged;

    public MonitoringPanel()
    {
        InitializeComponent();
        clockTimer.Tick += (_, _) => UpdateClock();
        Loaded += (_, _) => clockTimer.Start();
        Unloaded += (_, _) => clockTimer.Stop();
        UpdateClock();
        LayoutTiles();
    }

    public void Attach(TelemetryService source, IrisSettings irisSettings, Action save)
    {
        telemetry = source;
        settings = irisSettings;
        saveSettings = save;
        telemetry.Updated += Update;
        UpdateSpanText();
        UpdateAdminChip();
        if (telemetry.Latest is TelemetryFrame frame)
        {
            Update(frame);
        }
    }

    public void RefreshGraphs()
    {
        UpdateSpanText();
        RenderGraphs();
    }

    // --- LAYOUT ---

    private void LayoutTiles()
    {
        FrameworkElement[] byPriority =
        {
            CpuLoadTile, CpuTempTile,
            GpuLoadTile, GpuTempTile,
            FpsTile, MemoryTile,
            NetworkTile, FansTile,
            StorageTile, DevicesTile
        };

        int pairs = Math.Clamp(Pairs, 1, byPriority.Length / 2);
        TileGrid.RowDefinitions.Clear();
        TileGrid.ColumnDefinitions.Clear();
        TileGrid.RowDefinitions.Add(new RowDefinition());
        TileGrid.RowDefinitions.Add(new RowDefinition());
        TileGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
        for (int i = 0; i < pairs; i++)
        {
            TileGrid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        Place(StatusTile, 0, 0, rowSpan: 2);
        for (int i = 0; i < byPriority.Length; i++)
        {
            bool shown = i < pairs * 2;
            byPriority[i].Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            if (shown)
            {
                Place(byPriority[i], i % 2, 1 + (i / 2), rowSpan: 1);
            }
        }
    }

    private static void Place(UIElement element, int row, int column, int rowSpan)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetRowSpan(element, rowSpan);
    }

    // --- DATA ---

    private void Update(TelemetryFrame frame)
    {
        if (telemetry is null || settings is null)
        {
            return;
        }

        HardwareReading hardware = frame.Hardware;
        TelemetryHistory history = telemetry.History;

        CpuLoadText.Text = Format.Metric(hardware.CpuUsage, "%");

        CpuTempText.Text = Format.Metric(hardware.CpuTemperature, "°C");
        CpuPowerText.Text = Format.Power(hardware.CpuPower);
        CpuTempPeakText.Text = history.CpuTempPeak is double cpuPeak ? $"peak {cpuPeak:0}°C" : string.Empty;

        GpuLoadText.Text = hardware.GpuUsage.HasValue ? $"{hardware.GpuUsage.Value:0}%" : "--%";
        VramText.Text = hardware.VramUsedGb is double vramUsed && hardware.VramTotalGb is double vramTotal
            ? $"{vramUsed:0.0} / {vramTotal:0} GB"
            : string.Empty;

        GpuTempText.Text = Format.Metric(hardware.GpuTemperature, "°C");
        GpuPowerText.Text = Format.Power(hardware.GpuPower);
        GpuTempPeakText.Text = history.GpuTempPeak is double gpuPeak ? $"peak {gpuPeak:0}°C" : string.Empty;

        bool hasFps = hardware.Fps > 0;
        FpsText.Text = hasFps ? $"{hardware.Fps:0}" : "--";
        FpsText.Foreground = hasFps ? PrimaryTextBrush : MutedTextBrush;
        FpsStatusText.Text = hasFps ? hardware.FpsApplication ?? string.Empty : hardware.FpsAvailable ? "No game detected" : "FPS unavailable";
        FpsLowText.Text = hasFps && hardware.FpsOnePercentLow is double low ? $"1% low {low:0}" : string.Empty;

        MemoryText.Text = Format.Metric(hardware.MemoryUsagePercent, "%");
        MemoryDetailText.Text = hardware.MemoryTotalGb > 0 ? $"{hardware.MemoryUsedGb:0.0} / {hardware.MemoryTotalGb:0} GB" : string.Empty;

        NetDownRun.Text = Format.Rate(hardware.DownloadKilobytesPerSecond, "KB/s");
        NetUpRun.Text = Format.Rate(hardware.UploadKilobytesPerSecond, "KB/s");
        LinkSpeedText.Text = hardware.NetworkLinkSpeedText ?? string.Empty;

        IReadOnlyList<FanReading> fans = ApplyFanNames(hardware.Fans, settings);
        SetItems(FansList, fans);
        FanEmptyText.Visibility = fans.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        SetItems(DrivesList, frame.System.Drives);
        SetItems(DisksList, hardware.Disks);
        SetItems(DevicesList, frame.Devices);
        DevicesEmptyText.Visibility = frame.Devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UptimeRun.Text = frame.System.Uptime;

        RenderGraphs();
    }

    private void RenderGraphs()
    {
        if (telemetry is null || settings is null || !IsVisible)
        {
            return;
        }

        TelemetryHistory history = telemetry.History;
        var (cpuTempStroke, cpuTempFill) = Sparkline.ThresholdColors(Sparkline.RecentAverage(history.CpuTemp), settings.CpuTempWarning, settings.CpuTempCritical);
        var (gpuTempStroke, gpuTempFill) = Sparkline.ThresholdColors(Sparkline.RecentAverage(history.GpuTemp), settings.GpuTempWarning, settings.GpuTempCritical);
        var (cpuLoadStroke, cpuLoadFill) = Sparkline.ThresholdColors(Sparkline.RecentAverage(history.CpuLoad), CpuLoadWarning, CpuLoadCritical);
        var (memStroke, memFill) = Sparkline.ThresholdColors(Sparkline.RecentAverage(history.Memory), MemoryWarning, MemoryCritical);
        var (neutralStroke, neutralFill) = Sparkline.NeutralColors();

        List<double> cpuTemps = GraphWindow(history.CpuTemp);
        List<double> gpuTemps = GraphWindow(history.GpuTemp);
        List<double> fps = GraphWindow(history.Fps);
        var (cpuTempMin, cpuTempMax) = Sparkline.TemperatureRange(cpuTemps);
        var (gpuTempMin, gpuTempMax) = Sparkline.TemperatureRange(gpuTemps);
        double fpsMax = Math.Max(fps.DefaultIfEmpty(0).Max() * 1.15, 60);

        Sparkline.Render(CpuLoadGraph, GraphWindow(history.CpuLoad), 0, 100, cpuLoadStroke, cpuLoadFill, CpuLoadWarning, GraphStroke);
        Sparkline.Render(CpuTempGraph, cpuTemps, cpuTempMin, cpuTempMax, cpuTempStroke, cpuTempFill, settings.CpuTempWarning, GraphStroke);
        Sparkline.Render(GpuLoadGraph, GraphWindow(history.GpuLoad), 0, 100, neutralStroke, neutralFill, null, GraphStroke);
        Sparkline.Render(GpuTempGraph, gpuTemps, gpuTempMin, gpuTempMax, gpuTempStroke, gpuTempFill, settings.GpuTempWarning, GraphStroke);
        Sparkline.Render(FpsGraph, fps, 0, fpsMax, neutralStroke, neutralFill, null, GraphStroke);
        Sparkline.Render(MemoryGraph, GraphWindow(history.Memory), 0, 100, memStroke, memFill, MemoryWarning, GraphStroke);
        Sparkline.RenderDual(NetworkGraph, GraphWindow(history.Download), GraphWindow(history.Upload), GraphStroke);
    }

    private List<double> GraphWindow(IReadOnlyList<double> values) =>
        Sparkline.Window(values, settings?.GraphSpanSeconds ?? 120, TelemetryHistory.MaxPoints);

    private void GraphCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderGraphs();

    private void UpdateClock()
    {
        DateTime now = DateTime.Now;
        ClockText.Text = now.ToString("HH:mm", CultureInfo.CurrentCulture);
        DateText.Text = now.ToString("D", CultureInfo.CurrentCulture);
    }

    // Applies custom fan names, then lists motherboard fans before GPU fans, each sorted by name (as Argus).
    private static IReadOnlyList<FanReading> ApplyFanNames(IReadOnlyList<FanReading> fans, IrisSettings settings) =>
        fans
            .Select(fan => settings.FanNames.TryGetValue(fan.Id, out string? name) && !string.IsNullOrWhiteSpace(name)
                ? fan with { Name = name }
                : fan)
            .OrderBy(fan => fan.Id.StartsWith("/gpu", StringComparison.OrdinalIgnoreCase))
            .ThenBy(fan => fan.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    // --- TOUCH ---

    // Tapping a graph steps through 30 s → 2 → 5 → 10 min for every graph.
    private void GraphTile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (settings is null)
        {
            return;
        }

        int index = Array.IndexOf(GraphSpans, settings.GraphSpanSeconds);
        settings.GraphSpanSeconds = GraphSpans[(index + 1) % GraphSpans.Length];
        saveSettings?.Invoke();
        RefreshGraphs();
        GraphSpanChanged?.Invoke();
        e.Handled = true;
    }

    private void UpdateSpanText() =>
        SpanText.Text = $"GRAPHS · {Format.SpanLabel(settings?.GraphSpanSeconds ?? 120).ToUpperInvariant()}";

    // CPU temperature and motherboard fans need administrator rights and the PawnIO driver (see Argus).
    private void UpdateAdminChip()
    {
        if (!SystemCapabilities.IsElevated)
        {
            AdminChipText.Text = "TAP TO RUN AS ADMIN";
            AdminChip.Visibility = Visibility.Visible;
        }
        else if (!SystemCapabilities.IsPawnIoInstalled)
        {
            AdminChipText.Text = "INSTALL PAWNIO FOR CPU TEMP";
            AdminChip.Visibility = Visibility.Visible;
        }
        else
        {
            AdminChip.Visibility = Visibility.Collapsed;
        }
    }

    private void AdminChip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!SystemCapabilities.IsElevated && Application.Current is App app)
        {
            app.RestartAsAdministrator();
        }
        else if (!SystemCapabilities.IsPawnIoInstalled)
        {
            try
            {
                // Through Explorer so the browser doesn't inherit Iris's administrator rights.
                System.Diagnostics.Process.Start("explorer.exe", SystemCapabilities.PawnIoUrl);
            }
            catch (Exception)
            {
            }
        }
    }

    private static void SetItems<T>(ItemsControl list, IReadOnlyList<T> items)
    {
        if (list.ItemsSource is IReadOnlyList<T> current && current.SequenceEqual(items))
        {
            return;
        }

        list.ItemsSource = items;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
