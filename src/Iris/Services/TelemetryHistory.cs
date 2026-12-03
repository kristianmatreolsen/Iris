using Iris.Models;

namespace Iris.Services;

// One refresh's worth of readings, shared by every view (dashboard, tray tooltip, XENEON EDGE window).
public sealed record TelemetryFrame(
    HardwareReading Hardware,
    IReadOnlyList<DeviceBattery> Devices,
    SystemInfo System);

// Per-second history of the graphed metrics and the session peaks. Owned by MainWindow (which runs the
// refresh timer) and read by every view that draws graphs. Only touched on the UI thread.
public sealed class TelemetryHistory
{
    // One point per second for up to the longest graph span (10 minutes).
    public const int MaxPoints = 600;

    private readonly List<double> gpuTemp = new();
    private readonly List<double> gpuLoad = new();
    private readonly List<double> cpuTemp = new();
    private readonly List<double> cpuLoad = new();
    private readonly List<double> memory = new();
    private readonly List<double> download = new();
    private readonly List<double> upload = new();
    private readonly List<double> fps = new();

    public IReadOnlyList<double> GpuTemp => gpuTemp;
    public IReadOnlyList<double> GpuLoad => gpuLoad;
    public IReadOnlyList<double> CpuTemp => cpuTemp;
    public IReadOnlyList<double> CpuLoad => cpuLoad;
    public IReadOnlyList<double> Memory => memory;
    public IReadOnlyList<double> Download => download;
    public IReadOnlyList<double> Upload => upload;
    public IReadOnlyList<double> Fps => fps;

    // Highest temperatures since Iris started.
    public double? CpuTempPeak { get; private set; }
    public double? GpuTempPeak { get; private set; }

    public void Record(HardwareReading hardware)
    {
        GpuTempPeak = Peak(GpuTempPeak, hardware.GpuTemperature);
        CpuTempPeak = Peak(CpuTempPeak, hardware.CpuTemperature);

        // Only record real readings so an unavailable sensor doesn't draw a drop to zero.
        Add(gpuTemp, hardware.GpuTemperature);
        Add(gpuLoad, hardware.GpuUsage);
        Add(cpuTemp, hardware.CpuTemperature);
        Add(cpuLoad, hardware.CpuUsage);
        Add(memory, hardware.MemoryUsagePercent);
        Add(download, hardware.DownloadKilobytesPerSecond);
        Add(upload, hardware.UploadKilobytesPerSecond);
        Add(fps, hardware.Fps);
    }

    private static void Add(List<double> history, double? value)
    {
        if (value is null)
        {
            return;
        }

        history.Add(value.Value);
        if (history.Count > MaxPoints)
        {
            history.RemoveAt(0);
        }
    }

    private static double? Peak(double? peak, double? value) =>
        value is double current ? Math.Max(peak ?? current, current) : peak;
}
