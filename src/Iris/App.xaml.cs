using System.Drawing;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;
using Iris.Models;
using Iris.Services;
using Microsoft.Win32;

namespace Iris;

// Iris lives in the notification area and shows its one window on the XENEON EDGE whenever the Edge is
// connected. There is no window on any other monitor.
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\Iris.SingleInstance";
    private const string ReplaceArgument = "--replace";

    private readonly SettingsService settingsService = new();
    // Plugging in, unplugging or rotating a monitor raises several display changes in a row.
    private readonly DispatcherTimer displayChangeTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private Mutex? singleInstanceMutex;
    private bool ownsSingleInstanceMutex;
    private IrisSettings? settings;
    private TelemetryService? telemetry;
    private MediaService? media;
    private AudioService? audio;
    private IrisWindow? window;
    private TaskbarIcon? tray;
    private Icon? trayIcon;
    private bool edgeMissingReported;

    public static string Version { get; } =
        (Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, args) => AppLog.Error("Unhandled exception on the UI thread", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) => AppLog.Error("Unhandled exception", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("Unobserved background task exception", args.Exception);
            args.SetObserved();
        };

        singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out ownsSingleInstanceMutex);
        if (!ownsSingleInstanceMutex && e.Args.Contains(ReplaceArgument))
        {
            // Started by "Restart as administrator": wait for the previous instance to exit.
            ownsSingleInstanceMutex = WaitForPreviousInstance(singleInstanceMutex);
        }

        if (!ownsSingleInstanceMutex)
        {
            Shutdown();
            return;
        }

        AppLog.Info($"Iris {Version} starting (administrator: {SystemCapabilities.IsElevated}, PawnIO installed: {SystemCapabilities.IsPawnIoInstalled}, {Environment.OSVersion.VersionString})");
        StartupService.UpgradeToElevatedStartup();
        settings = settingsService.Load();

        trayIcon = LoadTrayIcon();
        tray = (TaskbarIcon)Resources["TrayIcon"];
        tray.Icon = trayIcon;

        telemetry = new TelemetryService();
        media = new MediaService();
        audio = new AudioService();
        telemetry.Start();
        media.Start();
        audio.Start();

        displayChangeTimer.Tick += (_, _) =>
        {
            displayChangeTimer.Stop();
            RefreshEdge();
        };
        SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
        RefreshEdge();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (ownsSingleInstanceMutex)
        {
            AppLog.Info("Iris exiting");
            SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
        }

        displayChangeTimer.Stop();
        media?.Dispose();
        audio?.Dispose();
        telemetry?.Dispose();
        tray?.Dispose();
        trayIcon?.Dispose();
        if (ownsSingleInstanceMutex)
        {
            singleInstanceMutex?.ReleaseMutex();
        }

        singleInstanceMutex?.Dispose();
        base.OnExit(e);
    }

    // --- XENEON EDGE ---

    // Shows the window on the Edge, moves it after a resolution change, or hides it while the Edge is gone.
    private void RefreshEdge()
    {
        if (settings is null || telemetry is null || media is null || audio is null)
        {
            return;
        }

        DisplayMonitor? edge = EdgeDisplayLocator.Find();
        if (edge is null)
        {
            if (window is not null)
            {
                AppLog.Info("XENEON EDGE disconnected; hiding Iris");
                window.Hide();
            }

            if (!edgeMissingReported)
            {
                edgeMissingReported = true;
                AppLog.Info("No XENEON EDGE (2560×720) found");
                tray?.ShowBalloonTip("Iris", "No XENEON EDGE found. Iris appears on it as soon as it is connected.", BalloonIcon.Info);
            }

            return;
        }

        edgeMissingReported = false;
        IrisSettings current = settings;
        window ??= new IrisWindow(telemetry, media, audio, current, () => settingsService.Save(current));
        if (window.Monitor != edge || !window.IsVisible)
        {
            AppLog.Info($"Showing Iris on {edge.Description}");
        }

        window.ShowOn(edge);
    }

    private void SystemEvents_DisplaySettingsChanged(object? sender, EventArgs e)
    {
        // Raised on a system events thread.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            displayChangeTimer.Stop();
            displayChangeTimer.Start();
        }));
    }

    // --- ADMINISTRATOR ---

    // Relaunches Iris elevated (one UAC prompt) and exits this instance; if the prompt is cancelled, this
    // instance keeps running.
    public void RestartAsAdministrator()
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exePath, ReplaceArgument)
            {
                UseShellExecute = true,
                Verb = "runas"
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return;
        }

        Shutdown();
    }

    private static bool WaitForPreviousInstance(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(TimeSpan.FromSeconds(15));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    // --- TRAY MENU ---

    private void TrayMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        foreach (MenuItem item in menu.Items.OfType<MenuItem>())
        {
            if (Equals(item.Tag, "Startup"))
            {
                item.IsChecked = settings?.StartWithWindows == true;
                item.ToolTip = SystemCapabilities.IsElevated
                    ? "Starts with administrator rights through Task Scheduler, without a UAC prompt."
                    : "Iris is not running as administrator, so it would start without CPU temperature and fan readings.";
            }
            else if (Equals(item.Tag, "Elevate"))
            {
                item.Visibility = SystemCapabilities.IsElevated ? Visibility.Collapsed : Visibility.Visible;
            }
        }
    }

    private void StartupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (settings is null || sender is not MenuItem item)
        {
            return;
        }

        settings.StartWithWindows = item.IsChecked;
        if (!settingsService.Save(settings))
        {
            item.IsChecked = settings.StartWithWindows;
            tray?.ShowBalloonTip("Iris", "Windows could not update the startup registration.", BalloonIcon.Warning);
        }
    }

    private void ElevateMenuItem_Click(object sender, RoutedEventArgs e) => RestartAsAdministrator();

    private void SettingsFileMenuItem_Click(object sender, RoutedEventArgs e) => OpenWithShell(settingsService.FilePath);

    private void LogFolderMenuItem_Click(object sender, RoutedEventArgs e)
    {
        System.IO.Directory.CreateDirectory(AppLog.Folder);
        OpenWithShell(AppLog.Folder);
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => Shutdown();

    // Opens through Explorer so the editor or folder doesn't inherit Iris's administrator rights.
    private static void OpenWithShell(string path)
    {
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", $"\"{path}\"");
        }
        catch (Exception exception)
        {
            AppLog.Warn($"Opening {path} failed", exception);
        }
    }

    // The tray uses the icon's small frame (the iridescent eye, drawn for 16–32 px) at the size Windows
    // uses for small icons on this display, rather than the exe's 32 px icon scaled down.
    private static Icon LoadTrayIcon()
    {
        try
        {
            System.Windows.Resources.StreamResourceInfo? resource = GetResourceStream(new Uri("pack://application:,,,/IrisIcon.ico"));
            if (resource is not null)
            {
                using System.IO.Stream stream = resource.Stream;
                int size = Math.Max(16, GetSystemMetrics(SmallIconWidthMetric));
                return new Icon(stream, size, size);
            }
        }
        catch (Exception exception)
        {
            AppLog.Warn("Loading the tray icon failed", exception);
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    private const int SmallIconWidthMetric = 49; // SM_CXSMICON

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);
}
