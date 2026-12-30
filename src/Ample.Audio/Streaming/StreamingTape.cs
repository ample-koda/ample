using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the tape block live: the engine's ToTape9Core and TapeDustCore themselves, one frame at a time with every state kept between buffers, so the
    // output is the build's take sample for sample (the build runs the same cores over the whole take and rounds each frame the same way). The dust
    // runs also at 0 %, where it hands the sound on unchanged, so a turn of the dust knob keeps the grain's place.
    private static IStreamingEffect? TapeTwin(Func<string, string> text, int sampleRate, int channels, bool off, StreamTiming? timing = null)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        if (TapeRenderer.Knobs.Any(k => Automation.Is(T(k.Name))) || Automation.Is(T("dust"))) return null;
        if (off) return Pass("tape", timing);   // the build hands its input on as it is
        if (channels < 2) return null;   // the build writes a stereo take also for a mono input: the chain gives it two channels
        double Unit(string name, double fallback) => Math.Clamp(ExtraEffect.NumberOf(T(name), fallback), 0, 100) / 100;
        double[] knobs = new double[TapeRenderer.Knobs.Length];
        for (int k = 0; k < knobs.Length; k++) knobs[k] = Unit(TapeRenderer.Knobs[k].Name, TapeRenderer.Knobs[k].Default);
        return new TapeStream(new ToTape9Core(sampleRate, knobs), new TapeDustCore(Unit("dust", 0))) { Floats = FloatsOf("tape", timing) };
    }

    private sealed class TapeStream(ToTape9Core tape, TapeDustCore dust) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly ToTape9Core tape = tape;
        private readonly TapeDustCore dust = dust;

        private TakePlace place;   // the wave and the noise follow the frame, also after a jump

        public string BlockType => "tape";

        /// <summary>Gets a value indicating whether the tape reads and gives floats (ample 3): the cores run on the floats, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0)
            {
                if (takeFrame >= 0) tape.Playing(takeFrame + frames);
                return;
            }

            tape.PlaceAt(to, place.Rang);
            dust.PlaceAt(to);
            Run(interleaved[(before * 2)..], frames - before);
        }

        private void Run(Span<float> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double inL, double inR) = dust.Next(interleaved[i], interleaved[i + 1]);
                (double l, double r) = tape.Next(inL, inR);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => fresh is TapeStream other && tape.Retune(other.tape) && dust.Retune(other.dust);

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
        {
            place.GoOn(frames);
            Run(interleaved, frames);
        }

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0)
            {
                if (takeFrame >= 0) tape.Playing(takeFrame + frames);
                return;
            }

            tape.PlaceAt(to, place.Rang);
            dust.PlaceAt(to);
            Run(interleaved[(before * 2)..], frames - before);
        }

        private void Run(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double inL, double inR) = dust.Next(interleaved[i] / 32768.0, interleaved[i + 1] / 32768.0);
                (double l, double r) = tape.Next(inL, inR);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset()
        {
            tape.Reset();
            dust.Reset();
            place = default;
        }
    }
}
