using System.Runtime.InteropServices;
using System.Windows;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Stairway.Playback;

/// <summary>
/// The one owner of the output device for the new playback of the Studio (plan/native-studio-fuse.md 3.1): file previews, port previews, listening and Fuse. One
/// WASAPI output (shared mode, the latency of the settings) runs an <see cref="AudioMix"/> at the device's own rate and channels; voices are added and taken out
/// from the UI thread. The device opens with the first voice and closes when the last one leaves. A device that cannot be opened makes <see cref="Add"/> return
/// false; the caller says so instead of failing.
/// </summary>
public sealed class StudioAudioOutput : IDisposable
{
    /// <summary>The latency of the output when the settings say nothing (the safe value of the live-mode decision, 2026-11-25).</summary>
    public const int DefaultLatencyMs = 40;

    private static readonly Lazy<StudioAudioOutput> SharedInstance = new(Create);

    private readonly object gate = new();
    private WasapiOut? output;
    private MMDevice? device;
    private AudioMix? mix;
    private float volume = 1f;
    private bool disposed;

    private StudioAudioOutput()
    {
    }

    /// <summary>Gets the one output of the application (made on first use, closed when the application exits).</summary>
    public static StudioAudioOutput Shared => SharedInstance.Value;

    /// <summary>Gets or sets the id of the device (empty: the default device); used when the output opens next.</summary>
    public string DeviceId { get; set; } = AudioDevices.Default;

    /// <summary>Gets or sets the latency asked of the device in milliseconds (10 to 500); used when the output opens next.</summary>
    public int LatencyMs { get; set; } = DefaultLatencyMs;

    /// <summary>Gets the rate of the mix (0 while closed).</summary>
    public int SampleRate { get { lock (gate) return mix?.SampleRate ?? 0; } }

    /// <summary>Gets the channels of the mix (0 while closed).</summary>
    public int Channels { get { lock (gate) return mix?.Channels ?? 0; } }

    /// <summary>Gets the latency of the output as asked of the device.</summary>
    public TimeSpan OutputLatency => TimeSpan.FromMilliseconds(Math.Clamp(LatencyMs, 10, 500));

    /// <summary>
    /// Gets the audio clock: the frames mixed, carried over a close and the next open (a deck that worked out its start frame while another voice held the
    /// output, which then closed, used to wait as long as that output had played: deck A of the DJ check stayed silent in 3 of 13 runs).
    /// </summary>
    public long FramesPlayed { get { lock (gate) return mix?.FramesMixed ?? clockCarry; } }

    private long clockCarry;   // the clock of the last mix, the start of the next one

    /// <summary>Gets the headphone cue of Perform (PF15): the master writes the cued decks and itself into it, a <see cref="CueOutput"/> reads it.</summary>
    public CueBus Cue { get; } = new();

    /// <summary>Gets the id of the device the output plays on now (empty while closed): the headphones must be another device.</summary>
    public string OpenDeviceId { get { lock (gate) return device?.ID ?? string.Empty; } }

    /// <summary>Gets the peak of the last buffer of the whole mix.</summary>
    public float Peak { get { lock (gate) return mix?.Peak ?? 0f; } }

    /// <summary>Gets or sets the listening volume of everything on this output (0 to 1).</summary>
    public float Volume
    {
        get => volume;
        set
        {
            volume = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
            lock (gate) if (mix is { } m) m.Volume = volume;
        }
    }

    /// <summary>Opens the output when it is closed and adds a voice.</summary>
    /// <param name="voice">The voice.</param>
    /// <returns>False when no device could be opened.</returns>
    public bool Add(IAudioVoice voice)
    {
        ArgumentNullException.ThrowIfNull(voice);
        lock (gate)
        {
            if (disposed) return false;
            if (mix is null && !Open()) return false;
            mix!.Add(voice);
            if (output?.PlaybackState != PlaybackState.Playing) output?.Play();
            return true;
        }
    }

    /// <summary>Takes a voice out; the output closes when no voice is left.</summary>
    /// <param name="voice">The voice.</param>
    public void Remove(IAudioVoice voice)
    {
        lock (gate)
        {
            if (mix is null) return;
            mix.Remove(voice);
            if (mix.Count == 0) Close();
        }
    }

    /// <summary>Gets the format a voice must render: the rate and the channels the output would open with now, opening nothing.</summary>
    /// <returns>The rate and the channels; 48000 and 2 when no device answers.</returns>
    public (int Rate, int Channels) ProbeFormat()
    {
        lock (gate)
        {
            if (mix is { } m) return (m.SampleRate, m.Channels);
        }

        try
        {
            using MMDevice probe = AudioDevices.Open(DeviceId);
            WaveFormat f = probe.AudioClient.MixFormat;
            return (f.SampleRate > 0 ? f.SampleRate : 48000, Math.Clamp(f.Channels, 1, 8));
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            return (48000, 2);
        }
    }

    /// <summary>Closes the output (every voice is dropped).</summary>
    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Close();
        }
    }

    private readonly float[] scope = new float[1024];
    private int scopeAt;

    /// <summary>Copies the last samples of the mix (first channel, oldest first) for a display; a torn read only shows in the picture.</summary>
    /// <param name="into">1024 values.</param>
    public void Recent(float[] into)
    {
        ArgumentNullException.ThrowIfNull(into);
        int at = Volatile.Read(ref scopeAt);
        for (int i = 0; i < into.Length; i++) into[i] = scope[(at + i) & (scope.Length - 1)];
    }

    private void Keep(ReadOnlySpan<float> samples, int channels)
    {
        int at = scopeAt;
        for (int i = 0; i < samples.Length; i += channels, at = (at + 1) & (scope.Length - 1)) scope[at] = samples[i];
        Volatile.Write(ref scopeAt, at);
    }


    private static StudioAudioOutput Create()
    {
        StudioAudioOutput shared = new();
        if (Application.Current is { } app) app.Exit += (_, _) => shared.Dispose();
        return shared;
    }

    private bool Open()
    {
        try
        {
            device = AudioDevices.Open(DeviceId);
            WaveFormat format;
            using (AudioClient probe = device.AudioClient) format = probe.MixFormat;
            mix = new AudioMix(format.SampleRate > 0 ? format.SampleRate : 48000, Math.Clamp(format.Channels, 1, 8), clockCarry) { Volume = volume };
            Cue.Reset(mix.SampleRate);
            output = new WasapiOut(device, AudioClientShareMode.Shared, true, Math.Clamp(LatencyMs, 10, 500));
            output.Init(new MixProvider(mix, this));
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NAudio.MmException)
        {
            Close();
            return false;
        }
    }

    private void Close()
    {
        try
        {
            output?.Stop();
            output?.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or NAudio.MmException)
        {
            // a device that went away: nothing left to close
        }

        output = null;
        if (mix is { } closing) clockCarry = closing.FramesMixed;   // the next mix goes on from here
        mix = null;
        device?.Dispose();
        device = null;
    }

    /// <summary>Hands the mix to WASAPI as 32-bit float samples.</summary>
    private sealed class MixProvider(AudioMix mix, StudioAudioOutput owner) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);

        public int Read(byte[] buffer, int offset, int count)
        {
            int frames = count / (4 * mix.Channels);
            Span<float> samples = MemoryMarshal.Cast<byte, float>(buffer.AsSpan(offset, frames * 4 * mix.Channels));
            mix.Render(samples, frames);
            owner.Keep(samples, mix.Channels);   // R3: the equalizer behind Koda
            owner.Cue.Commit(samples, frames, mix.Channels);   // PF15: the headphones get the cued decks and the master (nothing while none listens)
            return frames * 4 * mix.Channels;
        }
    }
}
