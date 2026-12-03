using System.Runtime.InteropServices;

namespace Iris.Services;

// A connected monitor as Windows reports it.
// Bounds are in the coordinate space this process uses for window positions (SetWindowPos), so a window
// can be placed on the monitor directly. PixelWidth/PixelHeight are the monitor's real resolution after
// rotation, independent of DPI scaling.
public sealed record DisplayMonitor(string DeviceName, int Left, int Top, int Right, int Bottom, int PixelWidth, int PixelHeight)
{
    public bool IsPortrait => PixelHeight > PixelWidth;

    public string Description => $"{DeviceName.Replace(@"\\.\", string.Empty)} · {PixelWidth}×{PixelHeight}";
}

// Finds the CORSAIR XENEON EDGE among the connected monitors. The Edge runs at 2560×720 (or 720×2560 when
// mounted vertically); no ordinary monitor uses that resolution, so it identifies the screen reliably
// without reading EDID data. Super-ultrawides (e.g. 5120×1440) share the 32:9 shape but not the size.
public static class EdgeDisplayLocator
{
    private const int EdgeLongSide = 2560;
    private const int EdgeShortSide = 720;

    public static DisplayMonitor? Find()
    {
        try
        {
            return GetMonitors().FirstOrDefault(IsEdge);
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce("edge-locate", "Looking for the XENEON EDGE failed", exception);
            return null;
        }
    }

    public static bool IsEdge(DisplayMonitor monitor) =>
        (monitor.PixelWidth == EdgeLongSide && monitor.PixelHeight == EdgeShortSide) ||
        (monitor.PixelWidth == EdgeShortSide && monitor.PixelHeight == EdgeLongSide);

    public static IReadOnlyList<DisplayMonitor> GetMonitors()
    {
        var monitors = new List<DisplayMonitor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr handle, IntPtr _, ref Rect _, IntPtr _) =>
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(handle, ref info))
            {
                return true;
            }

            // The real resolution; rcMonitor can be scaled when the process isn't per-monitor DPI aware.
            var mode = new DevMode { Size = (short)Marshal.SizeOf<DevMode>() };
            int pixelWidth = info.Monitor.Right - info.Monitor.Left;
            int pixelHeight = info.Monitor.Bottom - info.Monitor.Top;
            if (EnumDisplaySettings(info.DeviceName, EnumCurrentSettings, ref mode))
            {
                pixelWidth = mode.PelsWidth;
                pixelHeight = mode.PelsHeight;
            }

            monitors.Add(new DisplayMonitor(
                info.DeviceName,
                info.Monitor.Left,
                info.Monitor.Top,
                info.Monitor.Right,
                info.Monitor.Bottom,
                pixelWidth,
                pixelHeight));
            return true;
        }, IntPtr.Zero);

        return monitors;
    }

    private const int EnumCurrentSettings = -1;

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNumber, ref DevMode mode);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    // DEVMODEW, display variant of the union.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        public short SpecVersion;
        public short DriverVersion;
        public short Size;
        public short DriverExtra;
        public int Fields;
        public int PositionX;
        public int PositionY;
        public int DisplayOrientation;
        public int DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string FormName;
        public short LogPixels;
        public int BitsPerPel;
        public int PelsWidth;
        public int PelsHeight;
        public int DisplayFlags;
        public int DisplayFrequency;
        public int IcmMethod;
        public int IcmIntent;
        public int MediaType;
        public int DitherType;
        public int Reserved1;
        public int Reserved2;
        public int PanningWidth;
        public int PanningHeight;
    }
}
