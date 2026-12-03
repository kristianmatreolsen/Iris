using System.Windows.Threading;
using Iris.Models;

namespace Iris.Services;

// Reads the hardware once a second (on a background task) and publishes the result on the UI thread.
// The refresh loop is taken from Argus's MainWindow: hardware every second, system info every 30 seconds,
// device batteries every minute on their own task because Bluetooth reads can take seconds.
public sealed class TelemetryService : IDisposable
{
    private static readonly TimeSpan BatteryRefreshInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SystemRefreshInterval = TimeSpan.FromSeconds(30);

    private readonly HardwareMonitorService hardwareMonitor = new();
    private readonly DeviceBatteryService deviceBattery = new();
    private readonly SystemInfoService systemInfo = new();
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private int refreshInProgress;
    private int batteryRefreshInProgress;
    private volatile IReadOnlyList<DeviceBattery> cachedDevices = Array.Empty<DeviceBattery>();
    private SystemInfo? cachedSystem;
    private DateTime batteryRefreshedAtUtc;
    private DateTime systemRefreshedAtUtc;

    public TelemetryHistory History { get; } = new();

    public TelemetryFrame? Latest { get; private set; }

    // Raised on the UI thread after every refresh, once History has been updated.
    public event Action<TelemetryFrame>? Updated;

    public TelemetryService()
    {
        refreshTimer.Tick += async (_, _) => await RefreshAsync();
    }

    public void Start()
    {
        _ = RefreshAsync();
        refreshTimer.Start();
    }

    public void Dispose()
    {
        refreshTimer.Stop();
        hardwareMonitor.Dispose();
    }

    private async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref refreshInProgress, 1) == 1)
        {
            return;
        }

        try
        {
            TelemetryFrame frame = await Task.Run(ReadTelemetry);
            History.Record(frame.Hardware);
            Latest = frame;
            Updated?.Invoke(frame);
        }
        catch (Exception exception)
        {
            // Keep going if a device disappears during a refresh.
            AppLog.WarnOnce("refresh", "Refreshing telemetry failed", exception);
        }
        finally
        {
            Volatile.Write(ref refreshInProgress, 0);
        }
    }

    private TelemetryFrame ReadTelemetry()
    {
        DateTime now = DateTime.UtcNow;
        HardwareReading hardware = hardwareMonitor.Read();

        if (cachedSystem is null || now - systemRefreshedAtUtc >= SystemRefreshInterval)
        {
            cachedSystem = systemInfo.Read();
            systemRefreshedAtUtc = now;
        }

        if (now - batteryRefreshedAtUtc >= BatteryRefreshInterval &&
            Interlocked.Exchange(ref batteryRefreshInProgress, 1) == 0)
        {
            batteryRefreshedAtUtc = now;
            _ = Task.Run(RefreshBatteries);
        }

        return new TelemetryFrame(hardware, cachedDevices, cachedSystem);
    }

    private void RefreshBatteries()
    {
        try
        {
            cachedDevices = deviceBattery.Read();
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce("battery-refresh", "Reading device batteries failed", exception);
        }
        finally
        {
            Volatile.Write(ref batteryRefreshInProgress, 0);
        }
    }
}
