using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Ample.Serendipity;

/// <summary>
/// Plays a built song through WASAPI (shared mode, a short buffer), with a position to show and to seek to. The audio itself is the master take of the
/// engine, so what plays is exactly what was built.
/// </summary>
public sealed class AudioPlayer : IDisposable, ISoundDevice
{
    /// <summary>The latency asked of the device, in milliseconds.</summary>
    public const int LatencyMs = 40;

    /// <summary>Initializes a new instance of the <see cref="AudioPlayer"/> class.</summary>
    public AudioPlayer() => StudioActivity.Shared.Add(this);

    private readonly object readerGate = new();
    private WasapiOut? output;

    /// <summary>Gets or sets the id of the device to play on (empty: the default device); it is used at the next <see cref="Play"/>, and a device that is gone falls back to the default.</summary>
    public string DeviceId { get; set; } = AudioDevices.Default;
    private WaveFileReader? reader;
    private PlaybackStream? playing;   // the audio thread's view: the UI reads the place and asks for seeks without a lock
    private PeakProvider? meter;

    /// <summary>Gets whether something plays now.</summary>
    public bool Playing => output?.PlaybackState == PlaybackState.Playing;

    /// <inheritdoc/>
    bool ISoundDevice.Sounding => Playing;

    /// <summary>Gets whether an output is loaded and can be resumed.</summary>
    public bool Loaded => output is not null;

    private float volume = 1f;

    /// <summary>Gets or sets the listening volume (0 to 1); it applies at once and to every song after it. It never changes the audio itself.</summary>
    public float Volume
    {
        get => volume;
        set
        {
            volume = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 1f;
            if (output is { } playing) playing.Volume = volume;
        }
    }

    /// <summary>Gets the peak of the left channel of the last buffer (0 when nothing plays).</summary>
    public float PeakLeft => Playing && meter is { } m ? m.Left : 0f;

    /// <summary>Gets the peak of the right channel of the last buffer (the same as the left for a mono sound).</summary>
    public float PeakRight => Playing && meter is { } m ? m.Right : 0f;

    /// <summary>Gets the peak (0..1, the largest sample of any channel) of the last buffer that was played, or 0 when nothing plays.</summary>
    public float CurrentPeak => Playing && meter is { } m ? m.Peak : 0f;

    /// <summary>Gets the length of what is loaded.</summary>
    public TimeSpan Length => Volatile.Read(ref playing)?.Total ?? TimeSpan.Zero;

    /// <summary>Gets or sets where the playback is.</summary>
    public TimeSpan Position
    {
        get => Volatile.Read(ref playing)?.Played ?? TimeSpan.Zero;   // read every frame: never waits for the audio thread
        set => Volatile.Read(ref playing)?.SeekTo(value);
    }

    /// <summary>Plays a seekable WAV stream without taking ownership of it.</summary>
    /// <param name="wav">The take stream; the caller keeps it alive until playback stops.</param>
    /// <param name="from">Where to start.</param>
    public void Play(Stream wav, TimeSpan from)
    {
        ArgumentNullException.ThrowIfNull(wav);
        Stop();
        try
        {
            wav.Position = 0;
            reader = new WaveFileReader(new LeaveOpenStream(wav));
            PlaybackStream stream = new(reader, readerGate);
            stream.SeekTo(from);
            Volatile.Write(ref playing, stream);
            using (MMDevice device = AudioDevices.Open(DeviceId))
            {
                output = new WasapiOut(device, AudioClientShareMode.Shared, true, LatencyMs);
            }

            meter = null;
            try
            {
                meter = new PeakProvider(stream.ToSampleProvider());
            }
            catch (ArgumentException)
            {
                // A sample format the converters do not read: play it without a level.
            }

            if (meter is not null) output.Init(new SampleToWaveProvider(meter));
            else output.Init(stream);
            output.Volume = volume;
            output.Play();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    /// <summary>Plays again what is loaded, from where it stands.</summary>
    public void Resume() => output?.Play();

    /// <summary>Pauses (the position stays).</summary>
    public void Pause() => output?.Pause();

    /// <summary>Stops and lets go of the device.</summary>
    public void Stop()
    {
        output?.Stop();
        output?.Dispose();
        output = null;
        Volatile.Write(ref playing, null);
        lock (readerGate)   // the device has stopped: the audio thread no longer reads
        {
            reader?.Dispose();
            reader = null;
            meter = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();

    /// <summary>Passes the samples on unchanged and keeps the peak of each buffer that is read (read on the audio thread, shown on the UI thread).</summary>
    private sealed class PeakProvider(ISampleProvider source) : ISampleProvider
    {
        private float peak;
        private float left;
        private float right;

        public WaveFormat WaveFormat => source.WaveFormat;

        public float Peak => Volatile.Read(ref peak);

        public float Left => Volatile.Read(ref left);

        public float Right => Volatile.Read(ref right);

        public int Read(float[] buffer, int offset, int count)
        {
            int read = source.Read(buffer, offset, count);
            float max = 0, l = 0, r = 0;
            int channels = Math.Max(1, source.WaveFormat.Channels);
            for (int i = offset; i < offset + read; i++)
            {
                float a = Math.Abs(buffer[i]);
                if (a > max) max = a;
                if (channels == 1 || (i - offset) % channels == 0) l = Math.Max(l, a);   // interleaved: even samples are the left channel
                if (channels == 1 || (i - offset) % channels == 1) r = Math.Max(r, a);
            }

            Volatile.Write(ref peak, Math.Min(1f, max));
            Volatile.Write(ref left, Math.Min(1f, l));
            Volatile.Write(ref right, Math.Min(1f, r));
            return read;
        }
    }
}
