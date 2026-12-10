using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// Jezar's Freeverb (Dreampoint, June 2000, public domain; <c>revmodel.cpp</c>, <c>comb.hpp</c>, <c>allpass.hpp</c>, <c>tuning.h</c>, <c>denormals.h</c>) as
/// <c>room { model freeverb }</c>: eight lowpass-feedback combs in parallel and four all-passes in series per side, the right side 23 samples longer, the input
/// the sum of both sides times 0.015, and the knobs of the original (room size, damping, wet, dry, width, freeze; 0 to 1). Translated sample for sample in
/// single precision, in the original order of operations, with its flush of denormal values; the samples go in and out at the scale of the original (1.0 is
/// full scale). At 44.1 kHz the delay lengths are the original's; at another rate they are scaled to the same times (the original does not scale). JavaScript
/// twin: <c>freeverbProcess</c> in web/lib/clientside-reverb-freeverb.mjs, the same floats.
/// </summary>
internal static class ReverbFreeverb
{
    /// <summary>The comb lengths of the left side at 44.1 kHz (tuning.h).</summary>
    internal static readonly int[] Combs = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617];

    /// <summary>The all-pass lengths of the left side at 44.1 kHz (tuning.h).</summary>
    internal static readonly int[] AllPasses = [556, 441, 341, 225];

    /// <summary>The right side is this many samples longer (stereospread).</summary>
    internal const int StereoSpread = 23;

    private const float FixedGain = 0.015f, ScaleWet = 3, ScaleDry = 2, ScaleDamp = 0.4f, ScaleRoom = 0.28f, OffsetRoom = 0.7f, FreezeMode = 0.5f;
    private const float AllPassFeedback = 0.5f;

    /// <summary>A delay length of tuning.h at a rate: the original at 44.1 kHz, otherwise the same time rounded to whole samples.</summary>
    /// <param name="tuning">The length at 44.1 kHz.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>Samples, at least 1.</returns>
    internal static int Length(int tuning, int rate) => rate == 44100 ? tuning : Math.Max(1, (int)((((long)tuning * rate) + 22050) / 44100));

    // denormals.h: a float whose exponent bits are all zero (a denormal, or zero) becomes 0
    private static float Undenormalise(float sample) => (BitConverter.SingleToInt32Bits(sample) & 0x7f800000) == 0 ? 0f : sample;

    /// <summary>The coefficients the original's update() works out from the knobs, frozen or not.</summary>
    /// <param name="k">The knobs.</param>
    /// <param name="frozen">Whether the mode is at or above the freeze mode (0.5).</param>
    /// <returns>The comb feedback, damp1, damp2, the input gain, wet1, wet2 and dry.</returns>
    internal static (float Feedback, float Damp1, float Damp2, float Gain, float Wet1, float Wet2, float Dry) Coefficients(FreeverbKnobs k, bool frozen)
    {
        ArgumentNullException.ThrowIfNull(k);
        return Coefficients(k.RoomSize, k.Damping, k.Width, k.Wet, k.Dry, frozen);
    }

    /// <summary>The coefficients of update() from the five knobs as numbers (the live twin turns its knobs without making a record).</summary>
    /// <param name="roomSizeKnob">room-size, 0..1.</param>
    /// <param name="dampingKnob">damping, 0..1.</param>
    /// <param name="widthKnob">width, 0..1.</param>
    /// <param name="wetKnob">wet, 0..1.</param>
    /// <param name="dryKnob">dry, 0..1.</param>
    /// <param name="frozen">Whether the mode is at or above the freeze mode (0.5).</param>
    /// <returns>The comb feedback, damp1, damp2, the input gain, wet1, wet2 and dry.</returns>
    internal static (float Feedback, float Damp1, float Damp2, float Gain, float Wet1, float Wet2, float Dry) Coefficients(
        double roomSizeKnob, double dampingKnob, double widthKnob, double wetKnob, double dryKnob, bool frozen)
    {
        float roomSize = ((float)roomSizeKnob * ScaleRoom) + OffsetRoom;
        float damp = (float)dampingKnob * ScaleDamp;
        float wet = (float)wetKnob * ScaleWet, dry = (float)dryKnob * ScaleDry, width = (float)widthKnob;
        float wet1 = wet * ((width / 2) + 0.5f), wet2 = wet * ((1 - width) / 2);
        float roomSize1 = frozen ? 1 : roomSize, damp1 = frozen ? 0 : damp, gain = frozen ? 0 : FixedGain;
        return (roomSize1, damp1, 1 - damp1, gain, wet1, wet2, dry);
    }

    /// <summary>
    /// The reverb of a stereo pair (processreplace). The input is in 16-bit steps and goes into the model at the original's scale (divided by 32768), the
    /// output comes back in 16-bit steps. <paramref name="freeze"/> is the mode per frame (0..1): from 0.5 the room holds (the original's freeze mode).
    /// </summary>
    /// <param name="k">The knobs.</param>
    /// <param name="left">The left input.</param>
    /// <param name="right">The right input (the left again for a mono source).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="freeze">The mode per frame.</param>
    /// <param name="cancellationToken">Stops a long render.</param>
    /// <returns>Both sides, dry and wet as the original mixes them.</returns>
    internal static (double[] Left, double[] Right) Process(
        FreeverbKnobs k, double[] left, double[] right, int rate, Func<int, double> freeze, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(k);
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        ArgumentNullException.ThrowIfNull(freeze);
        Model model = new(rate);
        int length = left.Length;
        double[] outLeft = new double[length], outRight = new double[length];
        var plain = Coefficients(k, false);
        var held = Coefficients(k, true);
        for (int i = 0; i < length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            var c = Frozen(freeze(i)) ? held : plain;
            float inL = (float)(left[i] / 32768.0), inR = (float)(right[i] / 32768.0);
            (float l, float r) = model.Next(inL, inR, c.Feedback, c.Damp1, c.Damp2, c.Gain, c.Wet1, c.Wet2, c.Dry);
            outLeft[i] = l * 32768.0;
            outRight[i] = r * 32768.0;
        }

        return (outLeft, outRight);
    }

    /// <summary>Whether a freeze level (0..1) holds the room: the original's mode from 0.5 on, compared as a float.</summary>
    /// <param name="level">The freeze level.</param>
    /// <returns>True when the room holds.</returns>
    internal static bool Frozen(double level) => (float)level >= FreezeMode;

    /// <summary>The state of the model: the combs and all-passes of both sides.</summary>
    /// <param name="rate">The sample rate.</param>
    internal sealed class Model(int rate)
    {
        private readonly Comb[] combL = [.. Combs.Select(t => new Comb(Length(t, rate)))];
        private readonly Comb[] combR = [.. Combs.Select(t => new Comb(Length(t + StereoSpread, rate)))];
        private readonly AllPass[] allPassL = [.. AllPasses.Select(t => new AllPass(Length(t, rate)))];
        private readonly AllPass[] allPassR = [.. AllPasses.Select(t => new AllPass(Length(t + StereoSpread, rate)))];

        /// <summary>Empties every comb and all-pass (a model made again, without allocating).</summary>
        internal void Clear()
        {
            foreach (Comb c in combL) c.Clear();
            foreach (Comb c in combR) c.Clear();
            foreach (AllPass a in allPassL) a.Clear();
            foreach (AllPass a in allPassR) a.Clear();
        }

        /// <summary>One frame of processreplace.</summary>
        /// <param name="inputL">The left input.</param>
        /// <param name="inputR">The right input.</param>
        /// <param name="feedback">The comb feedback (roomsize1).</param>
        /// <param name="damp1">damp1 of the combs.</param>
        /// <param name="damp2">damp2 of the combs.</param>
        /// <param name="gain">The input gain.</param>
        /// <param name="wet1">The level of a side's own tail.</param>
        /// <param name="wet2">The level of the other side's tail.</param>
        /// <param name="dry">The level of the input.</param>
        /// <returns>The two outputs.</returns>
        internal (float Left, float Right) Next(float inputL, float inputR, float feedback, float damp1, float damp2, float gain, float wet1, float wet2, float dry)
        {
            float outL = 0, outR = 0;
            float input = (inputL + inputR) * gain;
            for (int i = 0; i < combL.Length; i++)
            {
                outL += combL[i].Process(input, feedback, damp1, damp2);
                outR += combR[i].Process(input, feedback, damp1, damp2);
            }

            for (int i = 0; i < allPassL.Length; i++)
            {
                outL = allPassL[i].Process(outL);
                outR = allPassR[i].Process(outR);
            }

            float left = (outL * wet1) + (outR * wet2) + (inputL * dry);
            float right = (outR * wet1) + (outL * wet2) + (inputR * dry);
            return (left, right);
        }
    }

    // comb.hpp: the output is the delayed sample; a one-pole low pass of it (damp) is fed back
    private sealed class Comb(int size)
    {
        private readonly float[] buffer = new float[size];
        private float filterStore;
        private int index;

        public void Clear()
        {
            Array.Clear(buffer);
            filterStore = 0;
            index = 0;
        }

        public float Process(float input, float feedback, float damp1, float damp2)
        {
            float output = Undenormalise(buffer[index]);
            filterStore = Undenormalise((output * damp2) + (filterStore * damp1));
            buffer[index] = input + (filterStore * feedback);
            if (++index >= buffer.Length) index = 0;
            return output;
        }
    }

    // allpass.hpp: feedback 0.5, the output is the delayed sample minus the input
    private sealed class AllPass(int size)
    {
        private readonly float[] buffer = new float[size];
        private int index;

        public void Clear()
        {
            Array.Clear(buffer);
            index = 0;
        }

        public float Process(float input)
        {
            float bufOut = Undenormalise(buffer[index]);
            float output = -input + bufOut;
            buffer[index] = input + (bufOut * AllPassFeedback);
            if (++index >= buffer.Length) index = 0;
            return output;
        }
    }
}
