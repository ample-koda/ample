using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the orbitkick block live: the engine's OrbitKickCore itself, one frame at a time with its filters and noise kept between buffers, so the output is the build's
    // take sample for sample (the build runs the same core over the whole take and rounds each frame the same way); a mono chain stays mono
    private static IStreamingEffect? OrbitKickTwin(Func<string, string> text, int sampleRate, int channels, bool off, bool floats = false)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        string[] names = ["drop", "shape", "start", "finish", "threshold", "mix"];
        if (names.Any(n => Automation.Is(T(n)))) return null;
        if (off) return new PassStream("orbitkick") { Floats = floats };
        if (channels is < 1 or > 2) return null;
        return new OrbitKickStream(OrbitKickRenderer.CoreOf(T, sampleRate, SampleMath.Of(T)), channels) { Floats = floats };
    }

    private sealed class OrbitKickStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly OrbitKickCore core;
        private readonly int channels;

        public OrbitKickStream(OrbitKickCore core, int channels)
        {
            this.core = core;
            this.channels = channels;
        }

        private TakePlace place;   // the wave and the noise follow the frame, also after a jump

        public string BlockType => "orbitkick";

        public bool Exact => true;

        public int LatencyFrames => 0;

        /// <summary>Gets a value indicating whether the block reads and gives float takes (ample 3): the core's floats, no rounding.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        /// <summary>The float path of the build (<see cref="OrbitKickRenderer"/>): the core at its own scale, written as it is.</summary>
        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            int before = place.Next(takeFrame, frames, out long to);
            if (before > 0) Run(interleaved, before);
            if (to < 0) return;
            core.PlaceAt(to);
            Run(interleaved[(before * channels)..], frames - before);
        }

        private void Run(Span<float> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i], r = channels > 1 ? interleaved[i + 1] : l;
                core.Next(ref l, ref r);
                interleaved[i] = (float)l;
                if (channels > 1) interleaved[i + 1] = (float)r;
            }
        }

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not OrbitKickStream other || other.channels != channels || other.Floats != Floats) return false;
            core.Retune(other.core);
            return true;
        }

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
            core.PlaceAt(to);
            Run(interleaved[(before * channels)..], frames - before);
        }

        private void Run(Span<int> interleaved, int frames)
        {
            for (int f = 0; f < frames; f++)
            {
                int i = f * channels;
                double l = interleaved[i] / 32768.0, r = channels > 1 ? interleaved[i + 1] / 32768.0 : l;
                core.Next(ref l, ref r);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                if (channels > 1) interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset()
        {
            core.Reset();
            place = default;
        }
    }
}
