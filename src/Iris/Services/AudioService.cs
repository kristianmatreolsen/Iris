using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace Iris.Services;

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

public sealed record AppVolume(uint ProcessId, string Name, float Volume, bool Muted);

public sealed record AudioState(
    string OutputName,
    float MasterVolume,
    bool MasterMuted,
    bool HasMicrophone,
    bool MicrophoneMuted,
    IReadOnlyList<AudioDevice> Outputs,
    IReadOnlyList<AppVolume> Apps)
{
    public static AudioState Empty { get; } = new(string.Empty, 0, false, false, false, Array.Empty<AudioDevice>(), Array.Empty<AppVolume>());

    // Records compare lists by reference; compare their contents so unchanged polls don't redraw.
    public bool SameAs(AudioState other) =>
        OutputName == other.OutputName && MasterVolume.Equals(other.MasterVolume) && MasterMuted == other.MasterMuted &&
        HasMicrophone == other.HasMicrophone && MicrophoneMuted == other.MicrophoneMuted &&
        Outputs.SequenceEqual(other.Outputs) && Apps.SequenceEqual(other.Apps);
}

// Volume control through Windows Core Audio (NAudio): the default output's master volume and mute, the
// default communications microphone's mute, per-app volume (the Windows volume mixer) and switching the
// default output device. Everything runs on the UI thread; the state is polled every second because
// devices and apps come and go.
public sealed class AudioService : IDisposable
{
    private readonly DispatcherTimer pollTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly MMDeviceEnumerator enumerator = new();
    private readonly Dictionary<uint, string> processNames = new();

    public AudioState State { get; private set; } = AudioState.Empty;

    public event Action<AudioState>? Changed;

    public AudioService()
    {
        pollTimer.Tick += (_, _) => Poll();
    }

    public void Start()
    {
        Poll();
        pollTimer.Start();
    }

    public void Dispose()
    {
        pollTimer.Stop();
        enumerator.Dispose();
    }

    public void SetMasterVolume(float volume) => WithOutput(device => device.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(volume, 0f, 1f));

    public void ToggleMasterMute() => WithOutput(device => device.AudioEndpointVolume.Mute = !device.AudioEndpointVolume.Mute);

    public void ToggleMicrophoneMute()
    {
        Try("mic-mute", () =>
        {
            using MMDevice microphone = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            microphone.AudioEndpointVolume.Mute = !microphone.AudioEndpointVolume.Mute;
        });
        Poll();
    }

    public void SetAppVolume(uint processId, float volume)
    {
        WithOutput(device =>
        {
            foreach (AudioSessionControl session in Sessions(device))
            {
                if (session.GetProcessID == processId)
                {
                    session.SimpleAudioVolume.Volume = Math.Clamp(volume, 0f, 1f);
                }
            }
        });
    }

    public void ToggleAppMute(uint processId)
    {
        WithOutput(device =>
        {
            foreach (AudioSessionControl session in Sessions(device))
            {
                if (session.GetProcessID == processId)
                {
                    session.SimpleAudioVolume.Mute = !session.SimpleAudioVolume.Mute;
                }
            }
        });
        Poll();
    }

    // Makes the device the default for all roles (games, media and voice chat), like picking it in the
    // volume flyout.
    public void SetDefaultOutput(string deviceId)
    {
        Try("set-default-output", () => PolicyConfig.SetDefaultEndpoint(deviceId));
        Poll();
    }

    private void Poll()
    {
        AudioState state = AudioState.Empty;
        Try("audio-poll", () => state = Read());
        if (!state.SameAs(State))
        {
            State = state;
            Changed?.Invoke(state);
        }
    }

    private AudioState Read()
    {
        if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
        {
            return AudioState.Empty;
        }

        using MMDevice output = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        string defaultId = output.ID;

        var outputs = new List<AudioDevice>();
        foreach (MMDevice device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                outputs.Add(new AudioDevice(device.ID, device.FriendlyName, device.ID == defaultId));
            }
        }

        bool hasMicrophone = enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
        bool microphoneMuted = false;
        if (hasMicrophone)
        {
            using MMDevice microphone = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
            microphoneMuted = microphone.AudioEndpointVolume.Mute;
        }

        // One entry per app: browsers and games often open several sessions.
        var apps = new Dictionary<uint, AppVolume>();
        foreach (AudioSessionControl session in Sessions(output))
        {
            uint processId = session.GetProcessID;
            if (session.IsSystemSoundsSession || processId == 0 || apps.ContainsKey(processId) ||
                session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired)
            {
                continue;
            }

            apps[processId] = new AppVolume(processId, AppName(processId, session.DisplayName), session.SimpleAudioVolume.Volume, session.SimpleAudioVolume.Mute);
        }

        return new AudioState(
            output.FriendlyName,
            output.AudioEndpointVolume.MasterVolumeLevelScalar,
            output.AudioEndpointVolume.Mute,
            hasMicrophone,
            microphoneMuted,
            outputs,
            apps.Values.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToList());
    }

    private static IEnumerable<AudioSessionControl> Sessions(MMDevice device)
    {
        AudioSessionManager manager = device.AudioSessionManager;
        manager.RefreshSessions();
        SessionCollection sessions = manager.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            yield return sessions[i];
        }
    }

    // The product name ("Spotify", "World of Warcraft") reads better than the process name; both are
    // cached per process because reading them is comparatively slow.
    private string AppName(uint processId, string displayName)
    {
        if (processNames.TryGetValue(processId, out string? cached))
        {
            return cached;
        }

        string name = displayName;
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@'))
        {
            try
            {
                using Process process = Process.GetProcessById((int)processId);
                name = process.MainModule?.FileVersionInfo.FileDescription is { Length: > 0 } description
                    ? description
                    : process.ProcessName;
            }
            catch (Exception)
            {
                name = $"App {processId}";
            }
        }

        processNames[processId] = name;
        return name;
    }

    private void WithOutput(Action<MMDevice> action)
    {
        Try("audio-output", () =>
        {
            using MMDevice output = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            action(output);
        });
    }

    private static void Try(string key, Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            AppLog.WarnOnce(key, "An audio operation failed", exception);
        }
    }

    // Windows has no public API for changing the default audio device. IPolicyConfig is the undocumented
    // interface the Sound control panel uses; EarTrumpet and SoundSwitch use it the same way.
    private static class PolicyConfig
    {
        public static void SetDefaultEndpoint(string deviceId)
        {
            var config = (IPolicyConfig)new CPolicyConfigClient();
            try
            {
                foreach (int role in new[] { 0, 1, 2 }) // console, multimedia, communications
                {
                    Marshal.ThrowExceptionForHR(config.SetDefaultEndpoint(deviceId, role));
                }
            }
            finally
            {
                Marshal.ReleaseComObject(config);
            }
        }

        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class CPolicyConfigClient
        {
        }

        // Only SetDefaultEndpoint is called; the methods before it keep the vtable order.
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicyConfig
        {
            [PreserveSig] int GetMixFormat();
            [PreserveSig] int GetDeviceFormat();
            [PreserveSig] int ResetDeviceFormat();
            [PreserveSig] int SetDeviceFormat();
            [PreserveSig] int GetProcessingPeriod();
            [PreserveSig] int SetProcessingPeriod();
            [PreserveSig] int GetShareMode();
            [PreserveSig] int SetShareMode();
            [PreserveSig] int GetPropertyValue();
            [PreserveSig] int SetPropertyValue();
            [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int role);
            [PreserveSig] int SetEndpointVisibility();
        }
    }
}
