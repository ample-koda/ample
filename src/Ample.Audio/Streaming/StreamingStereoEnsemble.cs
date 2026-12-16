using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the chorus model stereo-ensemble live: the engine's StereoEnsembleCore itself, one frame at a time with its twelve lines kept between buffers, so the
    // output is the build's take sample for sample; a turn of depth or level retunes the core in place (the plugin reads its knobs per buffer the same way)
    private sealed class StereoEnsembleStream(LaneValues values, int rate) : IRetunableEffect, IStatefulEffect, IFloatStreamingEffect, IFloatable
    {
        /// <summary>Gets or sets a value indicating whether the twin reads and gives floats (ample 3): the build's model in full scale, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            double[] v = values.V;
            if (v[0] != usedDepth || v[1] != usedLevel)
            {
                core.Retune(v[0], v[1]);
                (usedDepth, usedLevel) = (v[0], v[1]);
            }

            for (int f = 0; f < frames; f++)
            {
                int i = f * 2;
                (double l, double r) = core.Next(interleaved[i], interleaved[i + 1]);
                interleaved[i] = (float)l;
                interleaved[i + 1] = (float)r;
            }
        }

        private readonly LaneValues values = values;   // depth, level (0..1)
        private readonly StereoEnsembleCore core = new(rate, values.V[0], values.V[1]);
        private double usedDepth = values.V[0], usedLevel = values.V[1];

        public static StereoEnsembleStream Make(Ample.Audio.Voice.ChorusPatch patch, int rate) =>
            new(new LaneValues($"chorus-stereo-ensemble|{rate}", patch.EnsembleDepth, patch.EnsembleLevel), rate);

        public string BlockType => "chorus";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public bool TryRetune(IStreamingEffect fresh) => fresh is StereoEnsembleStream other && values.TakeFrom(other.values);

        public long[] SaveState() => StateWalk.Save(this);

        public void RestoreState(long[] state) => StateWalk.Restore(this, state);

        public void Process(Span<int> interleaved, int frames)
        {
            double[] v = values.V;
            if (v[0] != usedDepth || v[1] != usedLevel)
            {
                core.Retune(v[0], v[1]);
                (usedDepth, usedLevel) = (v[0], v[1]);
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
