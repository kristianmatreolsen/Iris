using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using Iris.Controls;
using Iris.Services;

namespace Iris.Pages;

public partial class AudioPage : UserControl
{
    // The mixer shows up to this many apps side by side.
    private const int MaxApps = 8;

    private readonly ObservableCollection<AppVolumeItem> apps = new();
    private AudioService? audio;
    private bool updatingMaster;

    public AudioPage()
    {
        InitializeComponent();
        AppsList.ItemsSource = apps;
    }

    public void Attach(AudioService audioService)
    {
        audio = audioService;
        audio.Changed += Show;
        Show(audio.State);
    }

    private void Show(AudioState state)
    {
        if (!MasterSlider.IsMouseCaptureWithin)
        {
            updatingMaster = true;
            MasterSlider.Value = state.MasterVolume * 100;
            updatingMaster = false;
        }

        MasterText.Text = $"{state.MasterVolume * 100:0}%";
        SpeakerButton.Content = state.MasterMuted ? MediaGlyphs.SpeakerMuted : MediaGlyphs.Speaker;
        SpeakerButton.Tag = state.MasterMuted ? "Danger" : null;

        OutputsList.ItemsSource = state.Outputs.Select(device => new OutputItem(device.Id, device.Name, device.IsDefault ? "On" : null)).ToList();

        MicButton.Visibility = state.HasMicrophone ? Visibility.Visible : Visibility.Collapsed;
        MicButton.Content = state.MicrophoneMuted ? MediaGlyphs.MicMuted : MediaGlyphs.Mic;
        MicButton.Tag = state.MicrophoneMuted ? "Danger" : null;
        MicText.Text = !state.HasMicrophone ? string.Empty : state.MicrophoneMuted ? "MIC MUTED" : "MIC ON";

        SyncApps(state.Apps.Take(MaxApps).ToList());
        NoAppsText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // Updates the mixer in place so a slider being dragged isn't replaced underneath the finger.
    private void SyncApps(IReadOnlyList<AppVolume> current)
    {
        for (int i = apps.Count - 1; i >= 0; i--)
        {
            if (!current.Any(app => app.ProcessId == apps[i].ProcessId))
            {
                apps.RemoveAt(i);
            }
        }

        for (int i = 0; i < current.Count; i++)
        {
            AppVolume app = current[i];
            AppVolumeItem? item = apps.FirstOrDefault(existing => existing.ProcessId == app.ProcessId);
            if (item is null)
            {
                item = new AppVolumeItem(app.ProcessId, app.Name, (processId, volume) => audio?.SetAppVolume(processId, volume));
                apps.Insert(Math.Min(i, apps.Count), item);
            }

            item.Refresh(app.Volume, app.Muted);
        }
    }

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingMaster && audio is not null)
        {
            audio.SetMasterVolume((float)(e.NewValue / 100));
            MasterText.Text = $"{e.NewValue:0}%";
        }
    }

    private void Speaker_Click(object sender, RoutedEventArgs e) => audio?.ToggleMasterMute();

    private void Mic_Click(object sender, RoutedEventArgs e) => audio?.ToggleMicrophoneMute();

    private void Output_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OutputItem output } && output.Tag is null)
        {
            audio?.SetDefaultOutput(output.Id);
        }
    }

    private void AppMute_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AppVolumeItem app })
        {
            audio?.ToggleAppMute(app.ProcessId);
        }
    }

    private sealed record OutputItem(string Id, string Name, string? Tag);

    // One mixer column. Volume is 0–100 for the slider; setting it from the slider changes the app's volume.
    private sealed class AppVolumeItem : INotifyPropertyChanged
    {
        private readonly Action<uint, float> setVolume;
        private double volume;
        private bool muted;
        private bool refreshing;

        public AppVolumeItem(uint processId, string name, Action<uint, float> setVolume)
        {
            ProcessId = processId;
            Name = name;
            this.setVolume = setVolume;
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public uint ProcessId { get; }

        public string Name { get; }

        public double Volume
        {
            get => volume;
            set
            {
                if (Math.Abs(volume - value) < 0.01)
                {
                    return;
                }

                volume = value;
                Notify();
                Notify(nameof(VolumeText));
                if (!refreshing)
                {
                    setVolume(ProcessId, (float)(value / 100));
                }
            }
        }

        public string VolumeText => muted ? "Muted" : $"{volume:0}%";

        public string? MuteTag => muted ? "Danger" : null;

        public void Refresh(float newVolume, bool newMuted)
        {
            refreshing = true;
            Volume = newVolume * 100;
            refreshing = false;
            if (muted != newMuted)
            {
                muted = newMuted;
                Notify(nameof(MuteTag));
                Notify(nameof(VolumeText));
            }
        }

        private void Notify([CallerMemberName] string? property = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
    }
}
