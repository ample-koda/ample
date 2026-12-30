using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the galactic block live: the engine's GalacticCore itself, one frame at a time with its lines, filters and drift kept between buffers, so the
    // output is the build's take sample for sample (the build runs the same core over the whole take and rounds each frame the same way)
    private static IStreamingEffect? GalacticTwin(Func<string, string> text, int sampleRate, int channels, bool off, bool valuesOnly, StreamTiming? timing = null)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        string[] names = ["replace", "brightness", "detune", "bigness", "mix"];
        if (names.Any(n => Automation.Is(T(n)))) return null;
        if (off) return Pass("galactic", timing);   // the build hands its input on as it is (a mono take stays mono)
        if (channels < 2) return null;   // the build writes a stereo take also for a mono input: the chain gives it two channels
        double Unit(string name, double fallback) => Math.Clamp(ExtraEffect.NumberOf(T(name), fallback), 0, 100) / 100;
        return new GalacticStream(new GalacticCore(
            sampleRate, Unit("replace", 50), Unit("brightness", 50), Unit("detune", 50), Unit("bigness", 100), Unit("mix", 100), valuesOnly), valuesOnly)
        { Floats = FloatsOf("galactic", timing) };
    }

    private sealed class GalacticStream(GalacticCore core, bool valuesOnly) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly GalacticCore core = core;
        private readonly bool valuesOnly = valuesOnly;

        private TakePlace place;   // the wave and the noise follow the frame, also after a jump

        public string BlockType => "galactic";

        /// <summary>Gets a value indicating whether the galactic reads and gives floats (ample 3): the core runs on the floats, nothing rounded or clipped.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0) return;
            core.PlaceAt(to, place.Rang);
            Run(interleaved[(before * 2)..], frames - before);
        }

        private void Run(Span<float> interleaved, int frames)
        {
            if (valuesOnly) throw new InvalidOperationException("a values-only twin has no lines: it only hands its values to TryRetune");
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = core.Next(interleaved[i], interleaved[i + 1]);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => !valuesOnly && fresh is GalacticStream other && core.Retune(other.core);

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
            if (to < 0) return;
            core.PlaceAt(to, place.Rang);
            Run(interleaved[(before * 2)..], frames - before);
        }

        private void Run(Span<int> interleaved, int frames)
        {
            if (valuesOnly) throw new InvalidOperationException("a values-only twin has no lines: it only hands its values to TryRetune");
            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = core.Next(interleaved[i] / 32768.0, interleaved[i + 1] / 32768.0);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset()
        {
            core.Reset();
            place = default;
        }
    }
}
