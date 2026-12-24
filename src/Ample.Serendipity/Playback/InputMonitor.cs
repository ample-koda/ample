using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>
/// Monitoring with low latency (W37): the sound of an input (a microphone, a line in) goes straight to the output, beside the graph and without its latency;
/// a single-writer single-reader ring between the capture thread and the audio thread, with a small fixed delay so a late capture buffer does not click.
/// </summary>
public sealed class InputMonitor : IAudioVoice, IDisposable, ISoundDevice
{
    private readonly float[] ring;
    private readonly int channels;
    private readonly int lead;
    private WasapiCapture? capture;
    private long written;
    private long read;
    private bool started;

    /// <summary>Initializes a new instance of the <see cref="InputMonitor"/> class (no device yet: <see cref="Start"/> opens one; a test writes with <see cref="Write"/>).</summary>
    /// <param name="channels">The channels of the output.</param>
    /// <param name="rate">The rate of the output.</param>
    /// <param name="leadMs">The delay kept between capture and output.</param>
    public InputMonitor(int channels, int rate, int leadMs = 10)
    {
        this.channels = Math.Max(1, channels);
        ring = new float[rate * this.channels];   // one second
        lead = Math.Max(1, leadMs) * rate / 1000;
        StudioActivity.Shared.Add(this);
    }

    /// <inheritdoc/>
    bool ISoundDevice.Sounding => capture is not null;

    /// <inheritdoc/>
    public string Name => "input monitor";

    /// <summary>Gets or sets the gain of the monitored sound (0 to 1).</summary>
    public float Gain { get; set; } = 1f;

    /// <summary>Gets the frames that came too late or were dropped.</summary>
    public long Dropouts { get; private set; }

    /// <summary>The GUID of the float subtype of a WAVE_FORMAT_EXTENSIBLE (KSDATAFORMAT_SUBTYPE_IEEE_FLOAT).</summary>
    private static readonly Guid FloatSubtype = new("00000003-0000-0010-8000-00aa00389b71");

    /// <summary>
    /// Whether a capture format is 32-bit float, the only one the monitor reads (Z73: an Extensible format was taken as float whatever its subtype, so a
    /// 16- or 24-bit PCM device was read as floats and gave noise).
    /// </summary>
    /// <param name="format">The capture format.</param>
    /// <returns>True for IEEE float at 32 bits, plain or Extensible.</returns>
    public static bool IsFloat32(WaveFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        if (format.BitsPerSample != 32) return false;
        if (format.Encoding == WaveFormatEncoding.IeeeFloat) return true;
        return format is WaveFormatExtensible extensible && extensible.SubFormat == FloatSubtype;
    }

    /// <summary>Opens the default capture device of the machine (shared mode); false when there is none or its format is not the output's.</summary>
    /// <param name="rate">The rate of the output.</param>
    /// <returns>True when it captures.</returns>
    public bool Start(int rate)
    {
        try
        {
            capture = new WasapiCapture(new MMDeviceEnumerator().GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications), true, 10);
            if (capture.WaveFormat.SampleRate != rate || !IsFloat32(capture.WaveFormat))
            {
                capture.Dispose();
                capture = null;
                return false;   // a resampling monitor would add the latency it is meant to avoid
            }

            int inChannels = capture.WaveFormat.Channels;
            capture.DataAvailable += (_, e) =>
            {
                ReadOnlySpan<float> data = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded));
                Write(data, inChannels);
            };
            capture.StartRecording();
            return true;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            capture = null;
            return false;
        }
    }

    /// <summary>Adds captured frames (the capture thread; a test calls it directly).</summary>
    /// <param name="data">Interleaved samples.</param>
    /// <param name="inChannels">Their channels.</param>
    public void Write(ReadOnlySpan<float> data, int inChannels)
    {
        int frames = data.Length / Math.Max(1, inChannels);
        long w = Interlocked.Read(ref written);
        for (int f = 0; f < frames; f++, w++)
        {
            int at = (int)(w % (ring.Length / channels)) * channels;
            for (int ch = 0; ch < channels; ch++) ring[at + ch] = data[(f * inChannels) + Math.Min(ch, inChannels - 1)];
        }

        Interlocked.Exchange(ref written, w);
    }

    /// <inheritdoc/>
    public bool Render(Span<float> interleaved, int frames)
    {
        long w = Interlocked.Read(ref written), size = ring.Length / channels;
        if (!started)
        {
            if (w < lead) return true;   // the delay fills first
            read = w - lead;
            started = true;
        }

        if (w - read > size - frames)
        {
            Dropouts += w - read - lead;   // the output fell a second behind: jump to the kept delay
            read = w - lead;
        }

        float g = Gain;
        for (int f = 0; f < frames; f++, read++)
        {
            if (read >= w)
            {
                Dropouts += frames - f;   // the capture came late: silence for the rest of this buffer
                break;
            }

            int at = (int)(read % size) * channels;
            for (int ch = 0; ch < channels; ch++) interleaved[(f * channels) + ch] += ring[at + ch] * g;
        }

        return true;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        capture?.StopRecording();
        capture?.Dispose();
        capture = null;
    }
}
