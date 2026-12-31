using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>A seam for the tests of a twin with a worker: they hold the worker still or let a filter fail, without a sleep.</summary>
internal interface IWorkerSeam
{
    /// <summary>Gets whether the worker has nothing left to do.</summary>
    bool WorkerIdle { get; }

    /// <summary>Sets what is called before a filter is made.</summary>
    /// <param name="hook">Gets the grid point (-1 when the worker starts to look for work) and whether the worker makes it, or null.</param>
    void BeforeWork(Action<long, bool>? hook);

    /// <summary>Sets what the effect does when a filter is not ready in time (<see cref="LiveNotReady"/>), as the host of live play does when it makes it.</summary>
    /// <param name="choice">The choice.</param>
    void WhenNotReady(string choice);
}

/// <summary>
/// The live linear phase of the peq 2.0 (L-06): the filters of the build (<see cref="PeqLinear"/>, <see cref="PeqLinearMoving"/>) run in small partitions, so the
/// sound comes out half a filter and one partition late instead of a whole block of the build. A filter is never worked out on the audio thread, unless a
/// worker is too late with one that moves (<see cref="IOffThreadEffect"/> counts it).
/// <para>
/// What a late or failed worker costs (bands that move): the thread that plays makes the filter itself, the same filter bit for bit, so the sound does
/// not depend on the worker, live or in a render ahead of the play. It waits for a filter the worker is busy with for at most 2 ms and never for a slot,
/// a seek or a worker that failed; its cost per late filter is that wait and one design. A filter is made with the values of the turn it was asked in.
/// A fixed filter is waited for once, when a chain starts, and a turn of it is heard when its filter is ready (the moment is the worker's).
/// </para>
/// </summary>
public static partial class StreamingEffects
{
    /// <summary>The frames played before a place so that a block is in its state there, also for what only its sections say (a linear phase).</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="text">The parameters.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="sections">The sections of a 2.0 block, or null.</param>
    /// <returns>The frames.</returns>
    public static int MemoryOf(string blockType, Func<string, string> text, int sampleRate, EffectSections? sections)
    {
        int flat = MemoryOf(blockType, text, sampleRate);
        if (blockType != "peq" || sections is not { Sections.Count: > 0 }) return flat;
        Ample.Audio.Voice.PeqPatch patch = Ample.Audio.Voice.SynthPatchReader.ReadPeq("peq", sections.Sections, sections.Specs);
        if (!patch.Linear) return flat;
        // the past half of the filter, in each of the two stages (left and right, then mid and side), and the fall of the slowest detector
        double release = patch.FollowCurves ? patch.Bands.Where(b => b.Dynamic != "off").Select(b => b.ReleaseMs + b.AttackMs).DefaultIfEmpty(0).Max() : 0;
        long frames = PeqLinear.Taps(patch.Quality) + PeqLinearMoving.Grid(patch.Quality) + (long)(10 * release * sampleRate / 1000);
        return (int)Math.Min(2L * sampleRate, Math.Max(flat, frames));
    }

    // the twin of a peq 2.0 in linear phase; read gives the bands with curves of their own at each call (a curve is read by one thread)
    private static IStreamingEffect PeqLinearTwin(Func<string, string> text, Ample.Audio.Voice.PeqPatch patch, int rate, StreamTiming? timing, bool stereo)
    {
        bool refused = false;
        List<PeqRenderer.BandTwo> Read()
        {
            BandCurves curves = new(timing);
            List<PeqRenderer.BandTwo> bands = PeqRenderer.BandsOf("peq", patch, text, curves.Read).ConvertAll(curves.Live);
            refused |= curves.Refused;
            return bands;
        }

        try
        {
            _ = Read();
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return Refused.Linear;   // a band that moves without follow-curves: the build says so
        }

        return refused ? Refused.Instance : new PeqLinearStream(Read, patch, rate, stereo, LiveNotReady.Of(text)) { Floats = FloatsOf("peq", timing) };
    }

    /// <summary>A radix-2 FFT of one size with its tables made once; it allocates nothing when it runs.</summary>
    private sealed class PartitionFft
    {
        /// <summary>The frames of a partition; the FFT has twice as many points.</summary>
        public const int Part = 256;

        public const int Size = 2 * Part, Bins = Part + 1;

        public static readonly PartitionFft Shared = new();

        private readonly double[] cos = new double[Part], sin = new double[Part];

        private PartitionFft()
        {
            for (int k = 0; k < Part; k++) (sin[k], cos[k]) = EngineMath.SinCos(2 * Math.PI * k / Size);
        }

        /// <summary>Transforms in place; the inverse is scaled.</summary>
        public void Run(double[] re, double[] im, bool inverse)
        {
            for (int i = 1, j = 0; i < Size; i++)
            {
                int bit = Size >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i >= j) continue;
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }

            for (int half = 1; half < Size; half <<= 1)
            {
                int step = Part / half;
                for (int i = 0; i < Size; i += 2 * half)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double wr = cos[k * step], wi = inverse ? sin[k * step] : -sin[k * step];
                        int a = i + k, b = a + half;
                        double tr = (re[b] * wr) - (im[b] * wi), ti = (re[b] * wi) + (im[b] * wr);
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
                }
            }

            if (!inverse) return;
            for (int i = 0; i < Size; i++)
            {
                re[i] /= Size;
                im[i] /= Size;
            }
        }
    }

    /// <summary>
    /// Makes the filter of <see cref="PeqLinear.Kernel"/>, bit for bit, with every sine and cosine worked out once: bands that move need a new filter every few
    /// milliseconds, and the build's own takes longer than that in a debug build (PeqLinearLiveTests holds the two together).
    /// </summary>
    internal sealed class PeqKernels
    {
        private static readonly ConcurrentDictionary<(string Quality, int Rate), PeqKernels> Made = new();

        private readonly int taps, size;
        private readonly double[] sin1, cos1, sin2, cos2, window, turnRe, turnIm;
        private readonly int[] order;

        private PeqKernels(string quality, int rate)
        {
            taps = PeqLinear.Taps(quality);
            size = 1;
            while (size < 2 * taps) size <<= 1;
            int bins = (size / 2) + 1;
            (sin1, cos1, sin2, cos2) = (new double[bins], new double[bins], new double[bins], new double[bins]);
            for (int k = 0; k < bins; k++)
            {
                double w = 2 * Math.PI * Math.Max(1e-3, (double)k * rate / size) / rate;
                (sin1[k], cos1[k]) = EngineMath.SinCos(w);
                (sin2[k], cos2[k]) = EngineMath.SinCos(2 * w);
            }

            window = new double[taps + 1];
            for (int j = 0; j <= taps; j++) window[j] = 0.42 - (0.5 * EngineMath.Cos(2 * Math.PI * j / taps)) + (0.08 * EngineMath.Cos(4 * Math.PI * j / taps));
            (turnRe, turnIm) = (new double[size], new double[size]);   // the turns of a step of half h stand from h on
            for (int half = 1; half < size; half <<= 1)
            {
                for (int k = 0; k < half; k++) (turnIm[half + k], turnRe[half + k]) = EngineMath.SinCos(2 * Math.PI * k / (2 * half));
            }

            order = new int[size];
            for (int i = 1, j = 0; i < size; i++)
            {
                int bit = size >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                order[i] = j;
            }
        }

        public static PeqKernels Of(string quality, int rate) => Made.GetOrAdd((quality, rate), k => new PeqKernels(k.Quality, k.Rate));

        /// <summary>The filter of a set of bands (taps + 1 points).</summary>
        /// <param name="bands">The bands, with fixed values.</param>
        /// <param name="rate">The rate.</param>
        public double[] Kernel(IReadOnlyList<PeqRenderer.BandTwo> bands, int rate)
        {
            (double B0, double B1, double B2, double A1, double A2)[] stages =
                [.. bands.SelectMany(b => PeqRenderer.Stages(b.Type, b.Slope, b.Hz, b.Gain, b.Q, rate))];
            double[] re = new double[size], im = new double[size];
            for (int k = 0; k <= size / 2; k++)
            {
                double power = 1, s1 = sin1[k], c1 = cos1[k], s2 = sin2[k], c2 = cos2[k];
                foreach ((double b0, double b1, double b2, double a1, double a2) in stages)
                {
                    double nr = b0 + (b1 * c1) + (b2 * c2), ni = -(b1 * s1) - (b2 * s2), dr = 1 + (a1 * c1) + (a2 * c2), di = -(a1 * s1) - (a2 * s2);
                    power *= ((nr * nr) + (ni * ni)) / Math.Max(1e-24, (dr * dr) + (di * di));
                }

                double m = bands.Count == 0 ? 1 : EngineMath.Pow(power, 0.5);
                re[order[k]] = m;
                if (k > 0 && k < size / 2) re[order[size - k]] = m;
            }

            for (int half = 1; half < size; half <<= 1)
            {
                for (int i = 0; i < size; i += 2 * half)
                {
                    for (int k = 0; k < half; k++)
                    {
                        int a = i + k, b = a + half;
                        double wr = turnRe[half + k], wi = turnIm[half + k];
                        double tr = (re[b] * wr) - (im[b] * wi), ti = (re[b] * wi) + (im[b] * wr);
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
                }
            }

            double[] kernel = new double[taps + 1];
            int middle = taps / 2;
            for (int j = 0; j <= taps; j++) kernel[j] = re[(j - middle + size) % size] / size * window[j];
            return kernel;
        }
    }

    /// <summary>A filter as the spectra of its partitions.</summary>
    private sealed class PeqSpectrum(int taps)
    {
        public int Parts { get; } = (taps / PartitionFft.Part) + 1;

        public double[] Re { get; } = new double[((taps / PartitionFft.Part) + 1) * PartitionFft.Bins];

        public double[] Im { get; } = new double[((taps / PartitionFft.Part) + 1) * PartitionFft.Bins];

        /// <summary>Puts a filter in (taps + 1 points).</summary>
        public void Set(double[] kernel)
        {
            double[] re = new double[PartitionFft.Size], im = new double[PartitionFft.Size];
            for (int p = 0; p < Parts; p++)
            {
                Array.Clear(re);
                Array.Clear(im);
                int from = p * PartitionFft.Part;
                Array.Copy(kernel, from, re, 0, Math.Min(PartitionFft.Part, kernel.Length - from));
                PartitionFft.Shared.Run(re, im, false);
                Array.Copy(re, 0, Re, p * PartitionFft.Bins, PartitionFft.Bins);
                Array.Copy(im, 0, Im, p * PartitionFft.Bins, PartitionFft.Bins);
            }
        }

        public void CopyFrom(PeqSpectrum other)
        {
            Array.Copy(other.Re, Re, Re.Length);
            Array.Copy(other.Im, Im, Im.Length);
        }
    }

    /// <summary>The past of one channel as spectra, and its convolution with a filter: the frames of the newest partition.</summary>
    private sealed class PeqLine(int taps)
    {
        private readonly PeqSpectrum past = new(taps);
        private readonly double[] window = new double[PartitionFft.Size], re = new double[PartitionFft.Size], im = new double[PartitionFft.Size];
        private int newest;

        public void Clear()
        {
            Array.Clear(window);
            Array.Clear(past.Re);
            Array.Clear(past.Im);
        }

        public void Push(double[] x)
        {
            Array.Copy(window, PartitionFft.Part, window, 0, PartitionFft.Part);
            Array.Copy(x, 0, window, PartitionFft.Part, PartitionFft.Part);
            Array.Copy(window, re, re.Length);
            Array.Clear(im);
            PartitionFft.Shared.Run(re, im, false);
            newest = (newest + 1) % past.Parts;
            Array.Copy(re, 0, past.Re, newest * PartitionFft.Bins, PartitionFft.Bins);
            Array.Copy(im, 0, past.Im, newest * PartitionFft.Bins, PartitionFft.Bins);
        }

        public void Convolve(PeqSpectrum filter, double[] y)
        {
            Array.Clear(re);
            Array.Clear(im);
            for (int p = 0; p < filter.Parts; p++)
            {
                int from = (newest - p + past.Parts) % past.Parts * PartitionFft.Bins, at = p * PartitionFft.Bins;
                ReadOnlySpan<double> xr = past.Re.AsSpan(from, PartitionFft.Bins), xi = past.Im.AsSpan(from, PartitionFft.Bins);
                ReadOnlySpan<double> hr = filter.Re.AsSpan(at, PartitionFft.Bins), hi = filter.Im.AsSpan(at, PartitionFft.Bins);
                for (int k = 0; k < PartitionFft.Bins; k++)
                {
                    re[k] += (xr[k] * hr[k]) - (xi[k] * hi[k]);
                    im[k] += (xr[k] * hi[k]) + (xi[k] * hr[k]);
                }
            }

            for (int k = 1; k < PartitionFft.Part; k++) (re[PartitionFft.Size - k], im[PartitionFft.Size - k]) = (re[k], -im[k]);
            PartitionFft.Shared.Run(re, im, true);
            Array.Copy(re, PartitionFft.Part, y, 0, PartitionFft.Part);
        }
    }

    /// <summary>A filter that stands still, worked out on another thread and shared by the twins with the same bands (a knob that is dragged makes many).</summary>
    private sealed class PeqFilter
    {
        private static readonly ConcurrentDictionary<string, PeqFilter> Made = new(StringComparer.Ordinal);

        private readonly Task<PeqSpectrum> work;

        private PeqFilter(IReadOnlyList<PeqRenderer.BandTwo> bands, string quality, int rate) => work = Task.Run(() =>
        {
            PeqSpectrum made = new(PeqLinear.Taps(quality));
            made.Set(PeqKernels.Of(quality, rate).Kernel(bands, rate));
            return made;
        });

        public bool Ready => work.IsCompleted;

        /// <summary>Gets the filter; a chain that starts waits for it before it plays.</summary>
        public PeqSpectrum Spectrum => work.GetAwaiter().GetResult();

        public static PeqFilter Of(IReadOnlyList<PeqRenderer.BandTwo> bands, string quality, int rate)
        {
            if (Made.Count > 32) Made.Clear();   // a twin keeps the filters it holds
            string key = string.Create(CultureInfo.InvariantCulture, $"{quality} {rate}")
                + string.Concat(bands.Select(b => string.Create(CultureInfo.InvariantCulture, $"|{b.Type} {b.Slope} {b.Hz:R} {b.Gain:R} {b.Q:R}")));
            return Made.GetOrAdd(key, _ => new PeqFilter(bands, quality, rate));
        }
    }

    /// <summary>Which take frame a frame of the stream is: the places where the take jumped (the next lap of a loop) while the sound rang on.</summary>
    private sealed class PeqPlaces
    {
        private const int Kept = 64;
        private readonly long[] from = new long[Kept], shift = new long[Kept];
        private int count;

        public void Clear() => count = 0;

        public void Jump(long at, long take)
        {
            from[count % Kept] = at;
            shift[count % Kept] = take - at;
            count++;
        }

        /// <summary>The take frame of a stream frame, the number of its lap, and how many frames follow it in the same lap.</summary>
        public long At(long frame, out int lap, out long left)
        {
            left = long.MaxValue;
            lap = count - 1;
            while (lap > 0 && lap > count - Kept && from[lap % Kept] > frame) lap--;
            if (lap < count - 1) left = from[(lap + 1) % Kept] - frame;
            return Math.Max(0, frame + shift[lap % Kept]);
        }
    }

    /// <summary>One part of the peq (left, right, mid or side) with bands that move: a filter per grid point of the take, made on a worker.</summary>
    private sealed class PeqMovingPart : IThreadPoolWorkItem
    {
        private const int Slots = 24, Free = 0, Queued = 1, Running = 2, Done = 3, Failed = 4;

        // how long the thread that plays waits for a filter the worker is busy with before it makes the filter itself (2 ms)
        private static readonly long WaitTicks = Stopwatch.Frequency / 500;

        private readonly int grid, middle, rate, ahead, taps;
        private readonly Slot[] slots;
        private readonly double[][] sound = [.. Enumerable.Range(0, 4).Select(_ => new double[PartitionFft.Part])];
        private readonly (int Lap, long Point)[] sounds = new (int, long)[4];
        private readonly double[] env;
        private readonly double[][][] det;
        private Designer worker, inline;
        private PeqRenderer.BandTwo[] heard;   // the bands as the audio thread reads them (the place where a dynamic band listens)
        private (double Attack, double Release)[] times;
        private readonly (double B0, double B1, double B2, double A1, double A2)[] listen;
        private long asked, ring;
        private int lastLap = -1, scheduled;
        private long late, self;
        private Action<long, bool>? hook;   // tests only (IWorkerSeam)
        private bool waits, plainAfterJump;
        private Slot? last;   // the filter that was heard last; when live play does not wait, it stays until a newer one is ready
        private PeqSpectrum? flat;

        public PeqMovingPart(Func<PeqRenderer.BandTwo[]> read, string quality, int rate, int channels, string notReady)
        {
            this.rate = rate;
            taps = PeqLinear.Taps(quality);
            NotReady = notReady;
            grid = PeqLinearMoving.Grid(quality);
            middle = PeqLinear.Delay(quality);
            (worker, inline, heard) = (new Designer(read(), quality, rate), new Designer(read(), quality, rate), read());
            times = TimesOf(heard, rate);
            ahead = heard.Any(b => b.Dynamic != "off") ? 0 : 2;   // a curve is known before it is heard, a level is not
            slots = [.. Enumerable.Range(0, Slots).Select(_ => new Slot(PeqLinear.Taps(quality), heard.Length))];
            env = new double[heard.Length];
            det = [.. heard.Select(_ => Enumerable.Range(0, channels).Select(_ => new double[4]).ToArray())];
            listen = new (double, double, double, double, double)[heard.Length];
            Clear();
        }

        public long Late => Interlocked.Read(ref late);

        /// <summary>
        /// Sets what happens when a filter is not ready (<see cref="LiveNotReady"/>). Wait: the thread that plays waits for it and makes it itself (the
        /// exact sound, which can stop for a moment). Inexact and dry: it goes on with the filter it heard last, without a wait and without a design, and
        /// counts it (<see cref="Late"/>); the curve is back at its place with the first filter that is ready again. After a jump the filter heard last is
        /// of another place: inexact keeps it, dry is the sound itself (at the delay of the filter) until one is ready. Set where the effect is made.
        /// </summary>
        public string NotReady
        {
            set
            {
                waits = value == LiveNotReady.Wait;
                plainAfterJump = value == LiveNotReady.Dry;
                if (waits || flat is not null) return;
                // before the first filter is ready there is nothing heard yet: the sound itself, at the place the filter would give it
                double[] one = new double[taps + 1];
                one[taps / 2] = 1;
                flat = new PeqSpectrum(taps);
                flat.Set(one);
            }
        }

        public long Self => Interlocked.Read(ref self);

        public bool Idle => Volatile.Read(ref scheduled) == 0 && Next() is null;

        public void BeforeWork(Action<long, bool>? call) => Volatile.Write(ref hook, call);

        public bool Fits(PeqMovingPart other) => heard.Select(b => b.Dynamic != "off").SequenceEqual(other.heard.Select(b => b.Dynamic != "off"));

        /// <summary>
        /// The next filters are made from the values of another part; what was asked before stays (a slot keeps the makers it was asked with, also when
        /// it is made after the turn), so the sound moves from one to the other at the same frame whenever the worker gets to it.
        /// </summary>
        public void Take(PeqMovingPart fresh)
        {
            (worker, inline, heard, times) = (fresh.worker, fresh.inline, fresh.heard, fresh.times);
            Array.Copy(fresh.listen, listen, listen.Length);
        }

        // by the thread that pulls, or before anybody does (IStreamingEffect.Reset); only the worker of the filters may be busy meanwhile
        public void Clear()
        {
            foreach (Slot s in slots)
            {
                // a filter the worker is busy with is not waited for: it loses its number, so it is never found, and its slot is asked again later
                if (Interlocked.CompareExchange(ref s.State, Free, Queued) == Running) (s.Number, s.Lap) = (-1, int.MinValue);
                else Volatile.Write(ref s.State, Free);
            }

            if (plainAfterJump) last = null;
            lastLap = -1;
            Array.Clear(env);
            foreach (double[] d in det.SelectMany(d => d)) Array.Clear(d);
            for (int k = 0; k < heard.Length; k++) listen[k] = PeqRenderer.DetectorStage(heard[k].Type, Math.Clamp(heard[k].Hz, 20, 20000), heard[k].Q, rate);
        }

        /// <summary>Reads the next partition of input: asks for the filters of the grid points in it, and follows the level for the dynamic bands.</summary>
        public void Read(PeqPlaces places, long at, double[][] x, bool both)
        {
            for (int i = 0; i < PartitionFft.Part; i++)
            {
                if (at + i < 0) continue;
                long take = places.At(at + i, out int lap, out _);
                if (lap != lastLap)
                {
                    lastLap = lap;
                    for (int a = 0; a <= ahead; a++) Ask(lap, (take / grid) + a);
                    if (take % grid == 0) Retune(take);
                }
                else if (take % grid == 0)
                {
                    Ask(lap, (take / grid) + ahead);
                    Retune(take);
                }

                for (int k = 0; k < heard.Length; k++)
                {
                    if (heard[k].Dynamic == "off") continue;
                    double peak = 0;
                    ref (double B0, double B1, double B2, double A1, double A2) dc = ref listen[k];
                    int channels = both && heard[k].Stereo == "stereo" ? 2 : 1;
                    for (int c = 0; c < channels; c++)
                    {
                        double v = x[c][i];
                        double[] ds = det[k][c];
                        double o = (dc.B0 * v) + (dc.B1 * ds[0]) + (dc.B2 * ds[1]) - (dc.A1 * ds[2]) - (dc.A2 * ds[3]);
                        (ds[1], ds[0], ds[3], ds[2]) = (ds[0], v, ds[2], o);
                        peak = Math.Max(peak, Math.Abs(o));
                    }

                    (double attack, double release) = times[k];
                    env[k] = peak > env[k] ? (attack * env[k]) + ((1 - attack) * peak) : (release * env[k]) + ((1 - release) * peak);
                }
            }
        }

        /// <summary>The partition that comes out: the two filters around each sample, crossfaded with a straight line.</summary>
        public void Write(PeqPlaces places, long at, PeqLine line, double[] y)
        {
            Array.Clear(y);
            for (int i = 0; i < sounds.Length; i++) sounds[i] = (-1, 0);
            int used = 0;
            for (int i = 0; i < PartitionFft.Part;)
            {
                long frame = at - middle + i;
                if (frame < 0)
                {
                    i++;
                    continue;
                }

                long take = places.At(frame, out int lap, out long left), point = take / grid;
                int run = (int)Math.Min(Math.Min(PartitionFft.Part - i, grid - (take % grid)), left);
                for (long j = point; j <= point + 1; j++)
                {
                    int s = Array.IndexOf(sounds, (lap, j));
                    if (s < 0)
                    {
                        s = used++ % sounds.Length;
                        sounds[s] = (lap, j);
                        line.Convolve(Filter(lap, j), sound[s]);
                    }

                    double[] from = sound[s];
                    for (int n = 0; n < run; n++) y[i + n] += (grid - Math.Abs(take + n - (j * grid))) / (double)grid * from[i + n];
                }

                i += run;
            }
        }

        public void Execute()
        {
            while (true)
            {
                Volatile.Read(ref hook)?.Invoke(-1, true);
                while (Next() is { } s)
                {
                    if (Interlocked.CompareExchange(ref s.State, Running, Queued) != Queued) continue;
                    int end = Failed;
                    try
                    {
                        Volatile.Read(ref hook)?.Invoke(s.Point, true);
                        s.ByWorker!.Make(s.Point, s.Env, s.Filter);
                        end = Done;
                    }
                    catch
                    {
                        // an exception here would end the program: the thread that plays makes this filter itself and gets what is wrong where it shows
                    }

                    Volatile.Write(ref s.State, end);
                }

                Volatile.Write(ref scheduled, 0);
                if (Next() is null || Interlocked.CompareExchange(ref scheduled, 1, 0) != 0) return;
            }
        }

        private static (double Attack, double Release)[] TimesOf(PeqRenderer.BandTwo[] bands, int rate) =>
            [.. bands.Select(b => (EngineMath.Exp(-1 / (Math.Max(0.1, b.AttackMs) * 0.001 * rate)), EngineMath.Exp(-1 / (Math.Max(1, b.ReleaseMs) * 0.001 * rate))))];

        // the detector of a dynamic band whose frequency or Q moves is tuned at the grid points, as the build does
        private void Retune(long take)
        {
            for (int k = 0; k < heard.Length; k++)
            {
                PeqRenderer.BandTwo b = heard[k];
                if (b.Dynamic == "off" || (b.HzLive is null && b.QLive is null)) continue;
                listen[k] = PeqRenderer.DetectorStage(
                    b.Type, Math.Clamp(b.HzLive?.Invoke(take) ?? b.Hz, 20, 20000), Math.Clamp(b.QLive?.Invoke(take) ?? b.Q, 0.1, 18), rate);
            }
        }

        private Slot? Next()
        {
            Slot? first = null;
            foreach (Slot s in slots)
            {
                if (Volatile.Read(ref s.State) == Queued && (first is null || s.Number < first.Number)) first = s;
            }

            return first;
        }

        private void Ask(int lap, long point)
        {
            // a slot the worker is busy with is left to it and the next one is taken, so asking never waits (the worker holds one slot at a time)
            // and so is the filter that was heard last when live play does not wait: it stays whole until a newer one is ready
            Slot s;
            do
            {
                s = slots[ring++ % Slots];
            }
            while ((!waits && ReferenceEquals(s, last)) || Interlocked.CompareExchange(ref s.State, Free, Queued) == Running);

            (s.Number, s.Lap, s.Point, s.ByWorker, s.ByCaller) = (asked++, lap, point, worker, inline);
            Array.Copy(env, s.Env, env.Length);
            Volatile.Write(ref s.State, Queued);
            if (Interlocked.CompareExchange(ref scheduled, 1, 0) == 0) ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        // the filter of a grid point, the same one whoever makes it: one that is not ready is made here, and one the worker is busy with is waited for
        // a short while and then made here as well. The answer is used at once (the next call may give the same memory again).
        private PeqSpectrum Filter(int lap, long point)
        {
            bool anyLap = ahead > 0;   // without a dynamic band the filter of a grid point is the same in every lap
            Slot? found = null, newest = null;
            foreach (Slot s in slots)
            {
                if (Volatile.Read(ref s.State) == Free || s.Number < 0) continue;
                if (newest is null || s.Number > newest.Number) newest = s;
                if (s.Point != point || (s.Lap != lap && !anyLap)) continue;
                bool own = s.Lap == lap, had = found?.Lap == lap;
                if (found is null || (own && !had) || (own == had && s.Number > found.Number)) found = s;
            }

            // laps shorter than the filter can use up the slots. A band on a curve then takes the filter of its grid point from another lap (the same
            // filter); with a dynamic band the level of the lap is gone and the newest filter stands in (the one approximation, see Exact).
            Slot use = found ?? newest!;
            int state = Volatile.Read(ref use.State);
            if (state == Done)
            {
                last = use;
                return use.Filter;
            }

            Interlocked.Increment(ref late);
            if (!waits) return last?.Filter ?? flat!;   // no wait and no design on the thread that plays
            if (state is Queued or Failed && Interlocked.CompareExchange(ref use.State, Running, state) == state)
            {
                Interlocked.Increment(ref self);
                try
                {
                    Volatile.Read(ref hook)?.Invoke(use.Point, false);
                    use.ByCaller!.Make(use.Point, use.Env, use.Filter);
                }
                catch
                {
                    Volatile.Write(ref use.State, Failed);   // never left as running: the next call tries again, and a seek clears it
                    throw;
                }

                Volatile.Write(ref use.State, Done);
                return use.Filter;
            }

            long until = Stopwatch.GetTimestamp() + WaitTicks;
            SpinWait spin = default;
            while (Volatile.Read(ref use.State) == Running && Stopwatch.GetTimestamp() < until) spin.SpinOnce(-1);
            if (Volatile.Read(ref use.State) == Done) return use.Filter;
            Interlocked.Increment(ref self);
            Volatile.Read(ref hook)?.Invoke(use.Point, false);
            return use.ByCaller!.Own(use.Point, use.Env);   // the worker stands still or failed: the same filter, in the caller's own memory
        }

        private sealed class Slot(int taps, int bands)
        {
            public int State;

            public PeqSpectrum Filter { get; } = new(taps);

            public double[] Env { get; } = new double[bands];

            public long Number { get; set; }

            public int Lap { get; set; }

            public long Point { get; set; }

            /// <summary>Gets or sets who makes it on the worker and who on the thread that plays: those of the turn it was asked in.</summary>
            public Designer? ByWorker { get; set; }

            public Designer? ByCaller { get; set; }
        }

        // makes the filter of a grid point; used by one thread at a time (its curves keep their place)
        private sealed class Designer(PeqRenderer.BandTwo[] bands, string quality, int rate)
        {
            private readonly PeqSpectrum last = new(PeqLinear.Taps(quality));
            private PeqRenderer.BandTwo[]? lastBands;

            public void Make(long point, double[] env, PeqSpectrum into) => into.CopyFrom(Own(point, env));

            /// <summary>The filter in the designer's own memory, which holds until it makes the next one.</summary>
            public PeqSpectrum Own(long point, double[] env)
            {
                long take = point * PeqLinearMoving.Grid(quality);
                PeqRenderer.BandTwo[] now = new PeqRenderer.BandTwo[bands.Length];
                for (int k = 0; k < now.Length; k++)
                {
                    PeqRenderer.BandTwo b = bands[k];
                    now[k] = PeqLinearMoving.Fixed(
                        b with { HzCurve = One(b.HzLive, take), GainCurve = One(b.GainLive, take), QCurve = One(b.QLive, take) }, env[k], rate);
                }

                if (lastBands is null || !now.AsSpan().SequenceEqual(lastBands))
                {
                    last.Set(PeqKernels.Of(quality, rate).Kernel(now, rate));
                    lastBands = now;
                }

                return last;
            }

            private static double[]? One(Func<long, double>? live, long take) => live is null ? null : [live(take)];
        }
    }

    /// <summary>The peq 2.0 in linear phase as a live twin: left and right, then mid and side, each with its own filter.</summary>
    private sealed class PeqLinearStream : IRetunableEffect, IFloatStreamingEffect, IInputGatedFloat, IOffThreadEffect, IWorkerSeam
    {
        private const int Left = 0, Right = 1, Mid = 2, Side = 3, FadeParts = 4;

        private readonly bool stereo, second;
        private readonly string quality;
        private readonly int rate, middle;
        private readonly PeqLine[] lines;
        private readonly PeqMovingPart?[] moving;
        private readonly PeqPlaces places = new();
        private readonly double[][] input, output, mix, other;
        private readonly double[] scratch = new double[PartitionFft.Part];
        private Tune tune;
        private Tune? wanted;   // the newest turn of a knob; it is heard when its filters are ready and the turn before it has faded in
        private Tune? next;
        private int faded;
        private long at;   // the stream frame of the partition that is gathered
        private int filled;
        private long expected = -1;

        public PeqLinearStream(Func<List<PeqRenderer.BandTwo>> read, Ample.Audio.Voice.PeqPatch patch, int rate, bool stereo, string notReady)
        {
            (this.rate, this.stereo, quality) = (rate, stereo, patch.Quality);
            middle = PeqLinear.Delay(quality);
            List<PeqRenderer.BandTwo> bands = read();
            second = stereo && bands.Any(b => b.Stereo is "mid" or "side");
            int parts = !stereo ? 1 : second ? 4 : 2;
            moving = new PeqMovingPart?[parts];
            PeqFilter?[] filters = new PeqFilter?[parts];
            for (int p = 0; p < parts; p++)
            {
                int part = p;
                PeqRenderer.BandTwo[] Of(List<PeqRenderer.BandTwo> all) => [.. all.Where(b => In(b, part, stereo))];
                PeqRenderer.BandTwo[] own = Of(bands);
                if (own.Any(b => b.HzLive is not null || b.GainLive is not null || b.QLive is not null || b.Dynamic != "off"))
                {
                    moving[p] = new PeqMovingPart(() => Of(read()), quality, rate, stereo && p < Mid ? 2 : 1, notReady);
                }
                else filters[p] = PeqFilter.Of(own, quality, rate);
            }

            tune = new Tune(filters, patch.OutputGainDb == 0 ? 1 : EngineMath.Exp10(patch.OutputGainDb / 20));
            lines = [.. Enumerable.Range(0, parts).Select(_ => new PeqLine(PeqLinear.Taps(quality)))];
            double[][] Buffers(int count) => [.. Enumerable.Range(0, count).Select(_ => new double[PartitionFft.Part])];
            (input, output, mix, other) = (Buffers(2), Buffers(2), Buffers(2), Buffers(2));
        }

        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool InputGated { get; set; }

        public string BlockType => "peq";

        // Every sample is made with the filter of its own grid point and of the turn it was asked in, whoever made it and whenever: a late filter is
        // made by the caller, never replaced by another one, live and in a render alike. Outside the build's sound: the frames that ring on over a
        // jump, and laps shorter than the filter with a dynamic band (the level of a lap is kept for 24 asks, then the newest filter stands in, the
        // same one in every run). After MemoryOf frames of one place the sound is the build again (PeqLinearWorkerTests).
        // That is the effect as it is made by everyone but the host of live play, and by that host for a project that says "wait". A project that says
        // "dry" or "inexact" (LiveNotReady) trades it for a sound that never stops: a filter that is not ready is not made here, the one heard last goes
        // on, and it is counted (LateBlocks). The answer stays true: with a worker that keeps up the sound is the same.
        public bool Exact => true;

        public int LatencyFrames => (second ? 2 * middle : middle) + PartitionFft.Part;

        public long LateBlocks => moving.Sum(m => m?.Late ?? 0);

        public long InlineBlocks => moving.Sum(m => m?.Self ?? 0);

        public bool WorkerIdle => moving.All(m => m?.Idle ?? true);

        public void BeforeWork(Action<long, bool>? hook)
        {
            foreach (PeqMovingPart? m in moving) m?.BeforeWork(hook);
        }

        public void WhenNotReady(string choice)
        {
            foreach (PeqMovingPart? m in moving)
            {
                if (m is not null) m.NotReady = choice;
            }
        }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not PeqLinearStream o || o.quality != quality || o.rate != rate || o.stereo != stereo || o.second != second || o.Floats != Floats) return false;
            for (int p = 0; p < moving.Length; p++)
            {
                if ((moving[p] is null) != (o.moving[p] is null) || (moving[p] is { } own && !own.Fits(o.moving[p]!))) return false;
            }

            for (int p = 0; p < moving.Length; p++) moving[p]?.Take(o.moving[p]!);
            wanted = o.tune;
            return true;
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            Place(takeFrame, frames);
            for (int f = 0; f < frames; f++)
            {
                (double l, double r) = Next(interleaved[2 * f] * 32768.0, interleaved[(2 * f) + 1] * 32768.0);
                (interleaved[2 * f], interleaved[(2 * f) + 1]) = ((float)(l / 32768.0), (float)(r / 32768.0));
            }
        }

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, -1);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            Place(takeFrame, frames);
            for (int f = 0; f < frames; f++)
            {
                (double l, double r) = Next(interleaved[2 * f], interleaved[(2 * f) + 1]);
                (interleaved[2 * f], interleaved[(2 * f) + 1]) = (FixedAudio.Clip((long)Math.Round(l)), FixedAudio.Clip((long)Math.Round(r)));
            }
        }

        public void Reset()
        {
            foreach (PeqLine l in lines) l.Clear();
            foreach (PeqMovingPart? m in moving) m?.Clear();
            foreach (double[] b in output) Array.Clear(b);
            places.Clear();
            (tune, wanted, next, faded) = (wanted ?? next ?? tune, null, null, 0);
            (at, filled, expected) = (0, 0, -1);
        }

        private static bool In(PeqRenderer.BandTwo b, int part, bool stereo) => part switch
        {
            _ when !stereo => b.Stereo != "side",
            Left => b.Stereo is "stereo" or "left",
            Right => b.Stereo is "stereo" or "right",
            Mid => b.Stereo == "mid",
            _ => b.Stereo == "side",
        };

        private void Place(long takeFrame, int frames)
        {
            if (takeFrame < 0) takeFrame = Math.Max(0, expected);
            if (takeFrame != expected) places.Jump(at + filled, takeFrame);
            expected = takeFrame + frames;
        }

        private (double Left, double Right) Next(double left, double right)
        {
            (double l, double r) = (output[0][filled], output[stereo ? 1 : 0][filled]);
            (input[0][filled], input[1][filled]) = (left, right);
            if (++filled == PartitionFft.Part)
            {
                Turn();
                filled = 0;
                at += PartitionFft.Part;
            }

            return (l, r);
        }

        // one partition came in: the partition that is half a filter older goes out
        private void Turn()
        {
            if (next is null && wanted is { Ready: true } turned) (next, wanted, faded) = (turned, null, 0);
            int channels = stereo ? 2 : 1;
            for (int c = 0; c < channels; c++)
            {
                other[0] = input[c];
                other[1] = input[1 - c];
                Run(c, at, other, output[c], stereo);
            }

            if (second)
            {
                long from = at - middle;
                for (int i = 0; i < PartitionFft.Part; i++)
                {
                    bool before = from + i < 0;   // the build has nothing before the first frame of the sound
                    mix[0][i] = before ? 0 : (output[0][i] + output[1][i]) * 0.5;
                    mix[1][i] = before ? 0 : (output[0][i] - output[1][i]) * 0.5;
                }

                for (int c = 0; c < 2; c++)
                {
                    other[0] = mix[c];
                    Run(Mid + c, from, other, output[c], false);
                }

                for (int i = 0; i < PartitionFft.Part; i++)
                {
                    double m = output[0][i], s = output[1][i];
                    (output[0][i], output[1][i]) = (m + s, m - s);
                }
            }

            for (int c = 0; c < channels; c++)
            {
                double[] y = output[c];
                if (next is { } n) for (int i = 0; i < y.Length; i++) y[i] *= tune.Gain + ((n.Gain - tune.Gain) * Share(i));
                else if (tune.Gain != 1) for (int i = 0; i < y.Length; i++) y[i] *= tune.Gain;
            }

            if (next is not null && ++faded == FadeParts) (tune, next) = (next, null);
        }

        // how much of the new filters is heard at a sample of this partition
        private double Share(int i) => ((faded * PartitionFft.Part) + i + 1) / (double)(FadeParts * PartitionFft.Part);

        private void Run(int part, long from, double[][] x, double[] y, bool both)
        {
            PeqLine line = lines[part];
            line.Push(x[0]);
            if (moving[part] is { } m)
            {
                m.Read(places, from, x, both);
                m.Write(places, from, line, y);
                return;
            }

            PeqSpectrum now = tune.Filters[part]!.Spectrum;
            line.Convolve(now, y);
            if (next?.Filters[part]!.Spectrum is not { } then || ReferenceEquals(then, now)) return;
            line.Convolve(then, scratch);
            for (int i = 0; i < y.Length; i++) y[i] += (scratch[i] - y[i]) * Share(i);
        }

        // the filters that stand still and the gain after them
        private sealed record Tune(PeqFilter?[] Filters, double Gain)
        {
            public bool Ready
            {
                get
                {
                    foreach (PeqFilter? f in Filters) if (f is { Ready: false }) return false;
                    return true;
                }
            }
        }
    }
}
