using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Iris.Services;

public sealed record NowPlayingState(
    bool HasSession,
    string Title,
    string Artist,
    string Source,
    bool IsPlaying,
    TimeSpan Position,
    TimeSpan Duration,
    BitmapSource? Cover)
{
    public static NowPlayingState Empty { get; } = new(false, string.Empty, string.Empty, string.Empty, false, TimeSpan.Zero, TimeSpan.Zero, null);
}

// "Now playing" through Windows' media sessions, the same source as the media flyout next to the volume
// control: Spotify, browsers, media players and most games' launchers publish to it. Runs on the UI thread;
// the WinRT calls are awaited so they never block it.
public sealed class MediaService : IDisposable
{
    private readonly DispatcherTimer pollTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GlobalSystemMediaTransportControlsSessionManager? manager;
    private GlobalSystemMediaTransportControlsSession? session;
    private bool propertiesStale = true;
    private bool polling;
    private string coverKey = string.Empty;
    private BitmapSource? cover;
    private string title = string.Empty;
    private string artist = string.Empty;

    public NowPlayingState State { get; private set; } = NowPlayingState.Empty;

    // Raised on the UI thread whenever State changes.
    public event Action<NowPlayingState>? Changed;

    public MediaService()
    {
        pollTimer.Tick += async (_, _) => await PollAsync();
    }

    public async void Start()
    {
        try
        {
            manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        }
        catch (Exception exception)
        {
            AppLog.Warn("Windows media sessions are unavailable", exception);
            return;
        }

        await PollAsync();
        pollTimer.Start();
    }

    public void Dispose() => pollTimer.Stop();

    public Task PlayPauseAsync() => RunAsync(s => s.TryTogglePlayPauseAsync().AsTask());

    public Task NextAsync() => RunAsync(s => s.TrySkipNextAsync().AsTask());

    public Task PreviousAsync() => RunAsync(s => s.TrySkipPreviousAsync().AsTask());

    private async Task RunAsync(Func<GlobalSystemMediaTransportControlsSession, Task<bool>> action)
    {
        if (session is null)
        {
            return;
        }

        try
        {
            await action(session);
            await PollAsync();
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce("media-command", "A media command failed", exception);
        }
    }

    // Playback state and position are cheap to read, so they are polled every second. Title, artist and
    // cover are re-read only when the session changes or reports new media properties.
    private async Task PollAsync()
    {
        if (manager is null || polling)
        {
            return;
        }

        polling = true;
        try
        {
            GlobalSystemMediaTransportControlsSession? current = manager.GetCurrentSession();
            if (!ReferenceEquals(current, session) && current?.SourceAppUserModelId != session?.SourceAppUserModelId)
            {
                if (session is not null)
                {
                    session.MediaPropertiesChanged -= Session_MediaPropertiesChanged;
                }

                session = current;
                propertiesStale = true;
                if (session is not null)
                {
                    session.MediaPropertiesChanged += Session_MediaPropertiesChanged;
                }
            }
            else
            {
                session = current;
            }

            if (session is null)
            {
                Publish(NowPlayingState.Empty);
                return;
            }

            if (propertiesStale)
            {
                propertiesStale = false;
                await ReadPropertiesAsync(session);
            }

            GlobalSystemMediaTransportControlsSessionPlaybackInfo playback = session.GetPlaybackInfo();
            GlobalSystemMediaTransportControlsSessionTimelineProperties timeline = session.GetTimelineProperties();
            bool playing = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

            // The timeline is a snapshot from when the app last reported it; move it forward while playing.
            TimeSpan position = timeline.Position;
            if (playing && timeline.LastUpdatedTime > DateTimeOffset.MinValue)
            {
                position += DateTimeOffset.Now - timeline.LastUpdatedTime;
            }

            TimeSpan duration = timeline.EndTime - timeline.StartTime;
            if (duration > TimeSpan.Zero)
            {
                position = position < TimeSpan.Zero ? TimeSpan.Zero : position > duration ? duration : position;
            }

            Publish(new NowPlayingState(true, title, artist, FriendlySource(session.SourceAppUserModelId), playing, position, duration, cover));
        }
        catch (Exception exception)
        {
            // Sessions disappear when the player closes; the next poll picks up whatever is current.
            AppLog.WarnOnce("media-poll", "Reading the media session failed", exception);
            session = null;
            Publish(NowPlayingState.Empty);
        }
        finally
        {
            polling = false;
        }
    }

    private void Session_MediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        // Raised on a WinRT thread; the next poll (on the UI thread) re-reads the properties.
        propertiesStale = true;
    }

    private async Task ReadPropertiesAsync(GlobalSystemMediaTransportControlsSession source)
    {
        GlobalSystemMediaTransportControlsSessionMediaProperties properties = await source.TryGetMediaPropertiesAsync();
        title = properties.Title ?? string.Empty;
        artist = !string.IsNullOrWhiteSpace(properties.Artist) ? properties.Artist : properties.AlbumArtist ?? string.Empty;

        string key = $"{source.SourceAppUserModelId}|{title}|{artist}|{properties.AlbumTitle}";
        if (key == coverKey)
        {
            return;
        }

        coverKey = key;
        cover = properties.Thumbnail is IRandomAccessStreamReference thumbnail ? await LoadCoverAsync(thumbnail) : null;
    }

    private static async Task<BitmapSource?> LoadCoverAsync(IRandomAccessStreamReference thumbnail)
    {
        try
        {
            using IRandomAccessStreamWithContentType stream = await thumbnail.OpenReadAsync();
            using Stream source = stream.AsStreamForRead();
            var memory = new MemoryStream();
            await source.CopyToAsync(memory);
            memory.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 600;
            image.StreamSource = memory;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce("media-cover", "Loading the album cover failed", exception);
            return null;
        }
    }

    private void Publish(NowPlayingState state)
    {
        if (state == State)
        {
            return;
        }

        State = state;
        Changed?.Invoke(state);
    }

    // "Spotify.exe" → "Spotify"; "Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic" → "ZuneMusic".
    private static string FriendlySource(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return string.Empty;
        }

        string name = appId;
        int bang = name.LastIndexOf('!');
        if (bang >= 0)
        {
            name = name[(bang + 1)..];
        }

        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        int dot = name.LastIndexOf('.');
        if (dot >= 0 && dot < name.Length - 1)
        {
            name = name[(dot + 1)..];
        }

        return name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : name;
    }
}
