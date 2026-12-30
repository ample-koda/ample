namespace Ample.Audio.Engine;

/// <summary>
/// The compressor of <c>mode nectar</c>: a measured law. A short power detector (0.4 ms, the same up and
/// down) over the mean of the channels, a static curve with the threshold read 1.25 dB lower and a quadratic knee of 5.5 dB, and the LINEAR gain smoothed:
/// towards less gain with 1 - e^(-1.95 / (attack x rate / 1000)), back with 1 - e^(-ln 10 / (release x rate / 1000)), so the written release is the time to
/// 90 % recovery. Stereo linked, no look-ahead.
/// </summary>
internal static class CompressorNectar
{
    /// <summary>The time constant of the power detector, in seconds.</summary>
    internal const double DetectorSeconds = 0.0004;

    /// <summary>How much lower than written the threshold is read, in dB.</summary>
    internal const double ThresholdOffsetDb = 1.25;

    /// <summary>The width of the knee in dB when the song writes none.</summary>
    internal const double KneeDb = 5.5;

    /// <summary>The attack: the gain moves towards less by 1 - e^(-AttackShape / (attack in samples)) per sample.</summary>
    internal const double AttackShape = 1.95;

    /// <summary>The release: ln 10, so the gain is 90 % back after the written release.</summary>
    internal const double ReleaseShape = 2.302585092994046;

    /// <summary>The reduction in dB (zero or more) of the static curve for a level of <paramref name="levelDb"/>.</summary>
    /// <param name="levelDb">The detected level (power in dB).</param>
    /// <param name="thresholdDb">The threshold as written.</param>
    /// <param name="ratio">The ratio.</param>
    /// <param name="kneeDb">The width of the knee.</param>
    /// <returns>The reduction.</returns>
    internal static double ReductionDb(double levelDb, double thresholdDb, double ratio, double kneeDb)
    {
        double d = levelDb - (thresholdDb - ThresholdOffsetDb), slope = 1 - (1 / ratio);
        if (2 * d <= -kneeDb) return 0;
        if (kneeDb > 0 && 2 * d < kneeDb)
        {
            double inside = d + (kneeDb / 2);
            return slope * inside * inside / (2 * kneeDb);
        }

        return slope * d;
    }

    /// <summary>The gain per frame (linear, makeup not included) for channels in sample units (or a key); the values may change per frame.</summary>
    /// <param name="detect">The channels the detector hears (the sound or the key), in sample units (full scale 32768).</param>
    /// <param name="length">The number of frames.</param>
    /// <param name="threshold">The threshold in dB per frame.</param>
    /// <param name="ratio">The ratio per frame.</param>
    /// <param name="attack">The attack in ms per frame.</param>
    /// <param name="release">The release in ms per frame.</param>
    /// <param name="kneeDb">The width of the knee.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The gain per frame.</returns>
    internal static double[] Gains(
        IReadOnlyList<Func<int, double>> detect, int length, Func<int, double> threshold, Func<int, double> ratio, Func<int, double> attack,
        Func<int, double> release, double kneeDb, int rate) => Gains(detect, length, threshold, ratio, attack, release, _ => kneeDb, rate);

    /// <summary>The gain per frame with the width of the knee per frame (a knee curve).</summary>
    /// <param name="detect">The channels the detector hears.</param>
    /// <param name="length">The number of frames.</param>
    /// <param name="threshold">The threshold in dB per frame.</param>
    /// <param name="ratio">The ratio per frame.</param>
    /// <param name="attack">The attack in ms per frame.</param>
    /// <param name="release">The release in ms per frame.</param>
    /// <param name="kneeDb">The width of the knee per frame.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The gain per frame.</returns>
    internal static double[] Gains(
        IReadOnlyList<Func<int, double>> detect, int length, Func<int, double> threshold, Func<int, double> ratio, Func<int, double> attack,
        Func<int, double> release, Func<int, double> kneeDb, int rate)
    {
        double[] gains = new double[length];
        Law law = new(rate);
        for (int i = 0; i < length; i++)
        {
            double p = 0;
            foreach (Func<int, double> channel in detect)
            {
                double x = channel(i) / 32768.0;
                p += x * x;
            }

            gains[i] = law.Next(p / detect.Count, threshold(i), ratio(i), attack(i), release(i), kneeDb(i));
        }

        return gains;
    }

    /// <summary>The law one frame at a time, its detector and gain kept between frames: <c>Gains</c> and the live twin of the compressor 2.0 run it.</summary>
    /// <param name="rate">The sample rate.</param>
    internal sealed class Law(int rate)
    {
        private readonly double detector = 1 - EngineMath.Exp(-1 / (DetectorSeconds * rate)), ln10 = EngineMath.Log(10);
        private double power, gain = 1, lastAttack = double.NaN, lastRelease = double.NaN, down = 1, up = 1;

        /// <summary>The gain of the next frame.</summary>
        /// <param name="meanPower">The mean of the squares of the channels the detector hears (full scale 1).</param>
        /// <param name="threshold">The threshold in dB.</param>
        /// <param name="ratio">The ratio.</param>
        /// <param name="attack">The attack in ms.</param>
        /// <param name="release">The release in ms.</param>
        /// <param name="kneeDb">The width of the knee.</param>
        /// <returns>The gain (linear).</returns>
        public double Next(double meanPower, double threshold, double ratio, double attack, double release, double kneeDb)
        {
            power += (meanPower - power) * detector;
            double target = 1;
            if (power > 1e-30)
            {
                double reduction = ReductionDb(10 * EngineMath.Log(power) / ln10, threshold, ratio, kneeDb);
                if (reduction > 0) target = EngineMath.Exp10(-reduction / 20);
            }

            if (attack != lastAttack)
            {
                lastAttack = attack;
                down = attack <= 0 ? 1 : 1 - EngineMath.Exp(-AttackShape / (attack * rate / 1000));
            }

            if (release != lastRelease)
            {
                lastRelease = release;
                up = release <= 0 ? 1 : 1 - EngineMath.Exp(-ReleaseShape / (release * rate / 1000));
            }

            gain += (target - gain) * (target < gain ? down : up);
            return gain;
        }

        /// <summary>Gets or sets what a frame leaves for the next one; the steps follow from the values given to <see cref="Next"/>.</summary>
        public (double Power, double Gain) State
        {
            get => (power, gain);
            set => (power, gain) = value;
        }

        /// <summary>Starts again from silence (a seek).</summary>
        public void Reset()
        {
            power = 0;
            gain = 1;
        }
    }
}
