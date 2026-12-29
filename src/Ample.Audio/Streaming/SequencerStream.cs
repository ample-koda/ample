using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// What one channel of a sequencer gives at a frame: a 16-bit sample (the channel's clipped sum) or a wide sample at the 16-bit scale (ample 3), as the channel buffer of
/// Build holds it before the channel's gain and pan. Frames come in order; <see cref="Skip"/> starts again at another frame.
/// </summary>
internal abstract class SequenceSource
{
    /// <summary>Gets whether the source holds state that a skip does not rebuild (a Delay Llama channel).</summary>
    public virtual bool Stateful => false;

    public abstract int Narrow(long frame);

    public abstract double Wide(long frame);

    /// <summary>Starts again at <paramref name="frame"/> from what the notes give (the state of a stateful source is put back after it).</summary>
    /// <param name="frame">The frame.</param>
    public abstract void Skip(long frame);

    /// <summary>The state a skip does not rebuild.</summary>
    /// <returns>The values.</returns>
    public virtual long[] Save() => [];

    /// <summary>Puts the state back.</summary>
    /// <param name="values">What <see cref="Save"/> gave.</param>
    public virtual void Restore(long[] values)
    {
    }
}

/// <summary>A built-in tone note of a sequencer channel (<c>PlayTone</c>): a wave with a short attack and a release, its phase starting at the note's first step.</summary>
internal sealed class SequenceToneHit(string wave, int midi, int velocity, int start, int length, int rate, long level)
    : ToneHit(start, length + Math.Max(1, rate * 50 / 1000), midi)
{
    private readonly uint increment = FixedAudio.Increment(midi, rate);
    private readonly int attack = Math.Max(1, rate * 4 / 1000), release = Math.Max(1, rate * 50 / 1000);
    private readonly long amp = Math.Clamp(velocity, 1, 127) * level;
    private uint phase;

    private int Shape() => wave switch { "saw" => FixedAudio.Saw(phase), "triangle" => FixedAudio.Triangle(phase), _ => FixedAudio.Square(phase) };

    private long Envelope(int i) => i < attack ? (long)i * 32768 / attack : i < length ? 32768 : (long)(Total - i) * 32768 / release;

    protected override int Sample(int step)
    {
        phase += increment;
        return (int)(((Shape() * amp >> 15) * Envelope(step) / 32768) * 4);
    }

    protected override double SampleWide(int step)
    {
        phase += increment;
        return Shape() * (double)amp / 32768.0 * Envelope(step) / 32768.0 * 4;
    }

    protected override void Restart() => phase = 0;
}

/// <summary>The hits of a channel (tones, drum and loop samples, sample-set notes, strums): added at every frame in Build's order, each add clipped (the channel buffer's sum).</summary>
internal sealed class HitsSource : SequenceSource
{
    private readonly ToneHit[] hits;
    private readonly int[] order, on;
    private int active, next;

    public HitsSource(IReadOnlyList<ToneHit> list)
    {
        hits = [.. list];
        order = [.. Enumerable.Range(0, hits.Length).OrderBy(k => hits[k].Start).ThenBy(k => k)];
        on = new int[Math.Max(1, hits.Length)];
    }

    public override int Narrow(long frame)
    {
        Activate(frame);
        int sample = 0, kept = 0;
        for (int i = 0; i < active; i++)
        {
            ToneHit v = hits[on[i]];
            sample = FixedAudio.Clip(sample + v.Step());
            if (v.Steps < v.Total) on[kept++] = on[i];
        }

        active = kept;
        return sample;
    }

    public override double Wide(long frame)
    {
        Activate(frame);
        double sum = 0;
        int kept = 0;
        for (int i = 0; i < active; i++)
        {
            ToneHit v = hits[on[i]];
            sum += v.StepWide();
            if (v.Steps < v.Total) on[kept++] = on[i];
        }

        active = kept;
        return sum;
    }

    public override void Skip(long frame)
    {
        next = 0;
        active = 0;
        foreach (ToneHit h in hits) h.Reset();
    }

    // the hits that start now join the ones that sound, kept in the renderer's order; a hit that began before the frame is stepped up to it
    private void Activate(long at)
    {
        while (next < order.Length && hits[order[next]].Start <= at)
        {
            int k = order[next++];
            ToneHit v = hits[k];
            if (v.Start + v.Total <= at) continue;
            while (v.Start + v.Steps < at && v.Steps < v.Total) v.Step();
            if (v.Steps >= v.Total) continue;
            int place = active++;
            while (place > 0 && on[place - 1] > k)
            {
                on[place] = on[place - 1];
                place--;
            }

            on[place] = k;
        }
    }
}

/// <summary>A channel Build makes whole (a channel whose notes bend: the pitch bend works on the finished channel), made once off the audio thread.</summary>
internal sealed class BufferSource(short[]? narrow, double[]? wide) : SequenceSource
{
    public override int Narrow(long frame) => narrow is not null && frame < narrow.Length ? narrow[frame] : 0;

    public override double Wide(long frame) => wide is not null ? (frame < wide.Length ? wide[frame] : 0) : Narrow(frame);

    public override void Skip(long frame)
    {
    }
}

/// <summary>One soundfont render of a gm channel (its notes, or its drum notes), read a few hundred frames at a time from the twin of the gm block.</summary>
internal sealed class GmPart
{
    private const int Chunk = 256;
    private readonly SoundFontStream stream;
    private readonly bool floats;
    private readonly int[] ints = new int[2 * Chunk];
    private readonly float[] floatBuf = new float[2 * Chunk];
    private long from = -1, count;

    public GmPart(SoundFontStream stream)
    {
        this.stream = stream;
        floats = stream.GivesFloat;
    }

    public bool Stereo => stream.Channels == 2;

    private void Load(long frame)
    {
        if (frame >= from && frame < from + count) return;
        if (stream.Position != frame) stream.SkipTo(frame);
        int n = (int)Math.Max(0, Math.Min(Chunk, stream.LengthFrames - frame));
        from = frame;
        count = n;
        if (n == 0) return;
        if (floats) stream.RenderFloat(floatBuf.AsSpan(0, n * 2), n, 2);
        else stream.Render(ints.AsSpan(0, n * 2), n, 2);
    }

    public int Narrow(long frame, int side)
    {
        Load(frame);
        return frame >= from && frame < from + count ? (floats ? FloatTake.Round(floatBuf[(int)((frame - from) * 2) + side]) : ints[(int)((frame - from) * 2) + side]) : 0;
    }

    public double Wide(long frame, int side)
    {
        Load(frame);
        if (frame < from || frame >= from + count) return 0;
        int at = (int)((frame - from) * 2) + side;
        return floats ? floatBuf[at] * 32768.0 : ints[at];
    }
}

/// <summary>The gm parts of one channel, shared by the two passes (left and right file channels): the notes' render, then the drum hits added to it.</summary>
internal sealed class GmChannelSource(GmPart? notes, GmPart? drums)
{
    public bool Stereo => (notes?.Stereo ?? false) || (drums?.Stereo ?? false);

    public int Narrow(long frame, int side)
    {
        if (notes is null) return drums?.Narrow(frame, side) ?? 0;
        int a = notes.Narrow(frame, side);
        return drums is null ? a : FixedAudio.Clip((long)a + drums.Narrow(frame, side));
    }

    public double Wide(long frame, int side)
    {
        if (notes is null) return drums?.Wide(frame, side) ?? 0;
        double a = notes.Wide(frame, side);
        return drums is null ? a : a + drums.Wide(frame, side);
    }
}

/// <summary>A gm channel as one pass sees it: the left file channel (pass 1) or the right (pass 2).</summary>
internal sealed class GmPassSource(GmChannelSource shared, int side) : SequenceSource
{
    public override int Narrow(long frame) => shared.Narrow(frame, side);

    public override double Wide(long frame) => shared.Wide(frame, side);

    public override void Skip(long frame)
    {
    }
}

/// <summary>A Delay Llama channel: one voice stepped frame by frame (the channel's mono mix), shared by the two passes.</summary>
internal sealed class LlamaChannelSource(LlamaStream stream) : SequenceSource
{
    private long cached = -1;
    private double left, right;

    public override bool Stateful => true;

    private void Load(long frame)
    {
        if (frame == cached) return;
        (left, right) = stream.StepNext();
        cached = frame;
    }

    public override int Narrow(long frame)
    {
        Load(frame);
        return (short)Math.Clamp(Math.Round((left + right) / 2 * 32767), short.MinValue, short.MaxValue);
    }

    public override double Wide(long frame)
    {
        Load(frame);
        return (left + right) / 2 * 32768;
    }

    public override void Skip(long frame)
    {
        stream.SkipTo(frame);
        cached = -1;
    }

    public override long[] Save() => stream.SaveState();

    public override void Restore(long[] values) => stream.RestoreState(values);
}

/// <summary>A pass of a channel that reads the llama shared by both passes.</summary>
internal sealed class SharedSource(SequenceSource inner) : SequenceSource
{
    public override bool Stateful => false;

    public override int Narrow(long frame) => inner.Narrow(frame);

    public override double Wide(long frame) => inner.Wide(frame);

    public override void Skip(long frame)
    {
    }
}

/// <summary>One channel of a sequencer as the twin mixes it: what it gives in each pass, and its gain and pan as Build works them out (Q15, left and right).</summary>
internal sealed record SequenceChannelTwin(string Name, SequenceSource First, SequenceSource? Second, long Left, long Right);

/// <summary>
/// The streaming twin of a <c>sequencer</c> block (Fuse and Pulse): each channel plays live from what Build plays it from (its hits, its soundfont twin, its llama voice),
/// and the channels are summed at every frame in Build's order and arithmetic (the integer sum, or the double sum in ample 3, then the master gain). It gives the main
/// output (<c>mix</c>) or one lane. When a channel has stereo files Build plays the sequencer twice and joins the left of the first with the right of the second; so does this.
/// </summary>
internal sealed class SequencerStream : IRetunableInstrument, IFloatInstrument
{
    private readonly SequenceChannelTwin[] channels;
    private readonly bool stereoPass, floats;
    private readonly int master, lane;
    private readonly SequenceSource[] stateful;

    public SequencerStream(SequenceChannelTwin[] channels, bool stereoPass, bool floats, int master, int lane, long length)
    {
        this.channels = channels;
        this.stereoPass = stereoPass;
        this.floats = floats;
        this.master = master;
        this.lane = lane;
        LengthFrames = length;
        stateful = [.. channels.SelectMany(c => new[] { c.First, c.Second }).OfType<SequenceSource>().Where(s => s.Stateful).Distinct()];
    }

    public string BlockType => "sequencer";

    public int Channels => 2;

    public long LengthFrames { get; }

    public long Position { get; private set; }

    public bool GivesFloat => floats;

    public bool HasNoState => stateful.Length == 0;

    public bool NoteOn(int pitch, int velocity) => false;

    public void NoteOff(int pitch)
    {
    }

    public void Restart() => SkipTo(0);

    public bool SkipTo(long frame)
    {
        Position = Math.Clamp(frame, 0, LengthFrames);
        foreach (SequenceChannelTwin c in channels)
        {
            c.First.Skip(Position);
            c.Second?.Skip(Position);
        }

        return stateful.Length == 0 || Position == 0;
    }

    public long[] SaveState()
    {
        List<long> all = [];
        foreach (SequenceSource s in stateful)
        {
            long[] one = s.Save();
            all.Add(one.Length);
            all.AddRange(one);
        }

        return [.. all];
    }

    public void RestoreState(long[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        int at = 0;
        foreach (SequenceSource s in stateful)
        {
            int n = (int)values[at++];
            s.Restore(values[at..(at + n)]);
            at += n;
        }
    }

    public bool TakeOver(IStreamingInstrument playing)
    {
        if (playing is not SequencerStream old || old.lane != lane || old.floats != floats || old.LengthFrames != LengthFrames || Position != 0) return false;
        if (old.channels.Length != channels.Length || old.stereoPass != stereoPass || stateful.Length > 0 || old.stateful.Length > 0) return false;
        // the notes and files are the same: every channel starts again where the old twin is (a hit comes back from its age); what changed (the master gain, the pan) is the new twin's
        SkipTo(old.Position);
        return true;
    }

    public void Render(Span<int> interleaved, int frames, int channels)
    {
        if (floats)
        {
            Span<float> piece = stackalloc float[256 * Math.Max(1, channels)];
            for (int done = 0; done < frames;)
            {
                int n = Math.Min(256, frames - done);
                RenderFloat(piece[..(n * channels)], n, channels);
                for (int i = 0; i < n * channels; i++) interleaved[(done * channels) + i] = FloatTake.Round(piece[i]);
                done += n;
            }

            return;
        }

        for (int f = 0; f < frames; f++, Position++)
        {
            int sumLeft = 0, sumRight = 0;
            foreach (SequenceChannelTwin c in this.channels)
            {
                int first = c.First.Narrow(Position);
                int second = stereoPass ? c.Second!.Narrow(Position) : first;
                if (first != 0) sumLeft += (int)(first * c.Left >> 15);
                if (second != 0) sumRight += (int)(second * c.Right >> 15);
            }

            int l = FixedAudio.Clip((long)sumLeft * master >> 15), r = FixedAudio.Clip((long)sumRight * master >> 15);
            int at = f * channels;
            interleaved[at] = l;
            for (int ch = 1; ch < channels; ch++) interleaved[at + ch] = r;
        }
    }

    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        if (!floats) throw new InvalidOperationException("this twin gives no floats");
        for (int f = 0; f < frames; f++, Position++)
        {
            double sumLeft = 0, sumRight = 0;
            foreach (SequenceChannelTwin c in this.channels)
            {
                double first = c.First.Wide(Position);
                double second = stereoPass ? c.Second!.Wide(Position) : first;
                if (first != 0) sumLeft += first * (double)c.Left / 32768.0;
                if (second != 0) sumRight += second * (double)c.Right / 32768.0;
            }

            int at = f * channels;
            interleaved[at] = (float)(sumLeft * master / 32768.0 / 32768.0);
            float r = (float)(sumRight * master / 32768.0 / 32768.0);
            for (int ch = 1; ch < channels; ch++) interleaved[at + ch] = r;
        }
    }
}
