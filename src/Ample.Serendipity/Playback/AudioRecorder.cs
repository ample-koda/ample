using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// K4, record from the microphone (the web's <c>recorder.js</c>): the default capture device of the machine is written as a 16-bit WAV into a temporary file
/// while it records (nothing big is kept in memory), with the level of the newest buffer for a meter. A recording stops by itself after <see cref="MaxSeconds"/>.
/// The device comes from the machine, never from a project; the file goes into the project only through <see cref="FilePickerCopy"/>, after the person saves.
/// </summary>
public sealed class AudioRecorder : IDisposable, ISoundDevice
{
    /// <summary>Initializes a new instance of the <see cref="AudioRecorder"/> class.</summary>
    public AudioRecorder() => StudioActivity.Shared.Add(this);

    /// <summary>The longest recording, in seconds (30 minutes).</summary>
    public const int MaxSeconds = 30 * 60;

    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");   // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT
    private readonly object gate = new();
    private WasapiCapture? capture;
    private WaveFileWriter? writer;
    private long frames;
    private int rate;
    private float level;

    /// <summary>Gets the temporary WAV file of the last recording, or null.</summary>
    public string? TempFile { get; private set; }

    /// <summary>Gets whether it records now.</summary>
    public bool Recording { get; private set; }

    /// <inheritdoc/>
    bool ISoundDevice.Sounding => Recording;

    /// <summary>Gets the seconds recorded.</summary>
    public double Seconds
    {
        get
        {
            lock (gate) return rate > 0 ? frames / (double)rate : 0;
        }
    }

    /// <summary>Gets the peak level of the newest buffer, 0 to 1 (for the meter).</summary>
    public float Level => Volatile.Read(ref level);

    /// <summary>Gets why the last start failed, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Raised when the recording stopped by itself (the cap, the device went away), on the capture's thread.</summary>
    public event Action? StoppedByItself;

    /// <summary>A 32-bit float buffer as samples, or a 16-bit buffer as samples (the two formats shared mode gives); empty for another format.</summary>
    /// <param name="format">The capture format.</param>
    /// <param name="data">The bytes of the buffer.</param>
    /// <returns>The samples, -1 to 1.</returns>
    public static float[] Samples(WaveFormat format, ReadOnlySpan<byte> data)
    {
        ArgumentNullException.ThrowIfNull(format);
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat
            || format is WaveFormatExtensible ext && ext.SubFormat == FloatSubtype;
        if (isFloat && format.BitsPerSample == 32) return System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(data).ToArray();
        if (format.BitsPerSample == 16)
        {
            ReadOnlySpan<short> shorts = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(data);
            float[] result = new float[shorts.Length];
            for (int i = 0; i < shorts.Length; i++) result[i] = shorts[i] / 32768f;
            return result;
        }

        return [];
    }

    /// <summary>Starts recording from the default capture device into a new temporary file; false with <see cref="Problem"/> when there is no device.</summary>
    /// <returns>True when it records.</returns>
    public bool Start()
    {
        Stop();
        DeleteTemp();
        Problem = null;
        try
        {
            capture = new WasapiCapture(new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications), true, 20);
            WaveFormat format = capture.WaveFormat;
            int channels = Math.Clamp(format.Channels, 1, 2);
            rate = format.SampleRate;
            TempFile = Path.Combine(Path.GetTempPath(), "ample-recording-" + Guid.NewGuid().ToString("N") + ".wav");   // security-ok: our own name in the temp folder
            writer = new WaveFileWriter(TempFile, new WaveFormat(rate, 16, channels));
            frames = 0;
            capture.DataAvailable += (_, e) => Take(format, channels, e.Buffer.AsSpan(0, e.BytesRecorded));
            capture.RecordingStopped += (_, _) =>
            {
                if (Recording) StoppedByItself?.Invoke();
            };
            capture.StartRecording();
            Recording = true;
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            Problem = "No microphone could be opened: " + ex.Message;
            Stop();
            return false;
        }
    }

    /// <summary>Stops recording; the temporary file stays until <see cref="Dispose"/> or the next start.</summary>
    public void Stop()
    {
        Recording = false;
        try
        {
            capture?.StopRecording();
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // the device went away: nothing more to stop
        }

        capture?.Dispose();
        capture = null;
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Stop();
        DeleteTemp();
    }

    // the capture thread: the first channels as 16-bit samples into the file, the peak for the meter, the cap
    private void Take(WaveFormat format, int channels, ReadOnlySpan<byte> data)
    {
        float[] samples = Samples(format, data);
        int inChannels = Math.Max(1, format.Channels);
        int count = samples.Length / inChannels;
        if (count == 0) return;
        byte[] pcm = new byte[count * channels * 2];
        float peak = 0;
        for (int f = 0; f < count; f++)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                float s = Math.Clamp(samples[(f * inChannels) + ch], -1f, 1f);
                peak = Math.Max(peak, Math.Abs(s));
                short v = (short)Math.Round(s * 32767f);
                int at = ((f * channels) + ch) * 2;
                pcm[at] = (byte)v;
                pcm[at + 1] = (byte)(v >> 8);
            }
        }

        Volatile.Write(ref level, peak);
        bool full;
        lock (gate)
        {
            if (writer is null) return;
            writer.Write(pcm, 0, pcm.Length);
            frames += count;
            full = frames >= (long)MaxSeconds * rate;
        }

        if (full && Recording)
        {
            Recording = false;
            StoppedByItself?.Invoke();
        }
    }

    private void DeleteTemp()
    {
        if (TempFile is not { } temp) return;
        TempFile = null;
        try
        {
            File.Delete(temp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temporary file that stays is cleaned by the system
        }
    }
}
