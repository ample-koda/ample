using System.Numerics;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>Counters of a live effect that does part of its work off the audio thread (Z98): how often the audio thread had to wait for it or do it itself.</summary>
public interface IOffThreadEffect
{
    /// <summary>Gets how many blocks were not ready on the worker when the audio thread needed them.</summary>
    long LateBlocks { get; }

    /// <summary>Gets how many of those the audio thread computed itself (the rest it waited for, because the worker had already started them).</summary>
    long InlineBlocks { get; }
}

/// <summary>The live convolutions (W28, Z98): the exact one on a worker, and the partitioned approximation.</summary>
public static partial class StreamingEffects
{
    /// <summary>The name of the value the budget sets on a convolution that runs partitioned (Z98): the partition in frames.</summary>
    public const string ConvolutionPartition = "live-partition";

    /// <summary>The partition of the approximate convolution (Z98): its look-ahead, about 23 ms at 44.1 kHz.</summary>
    public const int DefaultPartition = 1024;

    /// <summary>The mix and the level of a convolution at a frame of its take: fixed, or on their curves as the build reads them. Asked by one thread at a time.</summary>
    private sealed class ConvolutionBlend(ConvolutionImpulse impulse)
    {
        private LiveCurve? mixes, levels;
        private StreamTiming? timing;
        private int centi = int.MinValue;
        private double level = impulse.Level;

        /// <summary>The blend of a block with a curve on its mix or level, or null when it cannot be followed live.</summary>
        public static ConvolutionBlend? Of(Func<string, string> text, ConvolutionImpulse impulse, StreamTiming? timing)
        {
            if (!Following(text("mix") ?? string.Empty, timing, 0, 100, out LiveCurve? mix)) return null;
            return Following(text("level") ?? string.Empty, timing, -24, 12, out LiveCurve? gain)
                ? new ConvolutionBlend(impulse) { mixes = mix, levels = gain, timing = timing } : null;
        }

        public (double Mix, double Level) At(long frame)
        {
            if (timing is null) return (impulse.Mix, level);
            long sample = timing.SongSample(frame);
            if (levels is not null && levels.At(sample) is int now && now != centi)
            {
                centi = now;
                level = Dsp.DbToLinear(now / 100.0, impulse.Maths);
            }

            return (mixes is null ? impulse.Mix : mixes.At(sample) / 100.0 / 100, level);
        }
    }

    /// <summary>
    /// The exact convolution (W28, Z98): the input is gathered in the engine's blocks of the take (block k holds take frames k x block on); when a block is
    /// full, or a jump ends it early (the rest counts as silence, as past the end of the input), it is handed to a worker, which convolves it, overlap-adds
    /// it with the tail of the block before and blends it per sample, the engine's own math. Its frames go out two blocks after they came in, so the
    /// worker has a whole block of time. When it is late, the audio thread computes the block itself (or waits for the worker that already started it),
    /// and counts it. The blocks are handed over in four slots that are reused (gathered in, then convolved, then copied out); nothing is allocated after
    /// construction and the hand-over has no lock and no closure (the stream is its own thread-pool work item).
    /// </summary>
    private sealed class ConvolutionStream : IStreamingEffect, IThreadPoolWorkItem, IOffThreadEffect, IFloatStreamingEffect
    {
        private const int Slots = 4;
        private const long Free = 0, Gathering = 1, Queued = 2, Running = 3, Done = 4, Cancelled = 5;

        private readonly ConvolutionImpulse impulse;
        private readonly ConvolutionBlend blend;
        private readonly int channels;
        private readonly int block;
        private readonly bool worker;
        private readonly Job[] jobs;
        private readonly int[] outRing;
        private readonly float[] outRingF;   // ample 3: the out ring of the float twin (empty otherwise)
        private readonly int outSize;
        private readonly bool floats;

        // the audio thread's own state
        private long position;   // the frames that came in since the start (the stream's own count)
        private long expected = -1;   // the take frame the next one should be
        private Job? gathering;   // the block being gathered
        private long submitted;   // the jobs handed over so far (the next job's number)
        private long consumed;    // the jobs whose frames were copied out so far
        private bool dropTail;    // a jump came while no block was open: the next block has no tail before it
        private int generation;
        private long late;
        private long inline;

        // the executor's state (whoever holds `executing`: the worker or, when it is late, the audio thread)
        private readonly Complex[] buffer;
        private readonly double[][] tail;
        private readonly double[][] wet;
        private readonly long[] wetFrame;
        private bool tailValid;   // the tail belongs to the block right before this one
        private int executorGeneration = -1;
        private int executing;
        private int scheduled;
        private long worked;   // the next job the worker looks at

        public ConvolutionStream(ConvolutionImpulse impulse, int channels, bool worker, bool floats = false, ConvolutionBlend? blend = null)
        {
            this.blend = blend ?? new ConvolutionBlend(impulse);
            this.floats = floats;
            this.impulse = impulse;
            this.channels = channels;
            this.worker = worker;
            block = impulse.Block;
            buffer = new Complex[block * 2];
            tail = [.. Enumerable.Range(0, channels).Select(_ => new double[block])];
            int wetSize = block + impulse.Predelay + 1;
            wet = [.. Enumerable.Range(0, channels).Select(_ => new double[wetSize])];
            wetFrame = new long[wetSize];
            Array.Fill(wetFrame, -1);
            jobs = [.. Enumerable.Range(0, Slots).Select(_ => new Job(channels, block, floats))];
            outSize = block * 4;
            outRing = floats ? [] : new int[outSize * channels];
            outRingF = floats ? new float[outSize * channels] : [];
        }

        public string BlockType => "convolution";

        public bool Exact => true;

        public int LatencyFrames => 2 * block;

        public long LateBlocks => Interlocked.Read(ref late);

        public long InlineBlocks => Interlocked.Read(ref inline);

        public bool GivesFloat => floats;

        public bool TakesFloat(bool inputFloat) => floats;

        // ample 3: the same blocks, the same worker, the samples as doubles of the 16-bit scale and the blend of the build's float path (BlendD)
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (!floats) throw new InvalidOperationException("a convolution made for 16 bits does not play floats");
            if (takeFrame < 0) takeFrame = expected < 0 ? 0 : expected;
            for (int f = 0; f < frames; f++, position++)
            {
                long t = takeFrame + f;
                if (t != expected || (gathering is { } open && t - open.BlockStart >= block)) Close(t != expected);
                expected = t + 1;
                if (gathering is null) Open(t);
                Job g = gathering!;
                int r = (int)(t - g.BlockStart);
                for (int ch = 0; ch < channels; ch++) g.InputF![ch][r] = interleaved[(f * channels) + ch] * 32768.0;
                g.Last = r;
                if (r == block - 1) Close(false);
                long back = position - (2 * block);
                while (consumed < submitted && jobs[consumed % Slots].FirstPosition <= back) Consume(consumed);
                for (int ch = 0; ch < channels; ch++)
                {
                    interleaved[(f * channels) + ch] = back < 0 ? 0 : outRingF[((int)(back % outSize) * channels) + ch];
                }
            }
        }

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, expected < 0 ? 0 : expected);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (floats)
            {
                // a 16-bit reader of a float twin (the planner): the steps in, the floats through, the nearest step out
                float[] steps = new float[frames * channels];
                for (int i = 0; i < steps.Length; i++) steps[i] = interleaved[i] / 32768f;
                ProcessFloat(steps, frames, takeFrame);
                for (int i = 0; i < steps.Length; i++) interleaved[i] = FixedAudio.Clip((long)Math.Round(steps[i] * 32768.0));
                return;
            }

            for (int f = 0; f < frames; f++, position++)
            {
                long t = takeFrame + f;
                if (t != expected || (gathering is { } open && t - open.BlockStart >= block)) Close(t != expected);
                expected = t + 1;
                if (gathering is null) Open(t);
                Job g = gathering!;
                int r = (int)(t - g.BlockStart);
                for (int ch = 0; ch < channels; ch++) g.Input[ch][r] = interleaved[(f * channels) + ch];
                g.Last = r;
                if (r == block - 1) Close(false);

                // the frame that goes out: the one that came in two blocks ago (its block has been convolved by now, or is made so here)
                long back = position - (2 * block);
                while (consumed < submitted && jobs[consumed % Slots].FirstPosition <= back) Consume(consumed);
                for (int ch = 0; ch < channels; ch++)
                {
                    interleaved[(f * channels) + ch] = back < 0 ? 0 : outRing[((int)(back % outSize) * channels) + ch];
                }
            }
        }

        public void Reset()
        {
            generation++;
            for (int i = 0; i < Slots; i++)
            {
                Job j = jobs[i];
                long tk = Volatile.Read(ref j.Ticket);
                if ((tk & 7) == Queued) Interlocked.CompareExchange(ref j.Ticket, (tk & ~7L) | Cancelled, tk);
            }

            consumed = submitted;
            if (gathering is { } g) Volatile.Write(ref g.Ticket, (g.Seq * 8) | Free);
            gathering = null;
            position = 0;
            expected = -1;
            dropTail = false;
            Array.Clear(outRing);
            Array.Clear(outRingF);
        }

        // the worker: runs the handed-over jobs in their order, one at a time
        public void Execute()
        {
            while (true)
            {
                long seq = Volatile.Read(ref worked);
                if (seq >= Volatile.Read(ref submitted))
                {
                    Volatile.Write(ref scheduled, 0);
                    if (seq >= Volatile.Read(ref submitted) || Interlocked.CompareExchange(ref scheduled, 1, 0) != 0) return;
                    continue;
                }

                Job j = jobs[seq % Slots];
                SpinWait spin = default;
                while (true)
                {
                    long tk = Volatile.Read(ref j.Ticket);
                    if (tk >> 3 != seq || (tk & 7) is Done or Cancelled or Free) break;   // done by the audio thread, cancelled, or the slot moved on
                    if ((tk & 7) == Queued && Interlocked.CompareExchange(ref executing, 1, 0) == 0)
                    {
                        if (Interlocked.CompareExchange(ref j.Ticket, (seq * 8) | Running, tk) == tk)
                        {
                            Run(j);
                            Volatile.Write(ref j.Ticket, (seq * 8) | Done);
                        }

                        Volatile.Write(ref executing, 0);
                        break;
                    }

                    spin.SpinOnce(-1);
                }

                Volatile.Write(ref worked, seq + 1);
            }
        }

        private void Open(long t)
        {
            long seq = submitted;
            Job j = jobs[seq % Slots];
            Reclaim(j);
            j.Seq = seq;
            j.BlockStart = t / block * block;
            j.First = (int)(t - j.BlockStart);
            j.Last = -1;
            j.FirstPosition = position;
            j.DropTailBefore = dropTail;
            j.Generation = generation;
            dropTail = false;
            Volatile.Write(ref j.Ticket, (seq * 8) | Gathering);
            gathering = j;
        }

        // the block being gathered is done: hand it over (what did not come in is silence); a jump drops the tail after it
        private void Close(bool jump)
        {
            if (gathering is not { } j)
            {
                if (jump) dropTail = true;
                return;
            }

            gathering = null;
            if (j.Last < j.First)
            {
                Volatile.Write(ref j.Ticket, (j.Seq * 8) | Free);
                dropTail = true;
                return;
            }

            j.Jump = jump;
            Volatile.Write(ref j.Ticket, (j.Seq * 8) | Queued);
            Volatile.Write(ref submitted, j.Seq + 1);
            if (worker && Interlocked.CompareExchange(ref scheduled, 1, 0) == 0) ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        // a slot is taken for a new block: what it held must have been copied out (or dropped) first
        private void Reclaim(Job j)
        {
            long tk = Volatile.Read(ref j.Ticket);
            long seq = tk >> 3;
            if ((tk & 7) is Queued or Running or Done && seq >= consumed && seq < submitted)
            {
                while (consumed <= seq) Consume(consumed);
                return;
            }

            SpinWait spin = default;
            while ((Volatile.Read(ref j.Ticket) & 7) == Running) spin.SpinOnce(-1);   // a cancelled block the worker is still finishing
        }

        // the frames of a job go to the out ring; a job that is not ready is computed here (or waited for when the worker already runs it)
        private void Consume(long seq)
        {
            Job j = jobs[seq % Slots];
            if ((Volatile.Read(ref j.Ticket) & 7) != Done)
            {
                Interlocked.Increment(ref late);
                SpinWait spin = default;
                while (true)
                {
                    long tk = Volatile.Read(ref j.Ticket);
                    if ((tk & 7) == Done) break;
                    if ((tk & 7) == Queued && Interlocked.CompareExchange(ref executing, 1, 0) == 0)
                    {
                        if (Interlocked.CompareExchange(ref j.Ticket, (seq * 8) | Running, tk) == tk)
                        {
                            Interlocked.Increment(ref inline);
                            Run(j);
                            Volatile.Write(ref j.Ticket, (seq * 8) | Done);
                        }

                        Volatile.Write(ref executing, 0);
                        continue;
                    }

                    spin.SpinOnce(-1);
                }
            }

            if (j.Generation == generation)
            {
                int count = j.Last - j.First + 1;
                for (int i = 0; i < count; i++)
                {
                    int to = (int)((j.FirstPosition + i) % outSize) * channels;
                    if (floats) for (int ch = 0; ch < channels; ch++) outRingF[to + ch] = j.OutputF![(i * channels) + ch];
                    else for (int ch = 0; ch < channels; ch++) outRing[to + ch] = j.Output[(i * channels) + ch];
                }
            }

            Volatile.Write(ref j.Ticket, (seq * 8) | Free);
            consumed = seq + 1;
        }

        // the engine's math for one block (the old Close): convolve, overlap-add with the tail, blend at the pre-delayed frame
        private void Run(Job j)
        {
            if (j.Generation != executorGeneration)
            {
                executorGeneration = j.Generation;   // a seek: what rang before is gone
                foreach (double[] t in tail) Array.Clear(t);
                Array.Fill(wetFrame, -1);
                tailValid = false;
            }

            if (j.DropTailBefore) tailValid = false;
            for (int ch = 0; ch < channels; ch++)
            {
                Array.Clear(buffer);
                int[] x = floats ? [] : j.Input[ch];
                double[] xf = floats ? j.InputF![ch] : [];
                for (int i = j.First; i <= j.Last; i++) buffer[i] = floats ? xf[i] : x[i];
                impulse.Convolve(buffer);
                double[] carry = tail[ch], kept = wet[ch];
                for (int i = 0; i < block; i++)
                {
                    long frame = j.BlockStart + i;
                    int slot = (int)(frame % kept.Length);
                    kept[slot] = tailValid ? carry[i] + buffer[i].Real : 0 + buffer[i].Real;
                    if (ch == 0) wetFrame[slot] = frame;
                    carry[i] = buffer[block + i].Real;
                }

                for (int i = j.First; i <= j.Last; i++)
                {
                    long w = j.BlockStart + i - impulse.Predelay;
                    int slot = w >= 0 ? (int)(w % kept.Length) : 0;
                    bool has = w >= 0 && wetFrame[slot] == w;
                    (double mix, double level) = blend.At(j.BlockStart + i);
                    if (floats) j.OutputF![((i - j.First) * channels) + ch] = (float)(ConvolutionImpulse.BlendD(xf[i], w >= 0, has ? kept[slot] : 0, mix, level) / 32768.0);
                    else j.Output[((i - j.First) * channels) + ch] = ConvolutionImpulse.Blend(x[i], w >= 0, has ? kept[slot] : 0, mix, level);
                }
            }

            tailValid = j.Last == block - 1 && !j.Jump;
        }

        private sealed class Job(int channels, int block, bool floats)
        {
            public long Ticket;   // the job's number times 8, plus its state

            public int[][] Input { get; } = floats ? [] : [.. Enumerable.Range(0, channels).Select(_ => new int[block])];

            public int[] Output { get; } = floats ? [] : new int[block * channels];

            public double[][]? InputF { get; } = floats ? [.. Enumerable.Range(0, channels).Select(_ => new double[block])] : null;

            public float[]? OutputF { get; } = floats ? new float[block * channels] : null;

            public long Seq { get; set; }

            public long BlockStart { get; set; }

            public int First { get; set; }

            public int Last { get; set; }

            public long FirstPosition { get; set; }

            public bool Jump { get; set; }

            public bool DropTailBefore { get; set; }

            public int Generation { get; set; }
        }
    }

    /// <summary>
    /// The partitioned convolution (Z98), an approximation the budget picks when the exact one's look-ahead does not fit the limit: the response is cut into
    /// pieces of <c>partition</c> frames (uniform partitions, overlap-save), each piece's spectrum is kept, and every partition of input is convolved with
    /// all of them through a delay line of spectra, so the look-ahead is one partition instead of two engine blocks. In real numbers this is the same linear
    /// convolution as the build's; the sums run in another order, so a sample can round one step the other way (measured: at most 1 of 32768). A jump
    /// starts the delay line again (what rang before the jump is gone, as in the exact twin). The work is spread evenly: one FFT pair a partition.
    /// </summary>
    private sealed class PartitionedConvolutionStream : IStreamingEffect, IFloatStreamingEffect
    {
        private readonly ConvolutionImpulse impulse;
        private readonly ConvolutionBlend blend;
        private readonly int channels;
        private readonly int size;   // the partition
        private readonly int parts;
        private readonly Complex[][] pieces;   // the spectrum of each piece of the response, 2 x size long
        private readonly Complex[][][] spectra;   // per channel, the spectra of the last `parts` partitions of input
        private readonly double[][] previous;   // per channel, the partition before (the first half of overlap-save)
        private readonly int[][] input;   // per channel, the partition being gathered
        private readonly double[][] inputF;   // ample 3: the same as doubles of the 16-bit scale (empty for 16 bits)
        private readonly float[] outRingF;
        private readonly bool floats;
        private readonly Complex[] work;
        private readonly Complex[] sum;
        private readonly double[][] wet;
        private readonly long[] wetFrame;
        private readonly int[] outRing;
        private readonly int outSize;
        private long position;
        private long expected = -1;
        private long partStart = -1;   // the take frame of the partition's first frame
        private long partPosition;
        private int fill;
        private int newest;

        public PartitionedConvolutionStream(ConvolutionImpulse impulse, int channels, int partition, bool floats = false, ConvolutionBlend? blend = null)
        {
            this.blend = blend ?? new ConvolutionBlend(impulse);
            this.floats = floats;
            this.impulse = impulse;
            this.channels = channels;
            size = Math.Max(64, Dsp.NextPow2(partition));
            double[] ir = impulse.Response();
            int length = ir.Length;
            while (length > 0 && Math.Abs(ir[length - 1]) < 1e-12) length--;   // the silence at the end of the block costs nothing
            parts = Math.Max(1, (length + size - 1) / size);
            pieces = new Complex[parts][];
            for (int k = 0; k < parts; k++)
            {
                Complex[] piece = new Complex[2 * size];
                for (int i = 0; i < size && (k * size) + i < length; i++) piece[i] = ir[(k * size) + i];
                Dsp.Fft(piece, false, impulse.Maths);
                pieces[k] = piece;
            }

            spectra = [.. Enumerable.Range(0, channels).Select(_ => Enumerable.Range(0, parts).Select(_ => new Complex[2 * size]).ToArray())];
            previous = [.. Enumerable.Range(0, channels).Select(_ => new double[size])];
            input = [.. Enumerable.Range(0, channels).Select(_ => new int[floats ? 0 : size])];
            inputF = [.. Enumerable.Range(0, channels).Select(_ => new double[floats ? size : 0])];
            work = new Complex[2 * size];
            sum = new Complex[2 * size];
            int wetSize = size + impulse.Predelay + 1;
            wet = [.. Enumerable.Range(0, channels).Select(_ => new double[wetSize])];
            wetFrame = new long[wetSize];
            Array.Fill(wetFrame, -1);
            outSize = size * 2;
            outRing = floats ? [] : new int[outSize * channels];
            outRingF = floats ? new float[outSize * channels] : [];
        }

        public string BlockType => "convolution";

        public bool Exact => false;

        public bool GivesFloat => floats;

        public bool TakesFloat(bool inputFloat) => floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (!floats) throw new InvalidOperationException("a convolution made for 16 bits does not play floats");
            if (takeFrame < 0) takeFrame = expected < 0 ? 0 : expected;
            for (int f = 0; f < frames; f++, position++)
            {
                long t = takeFrame + f;
                if (t != expected)
                {
                    if (fill > 0) Compute();
                    Restart();
                }

                expected = t + 1;
                if (fill == 0)
                {
                    partStart = t;
                    partPosition = position;
                }

                for (int ch = 0; ch < channels; ch++) inputF[ch][fill] = interleaved[(f * channels) + ch] * 32768.0;
                fill++;
                if (fill == size) Compute();
                long back = position - size;
                for (int ch = 0; ch < channels; ch++)
                {
                    interleaved[(f * channels) + ch] = back < 0 ? 0 : outRingF[((int)(back % outSize) * channels) + ch];
                }
            }
        }

        public int LatencyFrames => size;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, expected < 0 ? 0 : expected);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            if (floats)
            {
                // a 16-bit reader of a float twin (the planner): the steps in, the floats through, the nearest step out
                float[] steps = new float[frames * channels];
                for (int i = 0; i < steps.Length; i++) steps[i] = interleaved[i] / 32768f;
                ProcessFloat(steps, frames, takeFrame);
                for (int i = 0; i < steps.Length; i++) interleaved[i] = FixedAudio.Clip((long)Math.Round(steps[i] * 32768.0));
                return;
            }

            for (int f = 0; f < frames; f++, position++)
            {
                long t = takeFrame + f;
                if (t != expected)
                {
                    if (fill > 0) Compute();   // the frames that came in before the jump still go out
                    Restart();
                }

                expected = t + 1;
                if (fill == 0)
                {
                    partStart = t;
                    partPosition = position;
                }

                for (int ch = 0; ch < channels; ch++) input[ch][fill] = interleaved[(f * channels) + ch];
                fill++;
                if (fill == size) Compute();
                long back = position - size;
                for (int ch = 0; ch < channels; ch++)
                {
                    interleaved[(f * channels) + ch] = back < 0 ? 0 : outRing[((int)(back % outSize) * channels) + ch];
                }
            }
        }

        public void Reset()
        {
            position = 0;
            expected = -1;
            fill = 0;
            Restart();
            Array.Clear(outRing);
            Array.Clear(outRingF);
        }

        private void Restart()
        {
            foreach (Complex[][] line in spectra)
            {
                foreach (Complex[] s in line) Array.Clear(s);
            }

            foreach (double[] p in previous) Array.Clear(p);
            Array.Fill(wetFrame, -1);
        }

        // one partition is in: its spectrum joins the delay line, the sum of all pieces gives its wet frames, and they are blended and put out
        private void Compute()
        {
            newest = (newest + 1) % parts;
            for (int ch = 0; ch < channels; ch++)
            {
                double[] before = previous[ch];
                int[] now = floats ? [] : input[ch];
                double[] nowF = floats ? inputF[ch] : [];
                for (int i = 0; i < size; i++)
                {
                    work[i] = before[i];
                    double v = i < fill ? (floats ? nowF[i] : now[i]) : 0;
                    work[size + i] = v;
                    before[i] = v;
                }

                Dsp.Fft(work, false, impulse.Maths);
                Complex[][] line = spectra[ch];
                Array.Copy(work, line[newest], work.Length);
                Array.Clear(sum);
                for (int k = 0; k < parts; k++)
                {
                    Complex[] x = line[(newest - k + parts) % parts], h = pieces[k];
                    for (int i = 0; i < sum.Length; i++) sum[i] += x[i] * h[i];
                }

                Dsp.Fft(sum, true, impulse.Maths);
                double[] kept = wet[ch];
                for (int i = 0; i < fill; i++)
                {
                    long frame = partStart + i;
                    int slot = (int)(frame % kept.Length);
                    kept[slot] = sum[size + i].Real;   // overlap-save: the second half is the linear convolution of this partition
                    if (ch == 0) wetFrame[slot] = frame;
                }

                for (int i = 0; i < fill; i++)
                {
                    long w = partStart + i - impulse.Predelay;
                    int slot = w >= 0 ? (int)(w % kept.Length) : 0;
                    bool has = w >= 0 && wetFrame[slot] == w;
                    int to = ((int)((partPosition + i) % outSize) * channels) + ch;
                    (double mix, double level) = blend.At(partStart + i);
                    if (floats) outRingF[to] = (float)(ConvolutionImpulse.BlendD(nowF[i], w >= 0, has ? kept[slot] : 0, mix, level) / 32768.0);
                    else outRing[to] = ConvolutionImpulse.Blend(now[i], w >= 0, has ? kept[slot] : 0, mix, level);
                }
            }

            fill = 0;
        }
    }
}
