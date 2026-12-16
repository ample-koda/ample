using System.Text;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The voices of an mda instrument (mda-epiano, mda-dx10) that step frame by frame and keep their state between calls: the one engine both the build's renderer
/// and the streaming twin run, so the twin is the take bit for bit.
/// </summary>
internal interface IMdaVoices
{
    /// <summary>Gets the frame the next <see cref="Render"/> starts at.</summary>
    long Position { get; }

    /// <summary>Gets the notes as (start, held, pitch, velocity), for the key of a bar.</summary>
    IReadOnlyList<(long Start, long Held, int Pitch, int Velocity)> Notes { get; }

    /// <summary>Renders the next frames (as many as <paramref name="left"/> holds) into float channels.</summary>
    /// <param name="left">The left channel.</param>
    /// <param name="right">The right channel (the same values for a mono instrument).</param>
    void Render(Span<float> left, Span<float> right);

    /// <summary>Every voice silent at frame 0 of the take, or at <paramref name="frame"/> with the state of frame 0 (a saved state must follow for exact frames).</summary>
    /// <param name="frame">The frame.</param>
    void Seek(long frame);

    /// <summary>Gets the state at <see cref="Position"/>: the voices, the filters and the LFO, as bits.</summary>
    /// <returns>The values.</returns>
    long[] Save();

    /// <summary>A note played live (a keyboard while the song plays): it starts, or with velocity 0 ends, at the next frame rendered.</summary>
    /// <param name="note">The MIDI note.</param>
    /// <param name="velocity">1-127, or 0 for the end of the note.</param>
    /// <returns>False when the queue of live notes is full.</returns>
    bool Live(int note, int velocity);

    /// <summary>Puts back a state that <see cref="Save"/> gave.</summary>
    /// <param name="values">The values.</param>
    void Load(long[] values);
}

/// <summary>
/// The streaming twin of an mda instrument (Pulse): its <see cref="IMdaVoices"/> buffer by buffer, the floats turned into the take's integers as the renderer does
/// (times the gain, rounded away from zero, clipped). The voices, filters and LFO are the state (<see cref="SaveState"/>): a start inside the take needs it, so
/// <see cref="SkipTo"/> says false except at the first frame, as the Delay Llama's twin.
/// </summary>
internal sealed class MdaStream : ISeekableInstrument, IWindowedInstrument, IFloatInstrument
{
    private const int Chunk = 512;
    private readonly IMdaVoices? voices;
    private readonly double gain;
    private readonly bool floats;   // ample 3: the build writes the take as floats (InstrumentFloat), x * gain / 32768 with no clip
    private readonly float[] left = new float[Chunk], right = new float[Chunk];
    private readonly string blockText;

    /// <summary>Initializes a new instance of the <see cref="MdaStream"/> class.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="voices">The voices, or null for a block that is off (silence).</param>
    /// <param name="gain">The factor from float to the take's integers.</param>
    /// <param name="length">The frames of the take.</param>
    /// <param name="stereo">Whether the take has two different channels.</param>
    /// <param name="blockText">What the block's values are, for the key of a bar.</param>
    /// <param name="floats">Whether the take is float (ample 3, <see cref="InstrumentFloat"/>): the twin gives the same floats.</param>
    public MdaStream(string type, IMdaVoices? voices, double gain, long length, bool stereo, string blockText, bool floats = false)
    {
        this.floats = floats;
        BlockType = type;
        this.voices = voices;
        this.gain = gain;
        LengthFrames = length;
        Channels = stereo ? 2 : 1;
        this.blockText = blockText;
    }

    /// <inheritdoc/>
    public string BlockType { get; }

    /// <inheritdoc/>
    public int Channels { get; }

    /// <inheritdoc/>
    public long LengthFrames { get; }

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity) => voices?.Live(Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127)) ?? false;

    /// <inheritdoc/>
    public void NoteOff(int pitch) => voices?.Live(Math.Clamp(pitch, 0, 127), 0);

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        voices?.Seek(frame);
        Position = frame;
        return frame == 0 || voices is null;
    }

    /// <inheritdoc/>
    public bool GivesFloat => floats;

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        if (!floats) throw new InvalidOperationException("this twin gives no floats");
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            int sounding = voices is null ? 0 : (int)Math.Clamp(LengthFrames - Position, 0, n);
            if (sounding > 0) voices!.Render(left.AsSpan(0, sounding), right.AsSpan(0, sounding));
            for (int f = 0; f < n; f++)
            {
                int at = (done + f) * channels;
                float l = 0, r = 0;
                if (f < sounding)
                {
                    l = InstrumentFloat.Sample(left[f], gain);
                    r = InstrumentFloat.Sample(right[f], gain);
                }

                interleaved[at] = l;
                for (int c = 1; c < channels; c++) interleaved[at + c] = c == 1 ? r : l;
            }

            Position += n;
            done += n;
        }
    }

    // the 16-bit step a 16-bit reader gets from the float take (FloatTake.Round), a few hundred frames at a time
    private void RenderRounded(Span<int> interleaved, int frames, int channels)
    {
        Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
        for (int done = 0; done < frames;)
        {
            int n = Math.Min(256, frames - done);
            RenderFloat(piece[..(n * channels)], n, channels);
            for (int k = 0; k < n * channels; k++) interleaved[(done * channels) + k] = FloatTake.Round(piece[k]);
            done += n;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        if (floats)
        {
            RenderRounded(interleaved, frames, channels);
            return;
        }

        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            int sounding = voices is null ? 0 : (int)Math.Clamp(LengthFrames - Position, 0, n);
            if (sounding > 0) voices!.Render(left.AsSpan(0, sounding), right.AsSpan(0, sounding));
            for (int f = 0; f < n; f++)
            {
                int at = (done + f) * channels;
                int l = 0, r = 0;
                if (f < sounding)
                {
                    l = FixedAudio.Clip((int)Math.Round(left[f] * gain, MidpointRounding.AwayFromZero));
                    r = FixedAudio.Clip((int)Math.Round(right[f] * gain, MidpointRounding.AwayFromZero));
                }

                interleaved[at] = l;
                for (int c = 1; c < channels; c++) interleaved[at + c] = c == 1 ? r : l;
            }

            Position += n;
            done += n;
        }
    }

    /// <inheritdoc/>
    public long[] SaveState() => voices?.Save() ?? [];

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        voices?.Load(values);
    }

    /// <inheritdoc/>
    public string Window(long from, long to, int bar)
    {
        // the state at the bar line carries everything before it; the bar reads the block's values and the notes that start or are let go in it
        StringBuilder sb = new(BlockType);
        sb.Append('|').Append(blockText).Append('|');
        foreach ((long start, long held, int pitch, int velocity) in voices?.Notes ?? [])
        {
            long end = start + Math.Max(1, held);
            if ((start >= from && start < to) || (end >= from && end < to)) sb.Append(start).Append(',').Append(held).Append(',').Append(pitch).Append(',').Append(velocity).Append(';');
        }

        return sb.ToString();
    }
}
