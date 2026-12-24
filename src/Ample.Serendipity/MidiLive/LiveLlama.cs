using Ample.Audio.Live;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The Delay Llama of a song under the keys (plan M25, round 2): the voice its own window plays (<see cref="LlamaStream"/>), with the values of the block. It sings one
/// line: a new key takes the voice over, with the glide of the block.
/// </summary>
internal sealed class LiveLlama : LiveEngine
{
    private readonly LlamaStream stream;
    private readonly float[] left = new float[Piece], right = new float[Piece];
    private readonly LlamaSettings settings;
    private readonly int tail;   // the frames it is heard after the last key: the release and the echo
    private int quiet;
    private double low, gain = 1;
    private double lowRight;
    private double phase;
    private int wheel, press, channelNow = 1, pitchNow = -1;

    /// <summary>Initializes a new instance of the <see cref="LiveLlama"/> class.</summary>
    /// <param name="settings">The values of the block.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="ticksPerSecond">The ticks of a second; 0 for the clock of the machine.</param>
    public LiveLlama(LlamaSettings settings, int rate, long ticksPerSecond = 0)
        : base(rate, ticksPerSecond)
    {
        this.settings = settings;
        stream = new LlamaStream(Rate);
        stream.Apply(settings);
        tail = (int)(Rate * ((settings.ReleaseMs / 1000) + (settings.Echo > 0 ? 3 : 0.1)));
        quiet = tail;
    }

    /// <inheritdoc/>
    protected override void Start(int channel, int pitch, int velocity)
    {
        (channelNow, pitchNow, quiet) = (channel, pitch, 0);
        stream.NoteOn(pitch, velocity);
    }

    /// <inheritdoc/>
    protected override void LetGo(int channel, int pitch) => stream.NoteOff(pitch);

    /// <inheritdoc/>
    protected override void Moved(int channel, int controller, int value)
    {
        if (controller == 1) wheel = value;
        else if (controller is 120 or 123) stream.AllOff();
        else if (controller == 121) wheel = press = 0;
    }

    /// <inheritdoc/>
    protected override void PressedSound(int channel, int pitch, int value) => press = value;

    /// <inheritdoc/>
    protected override void Rest()
    {
        wheel = press = 0;
        stream.AllOff();
    }

    /// <inheritdoc/>
    protected override void Mix(Span<float> interleaved, int frames, int channels)
    {
        if (stream.Held > 0) quiet = 0;
        else if (quiet >= tail) return;
        else quiet += frames;
        LivePressure mode = Pressure;
        int pressed = pitchNow < 0 ? 0 : PressureOf(channelNow, pitchNow);
        // its own vibrato comes with the block; the wheel sways the pitch on top of that
        phase = (phase + (LiveExpression.VibratoHz * frames / Rate)) % 1;
        double sway = LiveExpression.Vibrato(LiveExpression.VibratoDepth(Math.Max(wheel, press)), phase);
        double wide = Math.Log2(RatioOf(channelNow)) * 12;
        stream.Bend(wide + sway + (mode == LivePressure.Pitch ? LiveExpression.PressureBend(pressed) : 0));
        stream.Render(left.AsSpan(0, frames), right.AsSpan(0, frames));
        double to = mode == LivePressure.Volume ? LiveExpression.PressureGain(pressed) : 1, slope = (to - gain) / frames;
        double open = mode == LivePressure.Filter ? LiveExpression.PressureLowPass(pressed) : 1;
        for (int i = 0; i < frames; i++)
        {
            gain += slope;
            low += (left[i] - low) * open;
            lowRight += (right[i] - lowRight) * open;
            Add(interleaved, i * channels, channels, low * gain, lowRight * gain);
        }
    }

    /// <inheritdoc/>
    protected override int Count() => stream.Held > 0 || quiet < tail ? 1 : 0;
}
