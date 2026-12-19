using Ample.Audio.Engine;

namespace Ample.Audio.Streaming;

public static partial class StreamingEffects
{
    // the deesser with model mda (MdaDeEss): fixed values only (Build refuses a curve), exact
    private static MdaDeEssStream? MdaDeEssTwin(Func<string, string> t, int channels, bool off)
    {
        string[] names = ["frequency", "threshold", "ratio", "drive"];
        if (names.Any(n => Automation.Is(t(n)))) return null;
        static double Value(string text, int fallback) => Ample.Language.Decibels.Hundredths(text, fallback) / 100.0;
        return new MdaDeEssStream(new MdaDeEss(Value(t("threshold"), -3000), Value(t("frequency"), 600000), Value(t("drive"), 0)), channels, off);
    }

    /// <summary>The mda De-ess as a twin: the samples of Build bit for bit (the floats of the original, its blocks of 64 frames counted on the take).</summary>
    private sealed class MdaDeEssStream(MdaDeEss core, int channels, bool off) : IStatefulEffect, IRetunableEffect, IFloatStreamingEffect, IInputGatedFloat, IFloatable
    {
        private readonly int channels = channels;
        private readonly bool off = off;
        private MdaDeEss core = core;
        private long position;

        public string BlockType => "deesser";

        /// <summary>Gets a value indicating whether the twin reads and gives floats (ample 3): the floats of the original, nothing rounded or clipped.</summary>
        public bool Floats { get; set; }

        public bool GivesFloat => Floats;

        /// <inheritdoc/>
        public bool InputGated { get; set; }

        public bool TakesFloat(bool inputFloat) => Floats && (inputFloat || !InputGated);

        public void ProcessFloat(Span<float> interleaved, int frames, long takeFrame)
        {
            if (takeFrame < 0) takeFrame = position;
            position = takeFrame + frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                float left = interleaved[at];
                float right = channels > 1 ? interleaved[at + 1] : left;
                float y = core.Step(left, right, takeFrame + f);
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = y;
            }
        }

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames) => Process(interleaved, frames, position);

        public void Process(Span<int> interleaved, int frames, long takeFrame)
        {
            position = takeFrame + frames;
            if (off) return;
            for (int f = 0; f < frames; f++)
            {
                int at = f * channels;
                float left = interleaved[at] / 32768f;
                float right = channels > 1 ? interleaved[at + 1] / 32768f : left;
                short y = MdaDeEss.ToShort(core.Step(left, right, takeFrame + f));
                for (int ch = 0; ch < channels; ch++) interleaved[at + ch] = y;
            }
        }

        public void Reset()
        {
            core.Reset();
            position = 0;
        }

        // a knob of a fixed value: the new coefficients, the filters and the envelope go on
        public bool TryRetune(IStreamingEffect fresh)
        {
            if (fresh is not MdaDeEssStream o || o.off != off || o.channels != channels) return false;
            (float F1, float F2, float Env) state = core.State;
            core = o.core;
            core.State = state;
            return true;
        }

        public long[] SaveState()
        {
            (float f1, float f2, float env) = core.State;
            return [BitConverter.SingleToInt32Bits(f1), BitConverter.SingleToInt32Bits(f2), BitConverter.SingleToInt32Bits(env), position];
        }

        public void RestoreState(long[] state)
        {
            ArgumentNullException.ThrowIfNull(state);
            if (state.Length != 4) throw new ArgumentException("not a state of the mda De-ess", nameof(state));
            core.State = (BitConverter.Int32BitsToSingle((int)state[0]), BitConverter.Int32BitsToSingle((int)state[1]), BitConverter.Int32BitsToSingle((int)state[2]));
            position = state[3];
        }

        public override string ToString() => "deesser, model mda";
    }
}
