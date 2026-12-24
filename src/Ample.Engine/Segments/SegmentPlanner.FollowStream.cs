using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>
/// The whole input of a follow as a stream: every instrument and every effect of the input's chain runs on a thread of its own and hands its frames on in chunks, so the
/// filter works on one part of the song while the eq after it works on the part before (before, each block made the whole song before the next one started, and the times
/// added up: 11 to 12 s for sun_presence of Transcendence, 2026-12-21). Each block does what <see cref="ComputeCore"/> does for the whole range, step for step: an
/// instrument renders 512 frames at a time from its first frame, an effect processes 377 frames at a time from frame 0 with one twin, a mixer sums frame by frame;
/// only where the frames go between them changes, so the frames are the same. A chain with a block this does not stream is made by Range, as before.
/// </summary>
internal sealed partial class SegmentPlanner
{
    // frames handed on at a time (a multiple of 512, the instruments' step); an effect works its 377-frame steps over the same frames as one call over the whole range
    private const int StreamChunk = 16384;

    /// <summary>Gets or sets whether a follow's input is streamed (a test compares the two ways; off, every chain is made by Range).</summary>
    internal bool StreamFollowInputs { get; init; } = true;

    /// <summary>Gets or sets where a streamed follow input says, per block, how long it ran, worked, and waited for its input and for its reader (the session's log).</summary>
    internal Action<string>? StreamLog { get; init; }

    // frames [0, length) of a block made through the streams, or null when its chain has a block that is not streamed
    private short[][]? Streamed(PlanContext ctx, string follow, string name, long length)
    {
        if (!StreamFollowInputs || ctx.OneThread || ctx.Adaptive is not null || FloatPlays is not null || Made is not null) return null;
        if (!Streams(ctx, name, 0)) return null;
        using CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.Token);
        List<Task> started = [];
        StreamRun run = new(ctx.Obsolete, started, stop.Token);
        long t0 = Stopwatch.GetTimestamp(), opened = 0;
        bool done = false;
        try
        {
            FrameSource source = Open(run, name, 0, length);
            opened = Stopwatch.GetTimestamp() - t0;   // the twins made and the threads started
            short[][] y = [new short[length], new short[length]];
            for (long at = 0; at < length; at += StreamChunk)
            {
                int n = (int)Math.Min(StreamChunk, length - at);
                source.Read(y[0].AsSpan((int)at, n), y[1].AsSpan((int)at, n));
            }

            shared.Probe?.Invoke("streamed");
            done = true;
            return y;
        }
        finally
        {
            stop.Cancel();   // a failure on one side stops the others; at a normal end they are done
            try
            {
                Task.WaitAll([.. started]);
            }
            catch (AggregateException)
            {
                // the failure that matters was thrown to the reader
            }

            if (done && StreamLog is { } say)
            {
                double total = Stopwatch.GetElapsedTime(t0).TotalSeconds, setUp = (double)opened / Stopwatch.Frequency;
                say(string.Create(CultureInfo.InvariantCulture, $"Pulse: follow {follow}: its input streamed in {total:0.00} s, set up in {setUp:0.00} s ")
                    + "(per block: ran, own work, waited for input, waited for its reader): " + string.Join("; ", run.Lines()));
            }
        }
    }

    // whether every block under name is one the streams make as ComputeCore does
    private bool Streams(PlanContext ctx, string name, int depth)
    {
        if (depth > 64) return false;
        BlockNode block = Block(name);
        try
        {
            if (InstrumentLike(block)) return true;
            if (UsesFloat(ctx, block, KeyOf(block) is not null)) return false;
            if (block.Type is "mixer" or "bus")
            {
                return MixSetupOf(BuildEngine.ApplyBusSolo(block, doc)).Lines.All(f => Streams(ctx, f.Block, depth + 1));
            }

            if (block.Type is "crossfade" or "send" or "join" or "vocoder" or "reverse" or "convolution" || KeyOf(block) is not null) return false;
            FromLine input = Input(block);
            if (FloatMixes is not null && FloatMixes.ContainsKey(input.Block)) return false;
            return Streams(ctx, input.Block, depth + 1);
        }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
        {
            return false;   // Range says why
        }
    }

    // the frames [from, to) of a block, in order, as Range gives them: silence outside the take
    private FrameSource Open(StreamRun run, string name, long from, long to)
    {
        BlockNode block = Block(name);
        if (InstrumentLike(block))
        {
            // ComputeCore: from frame 0 on the take is played up to TakeFrames; a range that starts before 0 is cut at the block's length first
            long limit = from < 0 ? Math.Min(Length(name), TakeFrames(block)) : TakeFrames(block);
            return run.Pumped(block.Name, from, to, (put, _) => PlayInto(run, block, from, to, limit, put));
        }

        long length = Length(name);
        if (from < 0 || to > length)
        {
            long lo = Math.Max(0, from), hi = Math.Min(to, length);
            return new PaddedSource(from, to, lo, hi, lo < hi ? Open(run, name, lo, hi) : null);
        }

        if (block.Type is "mixer" or "bus") return MixSource(run, block, from, to);
        return EffectSource(run, block, from, to);
    }

    // PlayFresh, 512 frames at a time from the take's first frame; what is before from is dropped, what is from limit on is silence
    private void PlayInto(StreamRun run, BlockNode block, long from, long to, long limit, Action<short[], short[], int> put)
    {
        PlanContext ctx = run.Context();
        long played = Math.Clamp(Math.Min(to, limit), 0, long.MaxValue);
        IStreamingInstrument? live = played > Math.Max(0, from) ? Make(block) : null;
        int[] buffer = new int[2 * 512];
        short[] l = new short[StreamChunk], r = new short[StreamChunk];
        int filled = 0;
        long t0 = Stopwatch.GetTimestamp();
        void Emit(short left, short right)
        {
            l[filled] = left;
            r[filled] = right;
            if (++filled < StreamChunk) return;
            put(l, r, filled);
            (l, r, filled) = (new short[StreamChunk], new short[StreamChunk], 0);
        }

        for (long p = from; p < Math.Min(0, to); p++) Emit(0, 0);
        for (long at = 0; live is not null && at < played; at += 512)
        {
            ctx.Check();
            int n = (int)Math.Min(512, played - at);
            buffer.AsSpan().Clear();
            live.Render(buffer, n, 2);
            for (int f = 0; f < n; f++)
            {
                if (at + f >= from) Emit((short)buffer[2 * f], (short)buffer[(2 * f) + 1]);
            }
        }

        AddInstrumentCost(ctx, played, Stopwatch.GetElapsedTime(t0));
        for (long p = Math.Max(Math.Max(0, from), played); p < to; p++) Emit(0, 0);
        if (filled > 0) put(l, r, filled);
    }

    // Mix, a chunk at a time on the reader's thread: the same sum at the same frames of the song
    private MixedSource MixSource(StreamRun run, BlockNode block, long from, long to)
    {
        block = BuildEngine.ApplyBusSolo(block, doc);
        MixSetup m = MixSetupOf(block);
        FrameSource[] inputs = [.. m.Lines.Select((f, index) => Open(run, f.Block, from - m.Shifts[index], to - m.Shifts[index]))];
        MixedSource mixed = new(m, inputs, from);
        run.Add(() => mixed.Line(block.Name));
        return mixed;
    }

    // the effect branch of ComputeCore with start 0 (the follows' planner has no checkpoint and no warm-up): one twin, 377 frames at a time at the same frames of the
    // song, the input cut at the block's end when it is cropped (CutAtEnd), and the output read after its latency
    private PumpedSource EffectSource(StreamRun run, BlockNode block, long from, long to)
    {
        FromLine input = Input(block);
        long shift = Shift(block);
        IStreamingEffect twin = Twin(block, false, run.Context()) ?? throw new InvalidOperationException("no twin for " + block.Type);
        int latency = twin.LatencyFrames;
        long count = to + latency;
        FrameSource heard = Open(run, input.Block, -shift, count - shift);
        bool cropped = Cropped(block);
        long end = Length(block.Name);
        return run.Pumped(block.Name, from, to, (put, clock) =>
        {
            PlanContext ctx = run.Context();
            const int Step = 377;
            const int Frames = Step * 44;   // whole steps per chunk: the steps fall where one call over the whole range puts them
            short[] inL = new short[Frames], inR = new short[Frames];
            int[] buffer = new int[2 * Frames];
            short[] l = new short[StreamChunk], r = new short[StreamChunk];
            int filled = 0;
            long t0 = Stopwatch.GetTimestamp();
            for (long at = 0; at < count; at += Frames)
            {
                int n = (int)Math.Min(Frames, count - at);
                long waited = Stopwatch.GetTimestamp();
                heard.Read(inL.AsSpan(0, n), inR.AsSpan(0, n));   // a mixer under it sums on this thread: its own work is told apart (MixedSource)
                clock.Input += Stopwatch.GetTimestamp() - waited - (heard is MixedSource mix ? mix.TakeWork() : 0);
                for (int f = 0; f < n; f++)
                {
                    bool cut = cropped && at + f >= end;
                    buffer[2 * f] = cut ? 0 : inL[f];
                    buffer[(2 * f) + 1] = cut ? 0 : inR[f];
                }

                for (int s = 0; s < n; s += Step)
                {
                    ctx.Check();
                    int k = Math.Min(Step, n - s);
                    twin.Process(buffer.AsSpan(2 * s, 2 * k), k, at + s);
                }

                for (int f = 0; f < n; f++)
                {
                    long frame = at + f - latency;   // the output frame this sample is
                    if (frame < from || frame >= to) continue;
                    l[filled] = (short)buffer[2 * f];
                    r[filled] = (short)buffer[(2 * f) + 1];
                    if (++filled < StreamChunk) continue;
                    put(l, r, filled);
                    (l, r, filled) = (new short[StreamChunk], new short[StreamChunk], 0);
                }
            }

            AddEffectCost(ctx, count, Stopwatch.GetElapsedTime(t0));
            if (filled > 0) put(l, r, filled);
        });
    }

    // the threads of one streamed range: each pumped block is started at once, and stopped with the others
    private sealed class StreamRun(Func<bool>? obsolete, List<Task> started, CancellationToken token)
    {
        private readonly List<Func<string>> lines = [];

        public PlanContext Context() => new(obsolete, token: token);

        public void Add(Func<string> line)
        {
            lock (lines) lines.Add(line);
        }

        public string[] Lines()
        {
            lock (lines) return [.. lines.Select(l => l())];
        }

        public PumpedSource Pumped(string block, long from, long to, Action<Action<short[], short[], int>, StageClock> work)
        {
            BlockingCollection<(short[] L, short[] R, int N)> chunks = new(boundedCapacity: 4);
            PumpedSource source = new(chunks, to - from, token);
            StageClock clock = new();
            Add(() => clock.Line(block));
            lock (started)
            {
                started.Add(Task.Factory.StartNew(
                    () =>
                    {
                        long t0 = Stopwatch.GetTimestamp();
                        try
                        {
                            work(
                                (l, r, n) =>
                                {
                                    long waited = Stopwatch.GetTimestamp();
                                    chunks.Add((l, r, n), token);
                                    clock.Output += Stopwatch.GetTimestamp() - waited;
                                },
                                clock);
                        }
                        catch (Exception e)
                        {
                            source.Failed = e;
                        }
                        finally
                        {
                            clock.Ran = Stopwatch.GetTimestamp() - t0;
                            chunks.CompleteAdding();
                        }
                    },
                    token,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default));
            }

            return source;
        }
    }

    // the time of one pumped block, in Stopwatch ticks: all of it, waiting for its input, waiting for its reader to take a chunk (the rest is its own work)
    private sealed class StageClock
    {
        public long Ran { get; set; }

        public long Input { get; set; }

        public long Output { get; set; }

        public string Line(string block)
        {
            static double S(long ticks) => (double)ticks / Stopwatch.Frequency;
            return string.Create(CultureInfo.InvariantCulture, $"{block} {S(Ran):0.00}/{S(Ran - Input - Output):0.00}/{S(Input):0.00}/{S(Output):0.00}");
        }
    }

    // frames in order, read in parts of any length
    private abstract class FrameSource
    {
        public abstract void Read(Span<short> left, Span<short> right);
    }

    private sealed class PumpedSource(BlockingCollection<(short[] L, short[] R, int N)> chunks, long frames, CancellationToken token) : FrameSource
    {
        private (short[] L, short[] R, int N) current;
        private int offset;
        private long remaining = frames;

        public Exception? Failed { get; set; }

        public override void Read(Span<short> left, Span<short> right)
        {
            if (left.Length > remaining) throw new InvalidOperationException("a stream was read past its end");
            int done = 0;
            while (done < left.Length)
            {
                if (offset == current.N)
                {
                    if (!chunks.TryTake(out current, Timeout.Infinite, token))
                    {
                        if (Failed is { } why) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(why).Throw();
                        token.ThrowIfCancellationRequested();
                        throw new InvalidOperationException("a stream ended before its frames");
                    }

                    offset = 0;
                }

                int n = Math.Min(left.Length - done, current.N - offset);
                current.L.AsSpan(offset, n).CopyTo(left[done..]);
                current.R.AsSpan(offset, n).CopyTo(right[done..]);
                (offset, done) = (offset + n, done + n);
            }

            remaining -= done;
        }
    }

    // silence before lo and from hi on, the inner frames in between
    private sealed class PaddedSource(long from, long to, long lo, long hi, FrameSource? inner) : FrameSource
    {
        private long at = from;

        public override void Read(Span<short> left, Span<short> right)
        {
            if (left.Length > to - at) throw new InvalidOperationException("a stream was read past its end");
            int done = 0;
            while (done < left.Length)
            {
                long next = at < lo ? lo : at < hi ? hi : to;
                int n = (int)Math.Min(left.Length - done, next - at);
                if (at >= lo && at < hi) inner!.Read(left.Slice(done, n), right.Slice(done, n));
                else
                {
                    left.Slice(done, n).Clear();
                    right.Slice(done, n).Clear();
                }

                (at, done) = (at + n, done + n);
            }
        }
    }

    // Mix of SegmentPlanner.Shapes.cs over a part of the range: the same terms in the same order
    private sealed class MixedSource(MixSetup m, FrameSource[] inputs, long from) : FrameSource
    {
        private long at = from;
        private short[] xl = [], xr = [];
        private long[] sl = [], sr = [];
        private long work, input, untold;   // Stopwatch ticks: its own sum, waiting for its inputs, its own sum not yet taken by the reader's clock

        // the own work since the reader last asked (the reader counts the rest of its read as waiting for input)
        public long TakeWork() => Interlocked.Exchange(ref untold, 0);

        public string Line(string block)
        {
            static double S(long ticks) => (double)ticks / Stopwatch.Frequency;
            return string.Create(CultureInfo.InvariantCulture, $"{block} (on its reader's thread) -/{S(work):0.00}/{S(input):0.00}/-");
        }

        public override void Read(Span<short> left, Span<short> right)
        {
            long t0 = Stopwatch.GetTimestamp(), waited = 0;
            int count = left.Length;
            if (xl.Length < count) (xl, xr, sl, sr) = (new short[count], new short[count], new long[count], new long[count]);
            Array.Clear(sl, 0, count);
            Array.Clear(sr, 0, count);
            for (int index = 0; index < inputs.Length; index++)
            {
                long w = Stopwatch.GetTimestamp();
                inputs[index].Read(xl.AsSpan(0, count), xr.AsSpan(0, count));
                waited += Stopwatch.GetTimestamp() - w;
                int gain = m.Gains[index];
                int[] scale = m.Scales[index];
                if (m.Moves(index))
                {
                    for (int i = 0; i < count; i++)
                    {
                        (int level, int leftScale, int rightScale) = m.At(index, at + i);
                        sl[i] += (long)PanTable.Apply(xl[i], leftScale) * level / 32768;
                        sr[i] += (long)PanTable.Apply(xr[i], rightScale) * level / 32768;
                    }

                    continue;
                }

                for (int i = 0; i < count; i++) sl[i] += (long)PanTable.Apply(xl[i], scale[0]) * gain / 32768;
                for (int i = 0; i < count; i++) sr[i] += (long)PanTable.Apply(xr[i], scale[1]) * gain / 32768;
            }

            if (m.Scaled)
            {
                for (int i = 0; i < count; i++)
                {
                    long g = m.Whole(at + i);
                    sl[i] = sl[i] * g / 32768;
                    sr[i] = sr[i] * g / 32768;
                }
            }

            if (m.Mono)
            {
                for (int i = 0; i < count; i++) sl[i] = (sl[i] + sr[i]) / 2;
                Array.Copy(sl, sr, count);
            }

            for (int i = 0; i < count; i++)
            {
                left[i] = FixedAudio.Limit(sl[i], true);
                right[i] = FixedAudio.Limit(sr[i], true);
            }

            at += count;
            long own = Stopwatch.GetTimestamp() - t0 - waited;
            (work, input) = (work + own, input + waited);
            Interlocked.Add(ref untold, own);
        }
    }
}
