using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Iris.Controls;
using Iris.Models;
using Iris.Services;

namespace Iris.Pages;

// Touch settings on the Edge. Each change is applied at once (through Changed) and saved.
public partial class SettingsPage : UserControl
{
    private static readonly (int Value, string Label)[] SpanChoices = { (30, "30 s"), (120, "2 min"), (300, "5 min"), (600, "10 min") };
    private static readonly (int Value, string Label)[] SplitChoices = { (55, "55 %"), (65, "65 %"), (75, "75 %") };
    private static readonly (int Value, string Label)[] ReturnChoices = { (0, "Never"), (30, "30 s"), (45, "45 s"), (120, "2 min") };

    private const double MinTemperature = 30;
    private const double MaxTemperature = 120;

    private IrisSettings? settings;
    private Func<bool>? save;

    // Raised after a setting changed, so the window can apply it (layout, graphs).
    public event Action? Changed;

    public SettingsPage()
    {
        InitializeComponent();
    }

    public void Attach(IrisSettings irisSettings, Func<bool> saveSettings)
    {
        settings = irisSettings;
        save = saveSettings;
        VersionText.Text = $"Iris {App.Version}";
        Refresh();
    }

    // Shows the current values; also called when the page comes into view, since tapping a graph changes
    // the graph span from another page.
    public void Refresh()
    {
        if (settings is null)
        {
            return;
        }

        IrisSettings s = settings;
        BuildOptions(SpanOptions, SpanChoices, s.GraphSpanSeconds, value => s.GraphSpanSeconds = value);
        BuildOptions(SplitOptions, SplitChoices, s.HomeMonitoringPercent, value => s.HomeMonitoringPercent = value);
        BuildOptions(ReturnOptions, ReturnChoices, s.ReturnHomeAfterSeconds, value => s.ReturnHomeAfterSeconds = value);

        CpuWarningText.Text = Degrees(s.CpuTempWarning);
        CpuCriticalText.Text = Degrees(s.CpuTempCritical);
        GpuWarningText.Text = Degrees(s.GpuTempWarning);
        GpuCriticalText.Text = Degrees(s.GpuTempCritical);

        StartupButton.Content = s.StartWithWindows ? "Starts with Windows" : "Doesn't start with Windows";
        StartupButton.Tag = s.StartWithWindows ? "On" : null;
        StartupHint.Text = SystemCapabilities.IsElevated
            ? "Starts with administrator rights through Task Scheduler, without a UAC prompt."
            : "Restart as administrator first, or Iris starts without CPU temperature and fan readings.";

        AdminButton.Visibility = SystemCapabilities.IsElevated ? Visibility.Collapsed : Visibility.Visible;
        SensorStatusText.Text = !SystemCapabilities.IsElevated
            ? "CPU temperature and motherboard fans need administrator rights."
            : SystemCapabilities.IsPawnIoInstalled
                ? "Running as administrator with PawnIO: all sensors available."
                : "Running as administrator, but CPU temperature needs the free PawnIO driver (pawnio.eu).";
    }

    // One row of pill buttons; the current value is highlighted.
    private void BuildOptions(Panel row, (int Value, string Label)[] choices, int current, Action<int> apply)
    {
        row.Children.Clear();
        foreach (var (value, label) in choices)
        {
            var button = new Button
            {
                Content = label,
                Style = (Style)FindResource("PillButton"),
                Tag = value == current ? "On" : null,
                Margin = new Thickness(0, 0, 12, 0),
                MinWidth = 130,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            button.Click += (_, _) =>
            {
                apply(value);
                Commit();
            };
            row.Children.Add(button);
        }
    }

    // Tag is "<Setting>:<step>", e.g. "CpuWarning:-1". Warning always stays below critical.
    private void StepButton_Click(object sender, RoutedEventArgs e)
    {
        if (settings is null || sender is not FrameworkElement { Tag: string tag } || tag.Split(':') is not [string name, string stepText])
        {
            return;
        }

        double step = double.Parse(stepText, CultureInfo.InvariantCulture);
        switch (name)
        {
            case "CpuWarning":
                settings.CpuTempWarning = Math.Clamp(settings.CpuTempWarning + step, MinTemperature, settings.CpuTempCritical - 1);
                break;
            case "CpuCritical":
                settings.CpuTempCritical = Math.Clamp(settings.CpuTempCritical + step, settings.CpuTempWarning + 1, MaxTemperature);
                break;
            case "GpuWarning":
                settings.GpuTempWarning = Math.Clamp(settings.GpuTempWarning + step, MinTemperature, settings.GpuTempCritical - 1);
                break;
            case "GpuCritical":
                settings.GpuTempCritical = Math.Clamp(settings.GpuTempCritical + step, settings.GpuTempWarning + 1, MaxTemperature);
                break;
            default:
                return;
        }

        Commit();
    }

    private void StartupButton_Click(object sender, RoutedEventArgs e)
    {
        if (settings is null)
        {
            return;
        }

        settings.StartWithWindows = !settings.StartWithWindows;
        if (save?.Invoke() == false)
        {
            StartupHint.Text = "Windows could not change the startup registration. See the log for details.";
        }

        Refresh();
    }

    private void AdminButton_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            app.RestartAsAdministrator();
        }
    }

    private void LogFolderButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(AppLog.Folder);
            // Through Explorer so the folder window doesn't inherit Iris's administrator rights.
            System.Diagnostics.Process.Start("explorer.exe", $"\"{AppLog.Folder}\"");
        }
        catch (Exception exception)
        {
            AppLog.Warn("Opening the log folder failed", exception);
        }
    }

    private void Commit()
    {
        save?.Invoke();
        Refresh();
        Changed?.Invoke();
    }

    private static string Degrees(double value) => $"{value:0}°";
}
