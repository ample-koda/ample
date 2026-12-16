using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the pitch block with method repsycho (MdaRePsycho): fixed values only, as Build (which refuses a curve and a shift up), exact
    private static MdaRePsychoStream? MdaRePsychoTwin(Func<string, string> t, int channels)
    {
        foreach (string name in MdaRePsycho.ValueNames)
        {
            if (Automation.Is(t(name))) return null;
        }

        return Ample.Language.Decibels.Hundredths(t("semitones"), 0) > 0 ? null : new MdaRePsychoStream(MdaRePsycho.Of(t), channels);
    }

    /// <summary>The mda RePsycho! as a twin: the samples of Build bit for bit (the floats of the original, its blocks of 64 frames counted on the take).</summary>
    private sealed class MdaRePsychoStream(MdaRePsycho core, int channels) : IStatefulEffect, IRetunableEffect, IFloatStreamingEffect, IFloatable
    {
        private readonly int channels = channels;
        private MdaRePsycho core = core;
        private long position;

        public string BlockType => "pitch";

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the floats of the original, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        public bool TakesFloat(bool inputFloat) => Floats;

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame < 0) takeFrame = position;
            position = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                float left = interleaved[at];
                float right = channels > 1 ? interleaved[at + 1] : left;
                (float c, float d) = core.Step(left, right, takeFrame + f);
                interleaved[at] = c;
                if (channels > 1) interleaved[at + 1] = d;
            }
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, position);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            position = takeFrame + frames;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                float left = interleaved[at] / 32768f;
                float right = channels > 1 ? interleaved[at + 1] / 32768f : left;
                (float c, float d) = core.Step(left, right, takeFrame + f);
                interleaved[at] = MdaRePsycho.ToShort(c);
                if (channels > 1) interleaved[at + 1] = MdaRePsycho.ToShort(d);
            }
        }

        public void Reset()
        {
            core.Reset();
            position = 0;
        }

        // a knob of a fixed value: the new coefficients, the recorded chunk and its place go on (setParameter of the original keeps them)
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MdaRePsychoStream o || o.channels != channels) return false;
            o.core.ContinueFrom(core);
            core = o.core;
            return true;
        }

        public long[] SaveState()
        {
            long[] state = core.SaveState();
            long[] all = new long[state.Length + 1];
            state.CopyTo(all, 0);
            all[^1] = position;
            return all;
        }

        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length < 1) throw new ArgumentException("not a state of the mda RePsycho!", nameof(state));
            core.RestoreState(state[..^1]);
            position = state[^1];
        }

        public override string ToString() => "pitch, method repsycho";
    }
}
