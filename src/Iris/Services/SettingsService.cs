using System.IO;
using System.Text.Json;
using Iris.Models;

namespace Iris.Services;

public sealed class SettingsService
{
    public string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Iris",
        "settings.json");

    // Startup state as last loaded or applied; checking the real state means running schtasks.exe.
    private bool appliedStartWithWindows;

    public IrisSettings Load()
    {
        IrisSettings settings;
        try
        {
            settings = File.Exists(FilePath)
                ? JsonSerializer.Deserialize<IrisSettings>(File.ReadAllText(FilePath)) ?? new IrisSettings()
                : new IrisSettings();
        }
        catch (Exception exception)
        {
            AppLog.Warn($"Settings file {FilePath} could not be read; using defaults", exception);
            settings = new IrisSettings();
        }

        // A hand-edited file can contain nulls or out-of-range values.
        settings.FanNames ??= new Dictionary<string, string>();
        settings.HomeMonitoringPercent = Math.Clamp(settings.HomeMonitoringPercent, 40, 80);
        settings.ReturnHomeAfterSeconds = Math.Max(0, settings.ReturnHomeAfterSeconds);
        settings.StartWithWindows = appliedStartWithWindows = StartupService.IsStartupEnabled();

        // Write the file on first start so there is something to open from the tray menu.
        if (!File.Exists(FilePath))
        {
            Save(settings);
        }

        return settings;
    }

    // Returns false when the startup registration could not be changed.
    public bool Save(IrisSettings settings)
    {
        bool startupUpdated = true;
        if (settings.StartWithWindows != appliedStartWithWindows)
        {
            startupUpdated = StartupService.SetStartup(settings.StartWithWindows);
            if (!startupUpdated)
            {
                settings.StartWithWindows = StartupService.IsStartupEnabled();
            }

            appliedStartWithWindows = settings.StartWithWindows;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write a temporary file and swap it in, so a crash mid-write can't leave a truncated file.
            string temporaryPath = FilePath + ".tmp";
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporaryPath, FilePath, overwrite: true);
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce("settings-save", $"Saving settings to {FilePath} failed", exception);
        }

        return startupUpdated;
    }
}
