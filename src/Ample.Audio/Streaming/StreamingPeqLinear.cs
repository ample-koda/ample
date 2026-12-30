using System.Collections.Concurrent;
using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

/// <summary>
/// The live linear phase of the peq 2.0 (L-06): the filters of the build (<see cref="PeqLinear"/>, <see cref="PeqLinearMoving"/>) run in small partitions, so the
/// sound comes out half a filter and one partition late instead of a whole block of the build. A filter is never worked out on the audio thread, unless a
/// worker is too late with one that moves (<see cref="IOffThreadEffect"/> counts it).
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

        return refused ? Refused.Instance : new PeqLinearStream(Read, patch, rate, stereo) { Floats = FloatsOf("peq", timing) };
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
        private const int Slots = 24, Free = 0, Queued = 1, Running = 2, Done = 3;

        private readonly int grid, middle, rate, ahead;
        private readonly Slot[] slots;
        private readonly double[][] sound = [.. Enumerable.Range(0, 4).Select(_ => new double[PartitionFft.Part])];
        private readonly (int Lap, long Point)[] sounds = new (int, long)[4];
        private readonly double[] env;
        private readonly double[][][] det;
        private Designer worker, inline;
        private PeqRenderer.BandTwo[] heard;   // the bands as the audio thread reads them (the place where a dynamic band listens)
        private (double Attack, double Release)[] times;
        private readonly (double B0, double B1, double B2, double A1, double A2)[] listen;
        private long asked;
        private int lastLap = -1, scheduled;
        private long late, self;

        public PeqMovingPart(Func<PeqRenderer.BandTwo[]> read, string quality, int rate, int channels)
        {
            this.rate = rate;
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

        public long Self => Interlocked.Read(ref self);

        public bool Fits(PeqMovingPart other) => heard.Select(b => b.Dynamic != "off").SequenceEqual(other.heard.Select(b => b.Dynamic != "off"));

        /// <summary>The next filters are made from the values of another part; what was asked before stays, so the sound moves from one to the other.</summary>
        public void Take(PeqMovingPart fresh)
        {
            Volatile.Write(ref worker, fresh.worker);
            (inline, heard, times) = (fresh.inline, fresh.heard, fresh.times);
            Array.Copy(fresh.listen, listen, listen.Length);
        }

        public void Clear()
        {
            SpinWait spin = default;
            foreach (Slot s in slots)
            {
                while (Volatile.Read(ref s.State) == Running) spin.SpinOnce();
                if (Interlocked.CompareExchange(ref s.State, Free, Queued) == Running) while (Volatile.Read(ref s.State) == Running) spin.SpinOnce();
                Volatile.Write(ref s.State, Free);
            }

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
                while (Next() is { } s)
                {
                    if (Interlocked.CompareExchange(ref s.State, Running, Queued) != Queued) continue;
                    Volatile.Read(ref worker).Make(s.Point, s.Env, s.Filter);
                    Volatile.Write(ref s.State, Done);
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
            Slot s = slots[asked % Slots];
            SpinWait spin = default;
            while (Volatile.Read(ref s.State) == Running) spin.SpinOnce(-1);
            if (Interlocked.CompareExchange(ref s.State, Free, Queued) == Running) while (Volatile.Read(ref s.State) == Running) spin.SpinOnce(-1);
            (s.Number, s.Lap, s.Point) = (asked++, lap, point);
            Array.Copy(env, s.Env, env.Length);
            Volatile.Write(ref s.State, Queued);
            if (Interlocked.CompareExchange(ref scheduled, 1, 0) == 0) ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        // the filter of a grid point; one that is not ready is made here, or waited for when the worker already makes it
        private PeqSpectrum Filter(int lap, long point)
        {
            Slot? found = null, newest = null;
            foreach (Slot s in slots)
            {
                if (Volatile.Read(ref s.State) == Free) continue;
                if (newest is null || s.Number > newest.Number) newest = s;
                if (s.Lap == lap && s.Point == point && (found is null || s.Number > found.Number)) found = s;
            }

            Slot use = found ?? newest!;   // laps shorter than the filter can use up the slots: the newest filter then stands in
            if (Volatile.Read(ref use.State) == Done) return use.Filter;
            Interlocked.Increment(ref late);
            if (Interlocked.CompareExchange(ref use.State, Running, Queued) == Queued)
            {
                Interlocked.Increment(ref self);
                inline.Make(use.Point, use.Env, use.Filter);
                Volatile.Write(ref use.State, Done);
            }

            SpinWait spin = default;
            while (Volatile.Read(ref use.State) != Done) spin.SpinOnce(-1);
            return use.Filter;
        }

        private sealed class Slot(int taps, int bands)
        {
            public int State;

            public PeqSpectrum Filter { get; } = new(taps);

            public double[] Env { get; } = new double[bands];

            public long Number { get; set; }

            public int Lap { get; set; }

            public long Point { get; set; }
        }

        // makes the filter of a grid point; used by one thread at a time (its curves keep their place)
        private sealed class Designer(PeqRenderer.BandTwo[] bands, string quality, int rate)
        {
            private readonly PeqSpectrum last = new(PeqLinear.Taps(quality));
            private PeqRenderer.BandTwo[]? lastBands;

            public void Make(long point, double[] env, PeqSpectrum into)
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

                into.CopyFrom(last);
            }

            private static double[]? One(Func<long, double>? live, long take) => live is null ? null : [live(take)];
        }
    }

    /// <summary>The peq 2.0 in linear phase as a live twin: left and right, then mid and side, each with its own filter.</summary>
    private sealed class PeqLinearStream : IRetunableEffect, IFloatStreamingEffect, IInputGatedFloat, IOffThreadEffect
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

        public PeqLinearStream(Func<List<PeqRenderer.BandTwo>> read, Ample.Audio.Voice.PeqPatch patch, int rate, bool stereo)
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
                    moving[p] = new PeqMovingPart(() => Of(read()), quality, rate, stereo && p < Mid ? 2 : 1);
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

        public bool Exact => true;

        public int LatencyFrames => (second ? 2 * middle : middle) + PartitionFft.Part;

        public long LateBlocks => moving.Sum(m => m?.Late ?? 0);

        public long InlineBlocks => moving.Sum(m => m?.Self ?? 0);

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
