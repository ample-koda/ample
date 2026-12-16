using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // reverb 2.0, room { model alien-spaceship }: the engine's AlienSpaceshipCore itself, one frame at a time with its 81 lines kept between buffers, so the
    // output is the build's take sample for sample; a turn of a knob retunes the core in place (the plugin reads its knobs per buffer the same way)
    private sealed class AlienSpaceshipStream(LaneValues values, int rate) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        /// <summary>Gets or sets a value indicating whether the twin reads and gives floats (ample 3): the build's model in full scale, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            double[] v = values.V;
            if (!v.AsSpan().SequenceEqual(used))
            {
                core.Retune(v);
                v.CopyTo(used, 0);
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = core.Next(interleaved[i], interleaved[i + 1]);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }
        }

        private readonly LaneValues values = values;   // regen, derez, filter, early, position, wet (0..1)
        private readonly AlienSpaceshipCore core = new(rate, values.V);
        private readonly double[] used = (double[])values.V.Clone();

        public static AlienSpaceshipStream Make(Ample.Audio.Voice.AlienSpaceshipKnobs knobs, int rate) =>
            new(new LaneValues($"reverb-alien-spaceship|{rate}", knobs.ToArray()), rate);

        public string BlockType => "reverb";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => fresh is AlienSpaceshipStream other && values.TakeFrom(other.values);

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
        {
            double[] v = values.V;
            if (!v.AsSpan().SequenceEqual(used))
            {
                core.Retune(v);
                v.CopyTo(used, 0);
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = core.Next(interleaved[i] / 32768.0, interleaved[i + 1] / 32768.0);
                interleaved[i] = FixedAudio.Clip((long)Math.Round(l * 32768.0));
                interleaved[i + 1] = FixedAudio.Clip((long)Math.Round(r * 32768.0));
            }
        }

        public void Reset() => core.Reset();
    }
}
