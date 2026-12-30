using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Audio.Streaming;

/// <summary>
/// The effects of a song whose tempo or meter changes later (plan/tracker/LIVE-TEMPO.md). A twin gets its bars as one long bar, as the renderer does
/// (<see cref="RenderClock.Prepare"/>): its curves are in seconds and what counts beats asks <see cref="StreamTiming.Span"/>.
/// </summary>
public static partial class StreamingEffects
{
    // the text and the timing a twin is made with; the timing as it came when the song has one tempo, or when nobody said how many bars the block has
    private static (Func<string, string> Text, StreamTiming? Timing, EffectSections? Sections) OnClock(Func<string, string> text, StreamTiming? timing, EffectSections? sections)
    {
        if (timing is not { Song: { } clock, Bars: > 0 } || timing.DeviceRate != timing.SongRate) return (text, timing, sections);
        SongSpan span = new(clock, timing.Bars, new HashSet<int>(Enumerable.Range(1, timing.Bars)), new Dictionary<string, byte[]>(), AsOneBar: true);
        StreamTiming whole = timing with
        {
            FirstBar = 1,
            Song = null,
            SamplesPerBar = RenderClock.FramesOf(span),
            BeatsPerBar = RenderClock.BeatsOf(span),
            TempoMilli = 0,
            Span = span,
        };
        return (name => ClockText.Rewrite(text(name) ?? string.Empty, clock), whole, sections is null ? null : sections with { Sections = ClockText.Sections(sections.Sections, clock) });
    }

    // the quarter notes that went by, in the frames of a song of one tempo (RenderRequest.Steady)
    private static double Steady(StreamTiming timing, long song) => timing.Span is { } span ? span.Clock.QuartersAt(song) * timing.SamplesPerBar / timing.BeatsPerBar : song;

    // the first frame of a take at or after a frame that is on a bar line of the song, in a song whose bars have no one length
    private static long NextBarLine(SongClock clock, StreamTiming timing, long frame)
    {
        long song = timing.SongSample(frame);
        int bar = clock.BarAt(song);
        long line = clock.BarStart(bar) == song ? song : clock.BarStart(bar + 1);
        long rest = line - song;
        return frame + (timing.DeviceRate == timing.SongRate ? rest : rest * timing.DeviceRate / Math.Max(1, timing.SongRate));
    }

    // a delay on the beat in a song whose tempo changes: the echo follows the tempo (SyncedDelay)
    private static ClockedDelayStream? ClockedDelay(string sync, int feedback, int mix, LiveCurve? mixes, int channels, StreamTiming timing,
        MovingValue? feedbacks = null)
    {
        (string note, bool step) = AudioEffects.DelaySync(sync);
        double cycles = AudioEffects.DelayCycles(note);
        return timing.Span is { } span && cycles > 0
            ? new ClockedDelayStream(new SyncedDelay(span.Clock, 4 / cycles, step, timing.SongRate, double.PositiveInfinity), feedback, mix, channels)
            {
                Floats = FloatsOf("delay", timing),
                Timing = timing,
                MixCurve = mixes,
                Feedbacks = feedbacks,
            }
            : null;
    }

    /// <summary>
    /// The delay of the build with a time that moves (AudioEffects.DelayCurved and DelayD): the echo is read between two samples of what came in and of the echo itself, both
    /// in rings as long as the slowest tempo asks for.
    /// </summary>
    private sealed class ClockedDelayStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly SyncedDelay follows;
        private readonly int channels;
        private readonly int ring;
        private readonly int[][] input, echo;
        private readonly double[][] inputF, echoF;
        private int feedback;
        private int mix;
        private Ramp mixRamp;
        private long at;     // the frames that came in since the start or the last reset
        private long take;

        public ClockedDelayStream(SyncedDelay follows, int feedback, int mix, int channels)
        {
            (this.follows, this.feedback, this.mix, this.channels) = (follows, feedback, mix, channels);
            ring = (int)Math.Ceiling(follows.Longest) + 3;
            input = [new int[ring], new int[ring]];
            echo = [new int[ring], new int[ring]];
            inputF = [new double[ring], new double[ring]];
            echoF = [new double[ring], new double[ring]];
        }

        public bool Floats { get; init; }

        public LiveCurve? MixCurve { get; init; }

        public required StreamTiming Timing { get; init; }

        /// <summary>Gets the feedback as it moves, in hundredths of a percent, or null.</summary>
        public MovingValue? Feedbacks { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public string BlockType => "delay";

        public bool Exact => true;

        public int LatencyFrames => 0;

        // feedback and mix change at once; the note value is the ring and the reader (the caller makes the twin again)
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not ClockedDelayStream o || o.channels != channels || o.Floats != Floats || !o.follows.Same(follows)) return false;
            if (Feedbacks is not null || o.Feedbacks is not null || o.MixCurve is not null || MixCurve is not null) return false;
            mixRamp.Retune(mix, o.mix);
            (feedback, mix) = (o.feedback, o.mix);
            return true;
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            take = takeFrame;
            Process(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames)
        {
            long first = take;
            take += frames;
            for (int f = 0; f < frames; f++, at++)
            {
                long q16 = (long)(follows.At(Timing.SongSample(first + f)) * 65536), from = at - (q16 >> 16), frac = q16 & 0xFFFF;
                if (Feedbacks is not null) feedback = (int)Feedbacks.At(first + f);
                int p = MixAt(first + f), mx = mixRamp.Next(mix), slot = (int)(at % ring);
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch, x = interleaved[i], e = 0;
                    input[ch][slot] = x;
                    if (from >= 0)
                    {
                        long back = Between(echo[ch], from, frac);
                        e = (int)Math.Clamp(Between(input[ch], from, frac) + (back * feedback / 10000), int.MinValue, int.MaxValue);
                    }

                    echo[ch][slot] = e;
                    interleaved[i] = p < 0 ? FixedAudio.Clip(x + ((long)e * mx / 10000)) : Blend(x, (int)Math.Clamp((long)x + e, int.MinValue, int.MaxValue), p);
                }
            }
        }

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            long first = takeFrame >= 0 ? takeFrame : take;
            take = first + frames;
            for (int f = 0; f < frames; f++, at++)
            {
                long q16 = (long)(follows.At(Timing.SongSample(first + f)) * 65536), from = at - (q16 >> 16), frac = q16 & 0xFFFF;
                if (Feedbacks is not null) feedback = (int)Feedbacks.At(first + f);
                int mx = mixRamp.Next(mix), p = MixAt(first + f), slot = (int)(at % ring);
                if (p >= 0) mx = p;
                for (int ch = 0; ch < channels; ch++)
                {
                    int i = (f * channels) + ch;
                    double x = interleaved[i] * 32768.0;
                    inputF[ch][slot] = x;
                    double e = from >= 0 ? Between(inputF[ch], from, frac) + (Between(echoF[ch], from, frac) * feedback / 10000.0) : 0;
                    echoF[ch][slot] = e;
                    interleaved[i] = (float)((x + (e * mx / 10000.0)) / 32768.0);
                }
            }
        }

        public long[] SaveState() => StateIo.Save(Walk);

        public void RestoreState(long[] state) => StateIo.Restore(state, Walk);

        public void Reset()
        {
            (take, at) = (0, 0);
            mixRamp.Left = 0;
            foreach (int[] r in input.Concat(echo)) Array.Clear(r);
            foreach (double[] r in inputF.Concat(echoF)) Array.Clear(r);
        }

        private int MixAt(long frame) => MixCurve is { } m ? m.At(Timing.SongSample(frame)) : -1;

        private long Between(int[] s, long a, long frac)
        {
            long here = s[(int)(a % ring)], before = a > 0 ? s[(int)((a - 1) % ring)] : 0;
            return here + ((before - here) * frac >> 16);
        }

        private double Between(double[] s, long a, long frac)
        {
            double here = s[(int)(a % ring)];
            return here + (((a > 0 ? s[(int)((a - 1) % ring)] : 0) - here) * frac / 65536.0);
        }

        private void Walk(StateIo io)
        {
            io.Io(ref feedback); io.Io(ref mix); io.Io(ref mixRamp); io.Io(ref at); io.Io(ref take); io.Io(input); io.Io(echo); io.Io(inputF); io.Io(echoF);
        }
    }
}
