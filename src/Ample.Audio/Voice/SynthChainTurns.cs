using Ample.Audio.Engine;

namespace Ample.Audio.Voice;

public static partial class SynthEngine
{
    // the level of the whole instrument: its gain and the volume of amp
    private static double GainOf(SynthPatch patch)
    {
        double gain = EngineMath.Exp10(patch.GainDb / 20);
        return patch.Volume != 1 ? gain * patch.Volume : gain;
    }

    /// <summary>The values a live note takes while it sounds. The chains of a take have none of this: they are the samples of the build.</summary>
    private sealed partial class ChainVoice
    {
        private const int GlidesPerSecond = 50;   // a turn is heard over 20 ms
        private readonly Turns? turns;

        /// <summary>
        /// Goes to the values of another patch of the same instrument (audio thread, no allocation): the gain, the volume of amp, the cutoff and the resonance of the
        /// filters, the level and the pan of the oscillators. The rest stays as the note was struck, and so do the filters or the oscillators when their number changed.
        /// </summary>
        /// <param name="next">The patch.</param>
        public void Follow(SynthPatch next)
        {
            if (turns is null) return;
            int made = (int)(ctrlMade - ctrlBase), glide = ctrlMade == 0 ? 0 : Math.Max(1, rate / GlidesPerSecond);
            turns.Gain.To(GainOf(next), made, glide);
            for (int k = 0; k < fc && next.Filters.Count == fc; k++)
            {
                FilterDef now = patch.Filters[k], then = next.Filters[k];
                if (now.CutoffCurve is null && then.CutoffCurve is null) turns.Cutoff[k].To(then.Spec.Cutoff, made, glide, inRatio: true);
                if (now.ResonanceCurve is null && then.ResonanceCurve is null) turns.Resonance[k].To(then.Spec.Resonance, made, glide);
            }

            for (int o = 0; o < patch.Oscillators.Count && next.Oscillators.Count == patch.Oscillators.Count; o++)
            {
                turns.Level[o].To(next.Oscillators[o].LevelDb, made, glide);
                turns.Pan[o].To(next.Oscillators[o].Pan, made, glide);
                // an option the matrix moves has a lane already, filled from the turned value
                if (turns.Level[o].On) lanes.LevelDb[o] ??= turns.Level[o].Lane;
                if (turns.Pan[o].On) lanes.Pan[o] ??= turns.Pan[o].Lane;
            }
        }

        // one value: a lane over the control window (the frames made ahead keep what they were made with), used from the first turn on
        private sealed class Turn(double value, double[] lane)
        {
            private double now = value, target = value, step;
            private int left;
            private bool ratio;

            public double[] Lane => lane;

            public bool On { get; private set; }

            public double At(int i) => On ? lane[i] : now;

            public void To(double to, int made, int glide, bool inRatio = false)
            {
                if (to == target) return;
                if (!On) Array.Fill(lane, now, 0, made);
                On = true;
                target = to;
                left = glide;
                if (glide == 0) now = to;
                ratio = inRatio && now > 0 && to > 0;
                if (glide > 0) step = ratio ? EngineMath.Exp(EngineMath.Log(to / now) / glide) : (to - now) / glide;
            }

            public void Shift(int shift, int keep)
            {
                if (On) Array.Copy(lane, shift, lane, 0, keep);
            }

            public void Make(int from, int to)
            {
                if (!On) return;
                for (int i = from; i < to; i++)
                {
                    if (left > 0) now = --left == 0 ? target : ratio ? now * step : now + step;
                    lane[i] = now;
                }
            }
        }

        private sealed class Turns
        {
            private readonly Turn[] all;

            public Turns(SynthPatch patch, Func<double[]> rent)
            {
                Gain = new Turn(GainOf(patch), rent());
                Cutoff = [.. patch.Filters.Select(f => new Turn(f.Spec.Cutoff, rent()))];
                Resonance = [.. patch.Filters.Select(f => new Turn(f.Spec.Resonance, rent()))];
                Level = [.. patch.Oscillators.Select(o => new Turn(o.LevelDb, rent()))];
                Pan = [.. patch.Oscillators.Select(o => new Turn(o.Pan, rent()))];
                all = [Gain, .. Cutoff, .. Resonance, .. Level, .. Pan];
            }

            public Turn Gain { get; }

            public Turn[] Cutoff { get; }

            public Turn[] Resonance { get; }

            public Turn[] Level { get; }

            public Turn[] Pan { get; }

            public void Shift(int shift, int keep)
            {
                foreach (Turn t in all) t.Shift(shift, keep);
            }

            public void Make(int from, int to)
            {
                foreach (Turn t in all) t.Make(from, to);
            }
        }
    }
}
