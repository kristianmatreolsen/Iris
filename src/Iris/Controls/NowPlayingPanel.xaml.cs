using System.Windows;
using System.Windows.Controls;
using Iris.Services;

namespace Iris.Controls;

public partial class NowPlayingPanel : UserControl
{
    private MediaService? media;
    private AudioService? audio;
    private bool updatingVolume;

    public NowPlayingPanel()
    {
        InitializeComponent();
    }

    public void Attach(MediaService mediaService, AudioService audioService)
    {
        media = mediaService;
        audio = audioService;
        media.Changed += ShowMedia;
        audio.Changed += ShowAudio;
        ShowMedia(media.State);
        ShowAudio(audio.State);
    }

    private void ShowMedia(NowPlayingState state)
    {
        TitleText.Text = state.HasSession && state.Title.Length > 0 ? state.Title : "Nothing playing";
        ArtistText.Text = state.Artist;
        SourceText.Text = state.Source;
        CoverBrush.ImageSource = state.Cover;
        PlayPauseButton.Content = state.IsPlaying ? MediaGlyphs.Pause : MediaGlyphs.Play;
        bool hasTimeline = state.Duration > TimeSpan.Zero;
        Progress.Visibility = hasTimeline ? Visibility.Visible : Visibility.Hidden;
        Progress.Value = hasTimeline ? state.Position.TotalSeconds / state.Duration.TotalSeconds * 100 : 0;
        PositionText.Text = hasTimeline ? MediaGlyphs.Time(state.Position) : string.Empty;
        DurationText.Text = hasTimeline ? MediaGlyphs.Time(state.Duration) : string.Empty;
    }

    private void ShowAudio(AudioState state)
    {
        // Don't fight the finger while the slider is being dragged.
        if (!VolumeSlider.IsMouseCaptureWithin)
        {
            updatingVolume = true;
            VolumeSlider.Value = state.MasterVolume * 100;
            updatingVolume = false;
        }

        VolumeText.Text = $"{state.MasterVolume * 100:0}%";
        SpeakerButton.Content = state.MasterMuted ? MediaGlyphs.SpeakerMuted : MediaGlyphs.Speaker;
        SpeakerButton.Tag = state.MasterMuted ? "Danger" : null;
        MicButton.Visibility = state.HasMicrophone ? Visibility.Visible : Visibility.Collapsed;
        MicButton.Content = state.MicrophoneMuted ? MediaGlyphs.MicMuted : MediaGlyphs.Mic;
        MicButton.Tag = state.MicrophoneMuted ? "Danger" : null;
    }

    private async void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (media is not null)
        {
            await media.PlayPauseAsync();
        }
    }

    private async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (media is not null)
        {
            await media.NextAsync();
        }
    }

    private async void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (media is not null)
        {
            await media.PreviousAsync();
        }
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingVolume && audio is not null)
        {
            audio.SetMasterVolume((float)(e.NewValue / 100));
            VolumeText.Text = $"{e.NewValue:0}%";
        }
    }

    private void Speaker_Click(object sender, RoutedEventArgs e) => audio?.ToggleMasterMute();

    private void Mic_Click(object sender, RoutedEventArgs e) => audio?.ToggleMicrophoneMute();
}

// Segoe Fluent Icons glyphs and time formatting shared by the media views.
internal static class MediaGlyphs
{
    public const string Play = "";
    public const string Pause = "";
    public const string Speaker = "";
    public const string SpeakerMuted = "";
    public const string Mic = "";
    public const string MicMuted = "";

    public static string Time(TimeSpan time) => time.TotalHours >= 1
        ? time.ToString(@"h\:mm\:ss", System.Globalization.CultureInfo.InvariantCulture)
        : time.ToString(@"m\:ss", System.Globalization.CultureInfo.InvariantCulture);
}
