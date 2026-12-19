using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the basskit block live: the engine's BassKitCore itself, one frame at a time with its filters and noise kept between buffers, so the output is the build's
    // take sample for sample (the build runs the same core over the whole take and rounds each frame the same way); a mono chain stays mono
    private static IStreamingEffect? BassKitTwin(Func<string, string> text, int sampleRate, int channels, bool off, bool floats = false)
    {
        string T(string name) => (text(name) ?? string.Empty).Trim().Trim('"');
        string[] names = ["drive", "voicing", "bass", "sub"];
        if (names.Any(n => Automation.Is(T(n)))) return null;
        if (off) return new PassStream("basskit") { Floats = floats };
        if (channels is < 1 or > 2) return null;
        return new BassKitStream(BassKitRenderer.CoreOf(T, sampleRate), channels) { Floats = floats };
    }

    private sealed class BassKitStream : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect
    {
        private readonly BassKitCore core;
        private readonly int channels;

        public BassKitStream(BassKitCore core, int channels)
        {
            this.core = core;
            this.channels = channels;
        }

        public string BlockType => "basskit";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not BassKitStream other || other.channels != channels) return false;
            core.Retune(other.core);
            return true;
        }

        /// <summary>Gets a value indicating whether the block reads and gives floats (ample 3), as the build's ProcessFloat: the core on the float samples, no round, no clip.</summary>
        public bool Floats { get; init; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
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

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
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

        public void Reset() => core.Reset();
    }
}
