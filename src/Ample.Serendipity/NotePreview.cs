using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Ample.Serendipity;

/// <summary>
/// Plays a short tone for a pitch at once (the piano roll's preview of a key or a note). A mixer that is always running plays as one voice of the
/// shared output (Playback.StudioAudioOutput); every note is a small sample provider added to it, so several notes can sound at the same time. It is only a
/// preview, not a render: nothing here has to give the same bytes on every machine. One shared instance, closed when the application exits.
/// </summary>
public sealed class NotePreview : IDisposable
{
    private const int MaxVoices = 24;
    private const double Seconds = 0.3;

    private static readonly Lazy<NotePreview> SharedInstance = new(Create);

    private readonly object gate = new();
    private Playback.IAudioVoice? voice;
    private MixingSampleProvider? mixer;
    private bool failed;
    private int voices;
    private bool disposed;

    private NotePreview()
    {
    }

    /// <summary>Gets the one preview of the application (made on first use, disposed when the application exits).</summary>
    public static NotePreview Shared => SharedInstance.Value;

    /// <summary>Gets or sets the id of the device to play on (empty: the default device); it is used when the preview output is opened next.</summary>
    public string DeviceId { get; set; } = AudioDevices.Default;

    /// <summary>Plays a tone of about 300 ms for a MIDI pitch. A device that cannot be opened turns the preview off without an error.</summary>
    /// <param name="pitch">The MIDI pitch (0-127).</param>
    /// <param name="velocity">How loud (1-127).</param>
    public void Play(int pitch, int velocity) => Play(pitch, velocity, Seconds);

    /// <summary>Plays the tone for a MIDI pitch for a length (the fallback sound of a note that no instrument plays; twin: web/lib/preview-tone.mjs).</summary>
    /// <param name="pitch">The MIDI pitch (0-127).</param>
    /// <param name="velocity">How loud (1-127).</param>
    /// <param name="seconds">How long, 0.05 to 30 seconds.</param>
    public void Play(int pitch, int velocity, double seconds)
    {
        seconds = double.IsFinite(seconds) ? Math.Clamp(seconds, 0.05, 30) : Seconds;
        lock (gate)
        {
            if (disposed || failed) return;
            try
            {
                if (!Open()) return;
                if (Volatile.Read(ref voices) >= MaxVoices) return;
                Interlocked.Increment(ref voices);
                mixer!.AddMixerInput(ToneOf(mixer.WaveFormat, pitch, velocity, seconds));
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NAudio.MmException)
            {
                failed = true;   // no sound device (or it went away): the preview stays silent from now on
                CloseOutput();
            }
        }
    }

    /// <summary>
    /// Plays a rendered note (a WAV, for example the General MIDI sound of the roll's instrument) through the same mixer: converted to the device's rate and channels. A WAV
    /// that does not read plays the simple tone instead.
    /// </summary>
    /// <param name="wav">The WAV bytes.</param>
    /// <param name="pitch">The pitch (for the tone when the WAV cannot be played).</param>
    /// <param name="velocity">How loud (1-127).</param>
    public void PlaySound(byte[] wav, int pitch, int velocity)
    {
        ArgumentNullException.ThrowIfNull(wav);
        lock (gate)
        {
            if (disposed || failed) return;
            try
            {
                if (!Open()) return;
                if (Volatile.Read(ref voices) >= MaxVoices) return;
                ISampleProvider sound = new WaveFileReader(new MemoryStream(wav, writable: false)).ToSampleProvider();
                WaveFormat target = mixer!.WaveFormat;
                if (sound.WaveFormat.Channels == 2 && target.Channels == 1) sound = new StereoToMonoSampleProvider(sound);
                if (sound.WaveFormat.Channels == 1 && target.Channels >= 2) sound = new MonoToStereoSampleProvider(sound);
                if (sound.WaveFormat.SampleRate != target.SampleRate) sound = new WdlResamplingSampleProvider(sound, target.SampleRate);
                if (sound.WaveFormat.Channels != target.Channels)
                {
                    Play(pitch, velocity);   // a device with more than two channels: the tone, which fills every channel
                    return;
                }

                Interlocked.Increment(ref voices);
                mixer.AddMixerInput(new VolumeSampleProvider(sound) { Volume = (float)(0.9 * Math.Clamp(velocity, 1, 127) / 127.0) });
            }
            catch (Exception ex) when (ex is FormatException or EndOfStreamException or InvalidDataException or ArgumentException)
            {
                Play(pitch, velocity);   // a WAV that does not read: the simple tone
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NAudio.MmException)
            {
                failed = true;
                CloseOutput();
            }
        }
    }

    /// <summary>Stops every note and sound of the preview at once (Stop of the hover of a value; one audition at a time).</summary>
    public void StopAll()
    {
        lock (gate)
        {
            if (mixer is null) return;
            mixer.RemoveAllMixerInputs();
            voices = 0;
        }
    }

    /// <summary>The name of the voice the preview plays on, so a listener of the output can tell it from the song.</summary>
    public const string VoiceName = "note preview";

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            CloseOutput();
        }
    }

    private static NotePreview Create()
    {
        NotePreview preview = new();
        if (Application.Current is { } app)
        {
            // the first use can come from another thread than the App's (a test's WPF thread): the hook goes on through the App's own dispatcher
            void Hook() => app.Exit += (_, _) => preview.Dispose();
            if (app.Dispatcher.CheckAccess()) Hook();
            else app.Dispatcher.BeginInvoke(Hook);
        }
        return preview;
    }

    private bool Open()
    {
        if (voice is not null && mixer is not null)
        {
            if (!Playback.StudioAudioOutput.Shared.Add(voice)) throw new InvalidOperationException("No sound device.");   // the output closed meanwhile: open it again
            return true;
        }

        // the preview plays on the one output of the Studio (Z2), as a voice that reads this mixer
        (int rate, int channels) = Playback.StudioAudioOutput.Shared.ProbeFormat();
        mixer = new MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(rate, channels)) { ReadFully = true };
        voices = 0;
        mixer.MixerInputEnded += (_, _) => Interlocked.Decrement(ref voices);
        voice = new MixerVoice(mixer);
        Playback.StudioAudioOutput.Shared.DeviceId = DeviceId;
        if (!Playback.StudioAudioOutput.Shared.Add(voice)) throw new InvalidOperationException("No sound device.");
        return true;
    }

    private void CloseOutput()
    {
        if (voice is not null) Playback.StudioAudioOutput.Shared.Remove(voice);
        voice = null;
        mixer = null;
    }

    /// <summary>The mixer of the preview notes as one voice of the shared output.</summary>
    private sealed class MixerVoice(MixingSampleProvider mix) : Playback.IAudioVoice
    {
        private float[] scratch = new float[16384 * mix.WaveFormat.Channels];

        public string Name => VoiceName;

        public bool Render(Span<float> interleaved, int frames)
        {
            int count = frames * mix.WaveFormat.Channels;
            if (scratch.Length < count) scratch = new float[count];
            int read = mix.Read(scratch, 0, count);
            for (int i = 0; i < read && i < interleaved.Length; i++) interleaved[i] += scratch[i];
            return true;
        }
    }

    /// <summary>The tone of a pitch as it is played.</summary>
    /// <param name="format">The format of the output.</param>
    /// <param name="pitch">The MIDI pitch (0-127).</param>
    /// <param name="velocity">How loud (1-127).</param>
    /// <param name="seconds">How long.</param>
    /// <returns>The sound.</returns>
    internal static ISampleProvider ToneOf(WaveFormat format, int pitch, int velocity, double seconds) =>
        new Tone(format, 440.0 * Math.Pow(2, (Math.Clamp(pitch, 0, 127) - 69) / 12.0), (float)(0.18 * Math.Clamp(velocity, 1, 127) / 127.0), Math.Clamp(seconds, 0.05, 30));

    /// <summary>One preview note: a sine with a little of its octave, a 5 ms attack and a decay to silence at the end. It ends by returning fewer samples.</summary>
    private sealed class Tone : ISampleProvider
    {
        private readonly double step;
        private readonly float level;
        private readonly int length;
        private readonly int attack;
        private readonly int channels;
        private double phase;
        private int at;

        public Tone(WaveFormat format, double frequency, float level, double seconds)
        {
            WaveFormat = format;
            channels = format.Channels;
            step = 2 * Math.PI * frequency / format.SampleRate;
            this.level = level;
            length = Math.Max(1, (int)(seconds * format.SampleRate));
            attack = Math.Max(1, format.SampleRate / 200);
        }

        public WaveFormat WaveFormat { get; }

        public int Read(float[] buffer, int offset, int count)
        {
            int frames = Math.Min(count / channels, length - at);
            if (frames <= 0) return 0;
            int written = 0;
            for (int f = 0; f < frames; f++, at++)
            {
                double envelope = at < attack ? at / (double)attack : Square(1.0 - ((at - attack) / (double)Math.Max(1, length - attack)));
                float sample = (float)(level * envelope * (Math.Sin(phase) + (0.25 * Math.Sin(2 * phase))));
                phase += step;
                if (phase > 2 * Math.PI) phase -= 2 * Math.PI;
                for (int c = 0; c < channels; c++) buffer[offset + written++] = sample;
            }

            return written;
        }

        private static double Square(double x) => x * x;
    }
}
