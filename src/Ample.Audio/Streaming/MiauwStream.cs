using System.Collections.Concurrent;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// The cat as a stream (Fuse and Pulse): the very <see cref="Miauw"/> of <see cref="MiauwRenderer"/>, rendered a small chunk at a time between the same note
/// events, so the samples are the take's bit for bit (16 bit: the build's rounding; ample 3: the floats of the take). <see cref="Miauw.Render(double[], double[], int, int, int)"/>
/// is the build's loop with its output moved, and the cat keeps its whole state (voices, filters, random stream, chorus line) between chunks, so the size of a chunk changes
/// nothing. The curves are made once when the twin is made (<see cref="MiauwRenderer.MakeCat"/>). A seek is exact once the saved states are made (<see cref="ExactSeek"/>: a worker plays the
/// take once and keeps the complete state every <see cref="CheckpointEvery"/> frames; a seek restores the last one and replays the rest). Before that, a seek to another frame than the first
/// starts the cat fresh with the notes that cover the frame started again and says false (<see cref="SkipTo"/>): approximate, and a caller that needs the take's state plays from the start.
/// A live note joins the next chunk. The audio thread allocates nothing: the cat's voices, the event list and the chunk buffers are made when the twin is made.
/// </summary>
internal sealed class MiauwStream : ISeekableInstrument, IFloatInstrument, IDisposable
{
    /// <summary>The most memory the curves of one twin may take (11 curves at most, a double per frame each); more plays the take.</summary>
    internal const long CurveBudgetBytes = 192L * 1024 * 1024;

    private const int Chunk = 512;

    private readonly RenderRequest request;
    private readonly Miauw cat;
    private readonly int length;
    private readonly bool stereo;
    private readonly int[] at;   // the frame each event is applied at, as Build clamps it (never before the one before)
    private readonly bool[] on;
    private readonly int[] note;
    private readonly int[] velocity;
    private readonly double[] left = new double[Chunk];
    private readonly double[] right = new double[Chunk];
    private readonly bool[] sounding = new bool[128];
    private readonly int[] soundingVelocity = new int[128];
    private readonly ConcurrentQueue<(int Pitch, int Velocity)> live = new();
    private int next;

    private MiauwStream(RenderRequest request, Miauw cat, List<(int At, bool On, int Note, int Velocity)> events, int length)
    {
        this.request = request;
        this.cat = cat;
        this.length = length;
        at = new int[events.Count];
        on = new bool[events.Count];
        note = new int[events.Count];
        velocity = new int[events.Count];
        int done = 0;
        for (int k = 0; k < events.Count; k++)
        {
            // Build: when = Clamp(at, done, length); done = when
            done = Math.Clamp(events[k].At, done, length);
            at[k] = done;
            on[k] = events[k].On;
            note[k] = events[k].Note;
            velocity[k] = events[k].Velocity;
        }

        // the take is mono when the sound is the same on both sides: no chorus, or no note at all
        stereo = cat.IsStereo && on.Contains(true);
        cat.Freeze();
        // a seek is exact from a saved state: a worker plays the take once beside the cat and saves its COMPLETE state every CheckpointEvery frames
        // one shared worker, newest twins first, at most MiauwCheckpointWorker.MaxPending waiting: a rapid run of edits never piles up replay threads, and a twin
        // nobody holds any more (its box is collected) is dropped, also half way through
        MiauwCheckpointWorker.Enqueue(new MiauwCheckpointWorker.Job(new WeakReference<Box>(box), cat, at, on, note, velocity, length));
    }

    /// <summary>The saved states of one twin: the worker writes them, the twin reads them; the worker holds it weakly.</summary>
    internal sealed class Box
    {
        internal volatile Checkpoint[]? Made;
        internal volatile bool Stopped;
    }

    private readonly Box box = new();

    /// <summary>The frames between two saved states: a seek replays at most this many frames (MiauwTwinTests measures it).</summary>
    internal const int CheckpointEvery = 8192;

    internal sealed record Checkpoint(int Next, Miauw.State State);

    /// <summary>Gets a value indicating whether a seek to any frame is exact (the saved states are made); before that a seek to another frame than the first is approximate.</summary>
    public bool ExactSeek => box.Made is not null;

    /// <summary>Ends the work on the saved states (nobody has to call it: a twin that is no longer referenced ends it too).</summary>
    public void Dispose() => box.Stopped = true;

    private void Advance(Miauw c, ref int index, long from, long end, double[] l, double[] r) => MiauwCheckpointWorker.Advance(c, at, on, note, velocity, ref index, from, end, l, r);

    /// <summary>Why a miauw block plays its take, or null: a control or a second input is worked out by Build before the block renders.</summary>
    /// <param name="block">The block.</param>
    /// <returns>A short reason, or null.</returns>
    public static string? TakeReason(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.ControlRefs.Count > 0) return "a value is a control: Build works it out before the block renders";
        if (block.Froms.Any(f => !f.Disabled && f.Input != "notes")) return "it reads an input other than its notes";
        return block.Parameters.Any(p => p.Value.TrimStart().Trim('"').StartsWith(ControlBinding.Prefix, StringComparison.Ordinal))
            ? "a value is a control: Build works it out before the block renders"
            : null;
    }

    /// <summary>Makes the twin of a miauw block, or null when it plays its take (a control, another input, an off block, curves past the memory budget, a malformed curve).</summary>
    /// <param name="request">The block as the twin's device runs it.</param>
    /// <param name="length">The frames of the take.</param>
    /// <returns>The stream, or null.</returns>
    public static MiauwStream? Of(RenderRequest request, long length)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TakeReason(request.Block) is not null || length is <= 0 or > int.MaxValue) return null;
        if (MiauwRenderer.Text(request, "enabled").Trim().Trim('"') == "off") return null;   // Build writes silence: the take plays it
        int frames = (int)length;
        int curves = MiauwRenderer.CurveParameters.Count(id => !IsPlain(MiauwRenderer.Text(request, id)));
        if (curves * 8L * frames > CurveBudgetBytes) return null;
        try
        {
            Miauw cat = MiauwRenderer.MakeCat(request, frames);
            return new MiauwStream(request, cat, NoteEvents.Of(request, frames), frames);
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // Build refuses the block too (a malformed curve): its take says why
        }
    }

    // a number, a name or a switch the cat reads itself: no curve is made for it. A curve is what CurveReader makes one of (auto, lfo, env and the like): it costs 8 bytes a frame
    internal static bool IsPlain(string text)
    {
        string t = text.Trim().Trim('"').Trim();
        return !(Automation.Is(t) && !Fades.Is(t) && !ControlBinding.Is(t));
    }

    /// <inheritdoc/>
    public string BlockType => "miauw";

    /// <inheritdoc/>
    public int Channels => stereo ? 2 : 1;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position { get; private set; }

    /// <inheritdoc/>
    public bool GivesFloat => FloatTake.Makes("miauw", false, request.FloatMode);

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        live.Enqueue((Math.Clamp(pitch, 0, 127), Math.Clamp(velocity, 1, 127)));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch) => live.Enqueue((Math.Clamp(pitch, 0, 127), 0));

    /// <inheritdoc/>
    public void Restart() => SkipTo(0);

    /// <inheritdoc/>
    public bool SkipTo(long frame)
    {
        frame = Math.Clamp(frame, 0, length);
        cat.Rewind();
        while (live.TryDequeue(out _))
        {
        }

        if (frame > 0 && box.Made is { } saved)
        {
            // exact: the complete state of the last saved frame, then the frames up to the place played and thrown away
            Checkpoint cp = saved[(int)(frame / CheckpointEvery)];
            cat.Restore(cp.State);
            next = cp.Next;
            for (long from = (long)(frame / CheckpointEvery) * CheckpointEvery; from < frame; from += Chunk) Advance(cat, ref next, from, Math.Min(frame, from + Chunk), left, right);
            Position = frame;
            return true;
        }

        Array.Clear(sounding);
        next = 0;
        // the notes that started before the frame: those still held start again at the frame (a fresh cat has no earlier state to give them)
        while (next < at.Length && at[next] < frame)
        {
            if (on[next]) sounding[note[next]] = true;
            else sounding[note[next]] = false;
            if (on[next]) soundingVelocity[note[next]] = velocity[next];
            next++;
        }

        Position = frame;
        if (frame == 0) return true;
        cat.At((int)frame);
        for (int pitch = 0; pitch < sounding.Length; pitch++)
        {
            if (sounding[pitch]) cat.NoteOn(pitch, soundingVelocity[pitch]);
        }

        return false;
    }

    /// <inheritdoc/>
    public long[] SaveState() => [];

    /// <inheritdoc/>
    public void RestoreState(long[] values)
    {
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            Fill(n);
            for (int f = 0; f < n; f++)
            {
                // the take's own conversion (MiauwRenderer): rounded to even, clipped to 16 bits
                int l = (short)Math.Clamp(Math.Round(left[f] * 32767), short.MinValue, short.MaxValue);
                int r = (short)Math.Clamp(Math.Round(right[f] * 32767), short.MinValue, short.MaxValue);
                int to = (done + f) * channels;
                interleaved[to] = l;
                for (int c = 1; c < channels; c++) interleaved[to + c] = stereo && c == 1 ? r : l;
            }

            done += n;
        }
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        int done = 0;
        while (done < frames)
        {
            int n = Math.Min(Chunk, frames - done);
            Fill(n);
            for (int f = 0; f < n; f++)
            {
                // the build's float take: 1.0 is 32767 of 32768, nothing rounded
                float l = (float)(left[f] * 32767.0 / 32768.0), r = (float)(right[f] * 32767.0 / 32768.0);
                int to = (done + f) * channels;
                interleaved[to] = l;
                for (int c = 1; c < channels; c++) interleaved[to + c] = stereo && c == 1 ? r : l;
            }

            done += n;
        }
    }

    // the next n frames into left and right (zero from the end of the take), the cat run between the events as MiauwRenderer runs it; moves Position on
    private void Fill(int n)
    {
        long start = Position;
        while (live.TryDequeue(out (int Pitch, int Velocity) key))
        {
            cat.At((int)Math.Min(start, length));
            if (key.Velocity > 0) cat.NoteOn(key.Pitch, key.Velocity);
            else cat.NoteOff(key.Pitch);
        }

        long end = Math.Min(start + n, length);
        Advance(cat, ref next, start, end, left, right);

        for (int f = (int)Math.Max(0, end - start); f < n; f++)
        {
            left[f] = 0;
            right[f] = 0;
        }

        Position = start + n;
    }
}
