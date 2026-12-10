using Ample.Audio.Voice;

namespace Ample.Audio.Engine;

/// <summary>
/// The Freeverb of the Synthesis ToolKit (STK, Perry R. Cook and Gary P. Scavone, MIT-style licence; <c>include/FreeVerb.h</c> and <c>src/FreeVerb.cpp</c>
/// of thestk/stk 6aacd35) as <c>freeverb { flavour stk }</c>. The same eight combs and four all-passes as Jezar's, with the differences of the STK
/// version kept as they are:
/// <list type="bullet">
/// <item>Each comb adds its NEW value (the input plus the fed-back low pass) to the wet sum, not the delayed one, so the tail starts after the first
/// all-pass (225 samples) and is about 4.8 dB louder.</item>
/// <item>One mix knob in place of wet and dry: wet = 3 x mix and dry = 2 x (1 - mix), then wet /= (wet + dry) and dry /= (the NEW wet + dry), as
/// update() does it.</item>
/// <item>Other start values (mix 0.75, room size 0.75, damping 0.25, width 1); they are the defaults of this flavour when a knob is not written.</item>
/// <item>At another rate than 44.1 kHz every length is scaled down to whole samples (floor) and the right side is 23 samples longer, not scaled. STK
/// keeps the scaled lengths in a static table, so a second instance scales them again; that is a bug and not copied: every block starts from the table.</item>
/// <item>Double precision without a flush of denormal values; the all-passes in the comb order of the STK tables (225, 556, 441, 341).</item>
/// </list>
/// AMPLE always calls the stereo tick (a mono source is the same signal on both inputs, so both sides get their dry sound; STK's mono
/// <c>tick(input)</c> would leave the right side dry-less). JavaScript twin: <c>FreeverbStkModel</c> in web/lib/clientside-reverb-freeverb.mjs.
/// </summary>
internal static class ReverbFreeverbStk
{
    /// <summary>The comb lengths of the left side at 44.1 kHz, in the order of cDelayLengths.</summary>
    internal static readonly int[] Combs = [1617, 1557, 1491, 1422, 1356, 1277, 1188, 1116];

    /// <summary>The all-pass lengths of the left side at 44.1 kHz, in the order of aDelayLengths.</summary>
    internal static readonly int[] AllPasses = [225, 556, 441, 341];

    private const double FixedGain = 0.015, ScaleWet = 3, ScaleDry = 2, ScaleDamp = 0.4, ScaleRoom = 0.28, OffsetRoom = 0.7, AllPassG = 0.5;

    /// <summary>A delay length at a rate as the STK constructor scales it: the table at 44.1 kHz, otherwise floor(rate / 44100 x length).</summary>
    /// <param name="tuning">The length at 44.1 kHz.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>Samples, at least 1.</returns>
    internal static int Length(int tuning, int rate)
    {
        double scale = rate / 44100.0;
        return scale == 1.0 ? tuning : Math.Max(1, (int)Math.Floor(scale * tuning));
    }

    /// <summary>The coefficients of update(): the comb feedback, the low pass (b0 and a1 of the OnePole), the input gain and the mix.</summary>
    /// <param name="Feedback">roomSize_.</param>
    /// <param name="B0">1 - damp_.</param>
    /// <param name="A1">-damp_.</param>
    /// <param name="Gain">gain_ (0 when frozen).</param>
    /// <param name="Wet1">The level of a side's own tail.</param>
    /// <param name="Wet2">The level of the other side's tail.</param>
    /// <param name="Dry">The level of the input.</param>
    internal readonly record struct Coefficients(double Feedback, double B0, double A1, double Gain, double Wet1, double Wet2, double Dry);

    /// <summary>update() of FreeVerb.cpp from the knobs.</summary>
    /// <param name="roomSize">room size, 0..1.</param>
    /// <param name="damping">damping, 0..1.</param>
    /// <param name="width">width, 0..1.</param>
    /// <param name="mix">The effect mix, 0..1.</param>
    /// <param name="frozen">The frozen mode.</param>
    /// <returns>The coefficients.</returns>
    internal static Coefficients Update(double roomSize, double damping, double width, double mix, bool frozen)
    {
        double wet = ScaleWet * mix;
        double dry = ScaleDry * (1.0 - mix);
        wet /= wet + dry;
        dry /= wet + dry;
        double wet1 = wet * ((width / 2.0) + 0.5);
        double wet2 = wet * (1.0 - width) / 2.0;
        double room = frozen ? 1.0 : (roomSize * ScaleRoom) + OffsetRoom;
        double damp = frozen ? 0.0 : damping * ScaleDamp;
        return new Coefficients(room, 1.0 - damp, -damp, frozen ? 0.0 : FixedGain, wet1, wet2, dry);
    }

    /// <summary>update() for the knobs of the block.</summary>
    /// <param name="k">The knobs.</param>
    /// <param name="frozen">The frozen mode.</param>
    /// <returns>The coefficients.</returns>
    internal static Coefficients Update(FreeverbKnobs k, bool frozen)
    {
        ArgumentNullException.ThrowIfNull(k);
        return Update(k.RoomSize, k.Damping, k.Width, k.Mix, frozen);
    }

    /// <summary>The reverb of a stereo pair, as <see cref="ReverbFreeverb.Process"/>: 16-bit steps in and out, the model at full scale 1.0.</summary>
    /// <param name="k">The knobs.</param>
    /// <param name="left">The left input.</param>
    /// <param name="right">The right input (the left again for a mono source).</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="freeze">The mode per frame (0..1); from 0.5 the room holds.</param>
    /// <param name="cancellationToken">Stops a long render.</param>
    /// <returns>Both sides, dry and wet as STK mixes them.</returns>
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
        Coefficients plain = Update(k, false), held = Update(k, true);
        for (int i = 0; i < length; i++)
        {
            if ((i & 0xFFFF) == 0) cancellationToken.ThrowIfCancellationRequested();
            (double l, double r) = model.Next(left[i] / 32768.0, right[i] / 32768.0, ReverbFreeverb.Frozen(freeze(i)) ? held : plain);
            outLeft[i] = l * 32768.0;
            outRight[i] = r * 32768.0;
        }

        return (outLeft, outRight);
    }

    /// <summary>The state of the STK model: the comb delays and low passes and the all-pass delays of both sides.</summary>
    /// <param name="rate">The sample rate.</param>
    internal sealed class Model(int rate)
    {
        private readonly Comb[] combL = [.. Combs.Select(t => new Comb(Length(t, rate)))];
        private readonly Comb[] combR = [.. Combs.Select(t => new Comb(Length(t, rate) + ReverbFreeverb.StereoSpread))];
        private readonly AllPass[] allPassL = [.. AllPasses.Select(t => new AllPass(Length(t, rate)))];
        private readonly AllPass[] allPassR = [.. AllPasses.Select(t => new AllPass(Length(t, rate) + ReverbFreeverb.StereoSpread))];

        /// <summary>Empties every delay and low pass (clear()).</summary>
        internal void Clear()
        {
            foreach (Comb c in combL) c.Clear();
            foreach (Comb c in combR) c.Clear();
            foreach (AllPass a in allPassL) a.Clear();
            foreach (AllPass a in allPassR) a.Clear();
        }

        /// <summary>One frame of tick(inputL, inputR).</summary>
        /// <param name="inputL">The left input, full scale 1.0.</param>
        /// <param name="inputR">The right input.</param>
        /// <param name="c">The coefficients of update().</param>
        /// <returns>lastFrame_[0] and lastFrame_[1].</returns>
        internal (double Left, double Right) Next(double inputL, double inputR, in Coefficients c)
        {
            double input = (inputL + inputR) * c.Gain;
            double outL = 0.0, outR = 0.0;
            for (int i = 0; i < combL.Length; i++)
            {
                outL += combL[i].Process(input, c.Feedback, c.B0, c.A1);
                outR += combR[i].Process(input, c.Feedback, c.B0, c.A1);
            }

            for (int i = 0; i < allPassL.Length; i++)
            {
                outL = allPassL[i].Process(outL);
                outR = allPassR[i].Process(outR);
            }

            double left = (outL * c.Wet1) + (outR * c.Wet2) + (inputL * c.Dry);
            double right = (outR * c.Wet1) + (outL * c.Wet2) + (inputR * c.Dry);
            return (left, right);
        }
    }

    // a Delay of length samples and a OnePole: yn = input + roomSize x lowpass(delayed), stored and returned (FreeVerb.h:194-196)
    private sealed class Comb(int size)
    {
        private readonly double[] buffer = new double[size];
        private double lowPass;
        private int index;

        public void Clear()
        {
            Array.Clear(buffer);
            lowPass = 0;
            index = 0;
        }

        public double Process(double input, double feedback, double b0, double a1)
        {
            lowPass = (b0 * buffer[index]) - (a1 * lowPass);
            double yn = input + (feedback * lowPass);
            buffer[index] = yn;
            if (++index >= buffer.Length) index = 0;
            return yn;
        }
    }

    // vn = input + g x delayed, stored; the output is -vn + (1 + g) x delayed (FreeVerb.h:209-214)
    private sealed class AllPass(int size)
    {
        private readonly double[] buffer = new double[size];
        private int index;

        public void Clear()
        {
            Array.Clear(buffer);
            index = 0;
        }

        public double Process(double input)
        {
            double delayed = buffer[index];
            double vn = input + (AllPassG * delayed);
            buffer[index] = vn;
            if (++index >= buffer.Length) index = 0;
            return -vn + ((1.0 + AllPassG) * delayed);
        }
    }
}
