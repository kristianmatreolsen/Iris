using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Iris.Models;
using Iris.Services;

namespace Iris;

// The one window Iris shows: full-screen on the XENEON EDGE, never activated (tapping it leaves the game in
// front), with pages you swipe between. The swipe follows the finger and snaps to the nearest page.
public partial class IrisWindow : Window
{
    private const double PageWidth = 2560;
    private const int HomePage = 1;
    private static readonly string[] PageNames = { "Monitoring", "Home", "Media", "Audio", "Settings" };
    private const int SettingsPageIndex = 4;

    // A drag becomes a swipe after this much sideways movement (design pixels), if it is clearly sideways.
    private const double SwipeStartDistance = 28;
    // A quick flick changes page even if it moved less than half a page (design pixels per second).
    private const double FlickVelocity = 1400;

    private readonly IrisSettings settings;
    private readonly DispatcherTimer returnHomeTimer = new();
    private readonly DispatcherTimer toastTimer = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private DisplayMonitor? monitor;
    private int page = HomePage;

    private bool pointerDown;
    private bool swiping;
    private Point pointerStart;
    private double stripStart;
    private Point lastPoint;
    private DateTime lastPointTime;
    private double velocity;

    public IrisWindow(TelemetryService telemetry, MediaService media, AudioService audio, IrisSettings settings, Func<bool> saveSettings)
    {
        InitializeComponent();
        this.settings = settings;

        Action save = () => saveSettings();
        FullMonitoring.Attach(telemetry, settings, save);
        HomeMonitoring.Attach(telemetry, settings, save);
        FullMonitoring.GraphSpanChanged += HomeMonitoring.RefreshGraphs;
        HomeMonitoring.GraphSpanChanged += FullMonitoring.RefreshGraphs;
        HomeNowPlaying.Attach(media, audio);
        MediaView.Attach(media, audio);
        AudioView.Attach(audio);
        SettingsView.Attach(settings, saveSettings);
        SettingsView.Changed += ApplySettings;

        ApplyHomeSplit();

        BuildDots();
        GoTo(HomePage, animate: false, announce: false);

        returnHomeTimer.Tick += (_, _) =>
        {
            returnHomeTimer.Stop();
            GoTo(HomePage, animate: true, announce: false);
        };
        toastTimer.Tick += (_, _) =>
        {
            toastTimer.Stop();
            PageToast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
        };

        PreviewMouseLeftButtonDown += Pointer_Down;
        PreviewMouseMove += Pointer_Move;
        PreviewMouseLeftButtonUp += Pointer_Up;
        LostMouseCapture += (_, _) =>
        {
            if (swiping)
            {
                EndSwipe();
            }
        };
    }

    public DisplayMonitor? Monitor => monitor;

    public void ShowOn(DisplayMonitor target)
    {
        monitor = target;
        if (!IsVisible)
        {
            Left = target.Left;
            Top = target.Top;
            Show();
        }

        FitToMonitor();
    }

    // Applies a change made on the settings page right away.
    private void ApplySettings()
    {
        ApplyHomeSplit();
        FullMonitoring.RefreshGraphs();
        HomeMonitoring.RefreshGraphs();
        RestartReturnHomeTimer();
    }

    private void ApplyHomeSplit()
    {
        HomeMonitoringColumn.Width = new GridLength(settings.HomeMonitoringPercent, GridUnitType.Star);
        HomeHubColumn.Width = new GridLength(100 - settings.HomeMonitoringPercent, GridUnitType.Star);
        // A wider monitoring side has room for a fourth column (network and fans).
        HomeMonitoring.Pairs = settings.HomeMonitoringPercent >= 75 ? 4 : 3;
    }

    // --- PAGES ---

    private void GoTo(int target, bool animate, bool announce)
    {
        page = Math.Clamp(target, 0, PageNames.Length - 1);
        double to = -page * PageWidth;
        if (animate)
        {
            var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            animation.Completed += (_, _) => StripTransform.X = to;
            StripTransform.BeginAnimation(TranslateTransform.XProperty, animation);
        }
        else
        {
            StripTransform.BeginAnimation(TranslateTransform.XProperty, null);
            StripTransform.X = to;
        }

        if (page == SettingsPageIndex)
        {
            SettingsView.Refresh();
        }

        UpdateDots();
        if (announce)
        {
            ShowToast(PageNames[page]);
        }

        RestartReturnHomeTimer();
    }

    private void RestartReturnHomeTimer()
    {
        returnHomeTimer.Stop();
        if (page != HomePage && settings.ReturnHomeAfterSeconds > 0)
        {
            returnHomeTimer.Interval = TimeSpan.FromSeconds(settings.ReturnHomeAfterSeconds);
            returnHomeTimer.Start();
        }
    }

    private void BuildDots()
    {
        Dots.Children.Clear();
        for (int i = 0; i < PageNames.Length; i++)
        {
            Dots.Children.Add(new Ellipse { Width = 9, Height = 9, Margin = new Thickness(6, 0, 6, 0) });
        }
    }

    private void UpdateDots()
    {
        for (int i = 0; i < Dots.Children.Count; i++)
        {
            if (Dots.Children[i] is Ellipse dot)
            {
                dot.Fill = (Brush)FindResource(i == page ? "AccentBrush" : "LineBrush");
                dot.Width = i == page ? 22 : 9;
            }
        }
    }

    private void ShowToast(string text)
    {
        PageToastText.Text = text;
        PageToast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        toastTimer.Stop();
        toastTimer.Start();
    }

    // --- SWIPE ---
    // Mouse events cover touch too (WPF promotes touch to mouse). A press only becomes a swipe once it
    // has moved clearly sideways, so taps and slider drags keep working. Once swiping, the window takes
    // the mouse capture, which cancels the button or tile under the finger.

    private void Pointer_Down(object sender, MouseButtonEventArgs e)
    {
        RestartReturnHomeTimer();
        if (IsInsideSlider(e.OriginalSource as DependencyObject))
        {
            return;
        }

        pointerDown = true;
        swiping = false;
        pointerStart = lastPoint = e.GetPosition(Surface);
        lastPointTime = DateTime.UtcNow;
        velocity = 0;
    }

    private void Pointer_Move(object sender, MouseEventArgs e)
    {
        if (!pointerDown || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        Point point = e.GetPosition(Surface);
        Vector moved = point - pointerStart;
        if (!swiping)
        {
            if (Math.Abs(moved.X) < SwipeStartDistance || Math.Abs(moved.X) < Math.Abs(moved.Y) * 1.5)
            {
                return;
            }

            swiping = true;
            stripStart = StripTransform.X;
            StripTransform.BeginAnimation(TranslateTransform.XProperty, null);
            StripTransform.X = stripStart;
            CaptureMouse();
        }

        // Follow the finger; past the first and last page it only gives a little (rubber band).
        double x = stripStart + moved.X;
        double min = -(PageNames.Length - 1) * PageWidth;
        if (x > 0)
        {
            x *= 0.3;
        }
        else if (x < min)
        {
            x = min + ((x - min) * 0.3);
        }

        StripTransform.X = x;

        DateTime now = DateTime.UtcNow;
        double seconds = (now - lastPointTime).TotalSeconds;
        if (seconds > 0)
        {
            velocity = (0.7 * velocity) + (0.3 * ((point.X - lastPoint.X) / seconds));
        }

        lastPoint = point;
        lastPointTime = now;
        e.Handled = true;
    }

    private void Pointer_Up(object sender, MouseButtonEventArgs e)
    {
        pointerDown = false;
        if (!swiping)
        {
            return;
        }

        e.Handled = true;
        EndSwipe();
    }

    private void EndSwipe()
    {
        if (!swiping)
        {
            return;
        }

        swiping = false;
        pointerDown = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        double position = -StripTransform.X / PageWidth;
        int target = (int)Math.Round(position);
        if (velocity < -FlickVelocity)
        {
            target = (int)Math.Floor(position) + 1;
        }
        else if (velocity > FlickVelocity)
        {
            target = (int)Math.Ceiling(position) - 1;
        }

        GoTo(target, animate: true, announce: target != page);
    }

    private static bool IsInsideSlider(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is Slider)
            {
                return true;
            }

            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }

    // --- PLACEMENT ---

    // Covers the whole monitor in device pixels; SetWindowPos and GetMonitorInfo share this process's
    // coordinate space, so this works at any Windows display scale.
    private void FitToMonitor()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (monitor is null || handle == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(handle, IntPtr.Zero, monitor.Left, monitor.Top, monitor.Right - monitor.Left, monitor.Bottom - monitor.Top,
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    private void Window_DpiChanged(object sender, DpiChangedEventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(FitToMonitor));

    // No activation and no Alt+Tab entry.
    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        long style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style | WsExNoActivate | WsExToolWindow));
    }

    private const int GwlExStyle = -20;
    private const long WsExNoActivate = 0x08000000;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
