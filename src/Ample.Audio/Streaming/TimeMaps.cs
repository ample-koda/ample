using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Audio.Streaming;

/// <summary>The frames of the inputs a <see cref="TimeMap"/> reads: any frame it asked for, in any order, on the 16-bit scale (a float sample times 32768).</summary>
public interface ITimeFrames
{
    /// <summary>A sample of an input.</summary>
    /// <param name="input">The input: 0 is the sound, 1 the second one (the scratch sample of a rewind).</param>
    /// <param name="channel">The channel, 0 or 1 (a mono sound has both the same).</param>
    /// <param name="frame">The frame, inside the input.</param>
    /// <returns>The sample.</returns>
    double At(int input, int channel, long frame);
}

/// <summary>What the maps of a chop and a trim need from the whole take of their input before they can say what they play.</summary>
/// <param name="Left">The left channel on the 16-bit scale.</param>
/// <param name="Right">The right channel, or the left one again for a mono take.</param>
/// <param name="Stereo">Whether the take has two channels.</param>
public sealed record TimeTake(double[] Left, double[] Right, bool Stereo)
{
    /// <summary>A take as the engine reads it.</summary>
    /// <param name="wav">The file: 16-bit steps or floats.</param>
    /// <returns>The take.</returns>
    public static TimeTake Of(byte[] wav)
    {
        if (FloatTake.Is(wav))
        {
            (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(wav);
            double[] scaled = Scaled(left);
            return new TimeTake(scaled, stereo ? Scaled(right) : scaled, stereo);
        }

        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        return new TimeTake([.. both.Left.Select(v => (double)v)], [.. both.Right.Select(v => (double)v)], ChannelAudio.IsStereo(wav));
    }

    private static double[] Scaled(float[] samples) => [.. samples.Select(v => v * 32768.0)];
}

/// <summary>
/// The blocks that play their input in another order (reverse, rewind, chop, trim, a cut that loops) as a function of the place: which frames of the input a run of the output
/// is made of, and the run itself, sample for sample as the renderer of the build makes it. No state: any run, in any order, gives the same samples.
/// </summary>
public abstract class TimeMap
{
    /// <summary>Gets the block types that have a map.</summary>
    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(["reverse", "rewind", "chop", "trim", "cut"], StringComparer.Ordinal);

    /// <summary>Gets the frames of the output: the length of the take the build writes.</summary>
    public abstract long Length { get; }

    /// <summary>Gets whether the map reads its second input.</summary>
    public virtual bool ReadsSecond => false;

    /// <summary>Adds the frames of the inputs that a run of the output reads: no frame outside them is asked for.</summary>
    /// <param name="at">The first frame of the run.</param>
    /// <param name="frames">Its frames; the run lies inside the output.</param>
    /// <param name="into">The ranges are added here (from, up to and without to).</param>
    public abstract void Reads(long at, int frames, List<(int Input, long From, long To)> into);

    /// <summary>Makes a run of one channel, on the 16-bit scale and not rounded.</summary>
    /// <param name="at">The first frame of the run.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="source">The frames of the inputs.</param>
    /// <param name="into">The samples of the run.</param>
    public abstract void Render(long at, int channel, ITimeFrames source, Span<double> into);

    /// <summary>Whether the build must have made the whole take of the input first: a chop that looks for its slices, a trim that looks for its sound.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="text">The values of the block.</param>
    /// <returns>True when <see cref="Of"/> needs the take.</returns>
    public static bool NeedsTake(string type, Func<string, string> text) => type == "trim" || (type == "chop" && AutoSlices(Clean(text)("slices")));

    /// <summary>The map of a block; a value the build refuses is refused here with the same exception.</summary>
    /// <param name="type">The block type (one of <see cref="Types"/>).</param>
    /// <param name="text">The values of the block, else those of its template.</param>
    /// <param name="length">The frames of the input's take.</param>
    /// <param name="second">The frames of the second input's take, or -1 without one.</param>
    /// <param name="timing">The clock of the song.</param>
    /// <param name="maths">The maths of the block.</param>
    /// <param name="floats">Whether the build writes a float take for it.</param>
    /// <param name="legacySteps">Whether a chop has the steps of ample 3 (every step as long as the first).</param>
    /// <param name="take">The take of the input when <see cref="NeedsTake"/> asks for it.</param>
    /// <returns>The map, or null when the block has none with these values.</returns>
    public static TimeMap? Of(
        string type, Func<string, string> text, long length, long second, StreamTiming timing, SampleMath maths, bool floats, bool legacySteps = false, TimeTake? take = null)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(timing);
        Func<string, string> value = Clean(text);
        if (length <= 0 || length > int.MaxValue || value("enabled") == "off") return null;
        if (NeedsTake(type, text) && (take is null || take.Left.LongLength != length)) return null;
        return type switch
        {
            "reverse" => new ReverseMap(length),
            "cut" => new CutMap(length, timing.DeviceRate, value, text("loop") == "on"),
            // these two count in bars or beats: in a song that changes tempo their take plays
            "rewind" when timing.Song is null => new RewindMap(length, second, timing, value, maths),
            "chop" when timing.Song is null => new ChopMap(length, timing, value, legacySteps, take),
            "trim" => TrimMap.Of(value, timing, maths, floats, take!),
            _ => null,
        };
    }

    private static bool AutoSlices(string slices) => slices.Length == 0 || slices.Equals("auto", StringComparison.OrdinalIgnoreCase);

    private static Func<string, string> Clean(Func<string, string> text) => name => (text(name) ?? string.Empty).Trim().Trim('"').Trim();

    // the input backwards
    private sealed class ReverseMap(long length) : TimeMap
    {
        public override long Length => length;

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into) => into.Add((0, length - at - frames, length - at));

        public override void Render(long at, int channel, ITimeFrames source, Span<double> into)
        {
            for (int i = 0; i < into.Length; i++) into[i] = source.At(0, channel, length - 1 - at - i);
        }
    }

    // a stretch of the input from the start of the block, once or again and again (CutFloat.Place, AudioCut.Place without a crossfade)
    private sealed class CutMap : TimeMap
    {
        private readonly long length;
        private readonly int from;
        private readonly int kept;
        private readonly bool loop;

        public CutMap(long length, int rate, Func<string, string> value, bool loop)
        {
            this.length = length;
            (from, int to) = AudioCut.Range((int)length, rate, value("start"), value("end"), value("first"), value("last"));
            kept = to - from;
            this.loop = loop;   // the build reads this word as it is written
        }

        public override long Length => length;

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into)
        {
            for (long i = at, end = at + frames; i < end && kept > 0 && (loop || i < kept);)
            {
                long place = i % kept, n = Math.Min(kept - place, end - i);
                into.Add((0, from + place, from + place + n));
                if (n == kept) return;   // a whole pass: there is nothing else to read
                i += n;
            }
        }

        public override void Render(long at, int channel, ITimeFrames source, Span<double> into)
        {
            for (int i = 0; i < into.Length; i++)
            {
                long place = at + i;
                into[i] = kept == 0 || (!loop && place >= kept) ? 0 : source.At(0, channel, from + (place % kept));
            }
        }
    }

    // the stretch where the sound is (TrimBlock), with its two fades
    private sealed class TrimMap : TimeMap
    {
        private readonly int from;
        private readonly int kept;
        private readonly int fadeIn;
        private readonly int fadeOut;
        private readonly bool floats;

        private TrimMap(int from, int kept, int fadeIn, int fadeOut, bool floats) => (this.from, this.kept, this.fadeIn, this.fadeOut, this.floats) = (from, kept, fadeIn, fadeOut, floats);

        public static TrimMap Of(Func<string, string> value, StreamTiming timing, SampleMath maths, bool floats, TimeTake take)
        {
            short[] left = Steps(take.Left), right = take.Stereo ? Steps(take.Right) : left;
            TrimBlock.Kept kept = TrimBlock.Find(left, right, timing.DeviceRate, value, timing.SamplesPerBar, timing.FirstBar, maths);
            if (kept.Sections.Count == 0) return new TrimMap(0, left.Length, 0, 0, floats);   // no sound above the level: the build passes the input on
            int length = kept.To - kept.From;
            int fadeIn = TrimBlock.FadeLength(value("fadein"), length, timing.DeviceRate), fadeOut = TrimBlock.FadeLength(value("fadeout"), length, timing.DeviceRate);
            return new TrimMap(kept.From, length, Math.Min(length, fadeIn), Math.Min(length, fadeOut), floats);
        }

        public override long Length => kept;

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into) => into.Add((0, from + at, from + at + frames));

        public override void Render(long at, int channel, ITimeFrames source, Span<double> into)
        {
            for (int i = 0; i < into.Length; i++)
            {
                long place = at + i, left = kept - 1 - place;
                double value = source.At(0, channel, from + place);
                if (place < fadeIn) value = Faded(value, place * 65536 / fadeIn);
                if (left < fadeOut) value = Faded(value, left * 65536 / fadeOut);
                into[i] = value;
            }
        }

        // the build multiplies floats, or shifts whole steps
        private double Faded(double value, long gain) => floats ? (float)(value / 32768) * (gain / 65536f) * 32768.0 : (long)value * gain >> 16;

        private static short[] Steps(double[] scaled) => [.. scaled.Select(v => FloatTake.Round((float)(v / 32768)))];
    }

    // the slices of a chop on the beats of its pattern (Chop.Process), each as one hit
    private sealed class ChopMap : TimeMap
    {
        private readonly List<Hit> hits = [];
        private readonly long source;
        private readonly long length;
        private readonly int fade;
        private readonly int longest = 1;

        public ChopMap(long source, StreamTiming timing, Func<string, string> value, bool legacySteps, TimeTake? take)
        {
            this.source = source;
            int rate = timing.DeviceRate;
            double Number(string name, double fallback) => ExtraEffect.NumberOf(value(name), fallback);
            IReadOnlyList<int> starts = AutoSlices(value("slices"))
                ? Chop.AutoSlices(take!.Stereo ? [.. take.Left.Select((v, i) => (v + take.Right[i]) / 2)] : take.Left, rate, Number("sensitivity", 50), Number("gap", 150))
                : Chop.ParseStarts(value("slices"), rate, (int)source);
            IReadOnlyList<(int Slice, int Times)> pattern = Chop.ParsePattern(value("pattern"), starts.Count);
            double beats = Math.Max(0.0625, Number("step", 1)), gate = Math.Clamp(Number("gate", 90) / 100, 0.05, 1), fit = Math.Clamp(Number("fit", 0) / 100, 0, 1);
            int repeats = Math.Clamp((int)Math.Round(Number("repeat", 1)), 1, 64);
            double beat = timing.SamplesPerBar / timing.BeatsPerBar;
            int stepLength = Math.Max(1, (int)Math.Round(beat * beats));
            long StepAt(int step) => legacySteps ? (long)step * stepLength : (long)Math.Round(step * beats * beat);
            length = RenderLimits.CheckLength(StepAt(checked(pattern.Count * repeats)), "chop", "Use fewer or shorter steps, or fewer repeats.");
            fade = Math.Max(1, (int)(0.004 * rate));
            for (int step = 0; step < pattern.Count * repeats; step++)
            {
                (int slice, int times) = pattern[step % pattern.Count];
                if (slice < 0) continue;
                int from = starts[Math.Min(slice, starts.Count - 1)], to = slice + 1 < starts.Count ? starts[slice + 1] : (int)source;
                int first = checked((int)StepAt(step)), part = Math.Max(1, (int)(StepAt(step + 1) - first) / times);
                int sounding = Math.Max(fade * 2, (int)(part * gate));
                double speed = EngineMath.Pow(Math.Clamp(Math.Max(1, to - from) / (double)part, 0.5, 2), fit);
                for (int k = 0; k < times; k++) hits.Add(new Hit(first + (k * part), sounding, from, to, speed));
                longest = Math.Max(longest, sounding);
            }
        }

        public override long Length => length;

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into)
        {
            for (int h = FirstAt(at); h < hits.Count && hits[h].Begin < at + frames; h++)
            {
                Hit hit = hits[h];
                long i = Math.Max(0, at - hit.Begin), end = Math.Min(hit.Sounding, at + frames - hit.Begin);
                if (i >= end) continue;
                long from = (long)(hit.From + (i * hit.Speed)), to = Math.Min(Math.Min(hit.To, source), (long)(hit.From + ((end - 1) * hit.Speed)) + 2);
                if (from < to) into.Add((0, from, to));
            }
        }

        public override void Render(long at, int channel, ITimeFrames frames, Span<double> into)
        {
            into.Clear();
            for (int h = FirstAt(at); h < hits.Count && hits[h].Begin < at + into.Length; h++)
            {
                Hit hit = hits[h];
                int end = (int)Math.Min(hit.Sounding, at + into.Length - hit.Begin);
                for (int i = (int)Math.Max(0, at - hit.Begin); i < end; i++)
                {
                    double position = hit.From + (i * hit.Speed);
                    int index = (int)position;
                    if (position >= hit.To - 1 || index + 1 >= source) break;
                    double a = frames.At(0, channel, index);
                    double sound = a + ((frames.At(0, channel, index + 1) - a) * (position - index));
                    into[(int)(hit.Begin + i - at)] += sound * Math.Min(1, Math.Min(i, hit.Sounding - 1 - i) / (double)fade);
                }
            }
        }

        // the first hit that can still sound at a frame (they are in the order of their begin)
        private int FirstAt(long at)
        {
            int low = 0, high = hits.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (hits[middle].Begin + (long)longest <= at) low = middle + 1;
                else high = middle;
            }

            return low;
        }

        private readonly record struct Hit(int Begin, int Sounding, int From, int To, double Speed);
    }

    // the music and the scratches of a rewind as the layers the build adds up (RewindRenderer.Perform)
    private sealed class RewindMap : TimeMap
    {
        private readonly List<Layer> layers = [];
        private readonly long length;
        private readonly long second;
        private readonly bool motor;
        private readonly bool loop;
        private readonly bool sample;
        private readonly bool silent;
        private readonly int fade;
        private readonly long half;
        private readonly SampleMath maths;

        public RewindMap(long length, long second, StreamTiming timing, Func<string, string> value, SampleMath maths)
        {
            this.length = length;
            this.second = second;
            this.maths = maths;
            int rate = timing.DeviceRate;
            double Number(string name, double fallback, double most) => Math.Clamp(ExtraEffect.NumberOf(value(name), fallback), 0, most);
            IReadOnlyList<RewindEvent> events = RewindEvents.Parse(value("events"), rate, timing.SamplesPerBar, null);
            string sound = value("sound");
            if (sound == "fx" && second < 0) throw new AmpleException("AMP5396", "A rewind block with sound fx needs a sample on its fx input.");
            sample = sound == "fx" || (sound == "auto" && second >= 0);
            silent = sound == "silence";
            motor = value("curve") != "linear";
            loop = value("end") == "loop";
            fade = (int)(Number("fade", 5, 50) * rate / 1000);
            half = (long)(Number("blend", 120, 500) * (100 - Number("hardness", 100, 100)) / 100 * rate / 1000 / 2);
            int smearFrames = (int)(Number("smear", 0, 2000) * rate / 1000), brake = (int)(Number("brake", 0, 2000) * rate / 1000);
            int fadeLength = half > 0 ? (int)(half * 2) : fade, smear = 0, fadeIn = 0;
            long t = 0;
            double p = 0;
            foreach (RewindEvent e in events)
            {
                if (e.At < t + half || e.At >= length) continue;
                AddMusic(t, Math.Min(length, e.At + half) - t, p, smear, (int)Math.Min(brake, e.At - t), fadeIn, fadeLength);
                double position = p + Advance(e.At - t, smear);
                long scratch = Math.Min(e.Scratch, length - e.At);
                layers.Add(new Layer(e.At - half, scratch + (2 * half), position, 0, 0, 0, 0, scratch, true));
                p = Math.Max(0, position - e.Back);
                t = Math.Max(0, e.At + scratch - half);
                smear = smearFrames;
                fadeIn = fadeLength;
            }

            AddMusic(t, length - t, p, smear, 0, fadeIn, 0);
        }

        public override long Length => length;

        public override bool ReadsSecond => sample;

        private void AddMusic(long start, long count, double from, int up, int brake, int fadeIn, int fadeOut) =>
            layers.Add(new Layer(start, Math.Min(count, length - start), from, up, brake, fadeIn, fadeOut, 0, false));

        // how far the music has gone after i samples of a layer that starts with a start-up of `up` samples
        private double Advance(long i, int up) => i < up ? Up((double)i / up, up) : (up > 0 ? Up(1, up) : 0) + (i - up);

        private double Up(double u, int n) => n * (motor ? (u + ((maths.Exp(-5 * u) - 1) / 5)) / (1 - maths.Exp(-5)) : u * u / 2);

        private double Down(double u, int n) => n * (motor ? (1 - maths.Pow(1 - u, 3)) / 3 : u - (u * u / 2));

        private double MusicAt(Layer m, long i)
        {
            long brakeStart = m.Count - m.Brake;
            return m.From + (m.Brake > 0 && i >= brakeStart ? Advance(brakeStart, m.Up) + Down((double)(i - brakeStart) / m.Brake, m.Brake) : Advance(i, m.Up));
        }

        private static double Travel(long j, long scratch) => 4.0 * (j - ((double)j * j / (2.0 * Math.Max(1, scratch))));

        public override void Reads(long at, int frames, List<(int Input, long From, long To)> into)
        {
            foreach (Layer m in layers)
            {
                long i = Math.Max(0, at - m.Start), end = Math.Min(m.Count, at + frames - m.Start);
                if (i >= end) continue;
                if (!m.IsScratch)
                {
                    Add(MusicAt(m, i), MusicAt(m, end - 1), into);
                    continue;
                }

                long j = i - half, last = end - 1 - half;
                if (j < 0) Add(m.From + j, m.From + Math.Min(-1, last), into);
                j = Math.Max(0, j);
                last = Math.Min(last, m.Scratch - 1);
                if (j > last || silent) continue;
                if (!sample) Add(m.From - Travel(last, m.Scratch), m.From - Travel(j, m.Scratch), into);
                else if (j < second) into.Add((1, j, Math.Min(second, last + 1)));
            }
        }

        // the frames Read asks for between two places
        private void Add(double from, double to, List<(int Input, long From, long To)> into)
        {
            (from, to) = (Math.Max(0, Math.Min(from, to)), Math.Max(0, Math.Max(from, to)));
            if (!loop || to < length - 1)
            {
                if (from < length) into.Add((0, Math.Min(length - 1, (long)from), Math.Min(length, (long)to + 2)));
                return;
            }

            // past the end the music starts again: a run is shorter than a lap, or it reads all of it
            if (to - from >= length - 2)
            {
                into.Add((0, 0, length));
                return;
            }

            long a = (long)from % length, b = ((long)to % length) + 2;
            if (a < b)
            {
                into.Add((0, a, Math.Min(length, b)));
                return;
            }

            into.Add((0, a, length));
            into.Add((0, 0, Math.Min(length, b)));
        }

        private double Read(ITimeFrames source, int channel, double position)
        {
            if (position < 0) position = 0;
            if (position >= length - 1)
            {
                if (!loop) return position >= length ? 0 : source.At(0, channel, length - 1);
                position %= length;
            }

            long index = (long)position;
            double fraction = position - index;
            return (source.At(0, channel, index) * (1 - fraction)) + (source.At(0, channel, Math.Min(length - 1, index + 1)) * fraction);
        }

        public override void Render(long at, int channel, ITimeFrames source, Span<double> into)
        {
            into.Clear();
            foreach (Layer m in layers)
            {
                long i = Math.Max(Math.Max(0, -m.Start), at - m.Start), end = Math.Min(m.Count, at + into.Length - m.Start);
                for (; i < end; i++) into[(int)(m.Start + i - at)] += m.IsScratch ? ScratchAt(m, i - half, channel, source) : MusicSound(m, i, channel, source);
            }
        }

        private double MusicSound(Layer m, long i, int channel, ITimeFrames source)
        {
            double gain = (m.FadeIn > 0 && i < m.FadeIn ? (double)i / m.FadeIn : 1)
                * (m.FadeOut > 0 && m.Count - 1 - i < m.FadeOut ? (double)(m.Count - 1 - i) / m.FadeOut : 1);
            return Read(source, channel, MusicAt(m, i)) * gain;
        }

        private double ScratchAt(Layer m, long j, int channel, ITimeFrames source)
        {
            long scratch = m.Scratch;
            double value;
            if (j < 0)
            {
                value = Read(source, channel, m.From + j);
            }
            else if (j >= scratch || (silent && !sample))
            {
                value = 0;
            }
            else if (sample)
            {
                int end = (int)Math.Min(fade, scratch / 4);
                value = j < second ? source.At(1, channel, j) * (end > 0 && scratch - 1 - j < end ? (double)(scratch - 1 - j) / end : 1) : 0;
            }
            else
            {
                value = Read(source, channel, m.From - Travel(j, scratch)) * (scratch - j) / Math.Max(1, scratch);
            }

            double edge = 1;
            if (half > 0) edge = Math.Min(1, (double)(j + half + 1) / (half * 2)) * Math.Min(1, (double)(scratch + half - j) / (half * 2));
            else if (fade > 0 && j >= 0 && j < scratch) edge = Math.Min(1, (double)(j + 1) / fade) * Math.Min(1, (double)(scratch - j) / fade);
            return value * edge;
        }

        // one stretch of music, or a scratch with its blend before and after it (From: where the music stood)
        private sealed record Layer(long Start, long Count, double From, int Up, int Brake, int FadeIn, int FadeOut, long Scratch, bool IsScratch);
    }
}
