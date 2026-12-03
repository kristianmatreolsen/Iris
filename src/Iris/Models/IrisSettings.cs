namespace Iris.Models;

// Stored in %LOCALAPPDATA%\Iris\settings.json. There is no settings window yet: the tray menu opens the
// file, and Iris picks up changes the next time it starts.
public sealed class IrisSettings
{
    // Temperature thresholds in °C. Warning turns a graph amber, critical red.
    public double CpuTempWarning { get; set; } = 85;
    public double CpuTempCritical { get; set; } = 95;
    public double GpuTempWarning { get; set; } = 80;
    public double GpuTempCritical { get; set; } = 87;

    // How much history the graphs show, in seconds: 30, 120, 300 or 600. Tapping a graph steps through them.
    public int GraphSpanSeconds { get; set; } = 120;

    // Share of the home page used by the monitoring tiles, in percent (the rest shows media and audio).
    public int HomeMonitoringPercent { get; set; } = 65;

    // A page other than home returns to home after this many seconds without a touch; 0 turns it off.
    public int ReturnHomeAfterSeconds { get; set; } = 45;

    public bool StartWithWindows { get; set; }

    // Custom fan names keyed by FanReading.Id (e.g. "/lpc/nct6701d/0/fan/2").
    public Dictionary<string, string> FanNames { get; set; } = new();
}
