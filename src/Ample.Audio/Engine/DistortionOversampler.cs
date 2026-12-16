namespace Ample.Audio.Engine;

/// <summary>
/// The shaping of the distortion at four times the sample rate (ample 3, <c>oversample 4x</c>): one channel, one sample at a time, integers only, so the build,
/// the streaming twin and every machine give the same samples. The input is raised to four times the rate with a linear-phase low pass, each of the four points
/// is driven and shaped (hard clip or the soft curve), and the result is filtered by the same low pass and taken back to the rate. The harmonics the shaping makes
/// above half the sample rate are removed before they fold back (aliasing). Both filters are linear phase, so the output is <see cref="Latency"/> samples late:
/// the build feeds that many zeros after the end and drops as many at the start; the streaming twin declares it.
/// The filter: 97 taps, Kaiser window (beta 8), -6 dB at 20 kHz of 176.4 kHz (the same fraction of any rate); at least -71 dB from 24.5 kHz (the floor of taps in 1/65536); flat to 16 kHz.
/// Taps in 1/65536; the down filter and each of the four up phases sum to exactly 65536, so a constant passes unchanged. Twin: web/lib/distortion-core.mjs.
/// </summary>
public sealed class DistortionOversampler
{
    /// <summary>The input samples the output is late (half of each filter: 48 + 48 points at four times the rate).</summary>
    public const int Latency = 24;

    /// <summary>Extra fraction bits of the points at four times the rate.</summary>
    private const int Fine = 8;

    private const int UpLength = 25, Ring = 100;

    /// <summary>The low pass at four times the rate (97 taps, symmetric).</summary>
    internal static readonly int[] Down =
    [
        0, 2, 3, 3, 0, -6, -12, -12, -4, 12, 30, 37, 24, -12, -55, -83, -71, -11, 79, 155, 164, 80, -79, -242, -315, -229, 15, 319, 526, 492, 171, -333,
        -783, -911, -561, 198, 1053, 1554, 1319, 260, -1295, -2648, -2969, -1634, 1463, 5783, 10252, 13613, 14852, 13613, 10252, 5783, 1463, -1634, -2969,
        -2648, -1295, 260, 1319, 1554, 1053, 198, -561, -911, -783, -333, 171, 492, 526, 319, 15, -229, -315, -242, -79, 80, 164, 155, 79, -11, -71, -83,
        -55, -12, 24, 37, 30, 12, -4, -12, -12, -6, 0, 3, 3, 2, 0,
    ];

    /// <summary>The same low pass split in its four phases (times four: the zeros between the input samples), tap m on the input sample m samples back.</summary>
    internal static readonly int[][] Up =
    [
        [1, -2, -17, 94, -286, 658, -1262, 2105, -3131, 4214, -5181, 5852, 59446, 5852, -5181, 4214, -3131, 2105, -1262, 658, -286, 94, -17, -2, 1],
        [6, -25, 48, -46, -43, 320, -914, 1968, -3645, 6216, -10593, 23131, 54453, -6538, 1038, 792, -1332, 1275, -969, 620, -334, 147, -50, 11],
        [12, -47, 118, -221, 318, -316, 59, 682, -2246, 5276, -11876, 41009, 41009, -11876, 5276, -2246, 682, 59, -316, 318, -221, 118, -47, 12],
        [11, -50, 147, -334, 620, -969, 1275, -1332, 792, 1038, -6538, 54453, 23131, -10593, 6216, -3645, 1968, -914, 320, -43, -46, 48, -25, 6],
    ];

    // the last 25 input samples, each written twice (at a slot and 25 further), so the window of the up filter is one straight run
    internal readonly long[] Inputs = new long[2 * UpLength];

    // the last 100 shaped points at four times the rate, twice as well
    internal readonly long[] Points = new long[2 * Ring];

    internal int InputAt;
    internal int PointAt;

    /// <summary>Gets the input sample of <see cref="Latency"/> samples ago (after a <see cref="Step"/>): the dry sound that lines up with the output.</summary>
    public int Dry { get; private set; }

    /// <summary>Takes the next input sample and gives the driven and shaped sample of <see cref="Latency"/> samples ago.</summary>
    /// <param name="x">The input sample.</param>
    /// <param name="gain">The drive (Q15: 32768 is 0 dB), used for the four points of the sample 12 samples ago (the middle of the up filter).</param>
    /// <param name="hard">Hard clip, else the soft curve.</param>
    /// <returns>The shaped sample.</returns>
    public int Step(int x, long gain, bool hard)
    {
        Inputs[InputAt] = x;
        Inputs[InputAt + UpLength] = x;
        int newest = InputAt + UpLength;   // Inputs[newest - m] is the input of m samples ago
        Dry = (int)Inputs[newest - Latency];
        // the window: w[24 - m] is the input of m samples ago. The taps are symmetric (phases 0 and 2, the down filter) or mirror each other (phases 1
        // and 3), so pairs of samples are added before the multiplication: the same whole numbers as tap by tap, in fewer steps.
        ReadOnlySpan<long> w = Inputs.AsSpan(newest - (UpLength - 1), UpLength);
        int[] u0 = Up[0], u1 = Up[1], u2 = Up[2];
        long s0 = u0[12] * w[12], s1 = 0, s2 = 0, s3 = 0;
        for (int m = 0; m < 12; m++)
        {
            s0 += u0[m] * (w[24 - m] + w[m]);
            s2 += u2[m] * (w[24 - m] + w[m + 1]);
        }

        for (int m = 0; m < 24; m++)
        {
            s1 += u1[m] * w[24 - m];
            s3 += u1[m] * w[m + 1];
        }

        Points[PointAt] = Points[PointAt + Ring] = Shape(s0, gain, hard);
        Points[PointAt + 1] = Points[PointAt + 1 + Ring] = Shape(s1, gain, hard);
        Points[PointAt + 2] = Points[PointAt + 2 + Ring] = Shape(s2, gain, hard);
        Points[PointAt + 3] = Points[PointAt + 3 + Ring] = Shape(s3, gain, hard);

        // the output: the down filter centred on the first of the four points just made; q[96 - j] is the point j back (taps 0 and 96 are 0)
        ReadOnlySpan<long> q = Points.AsSpan(PointAt + Ring - 96, 97);
        long acc = Down[48] * q[48];
        for (int j = 1; j < 48; j++) acc += Down[j] * (q[96 - j] + q[j]);
        InputAt = InputAt == UpLength - 1 ? 0 : InputAt + 1;
        PointAt = PointAt == Ring - 4 ? 0 : PointAt + 4;
        return (int)((acc + (1L << (15 + Fine))) >> (16 + Fine));
    }

    // a point of the up filter (taps in 1/65536) to Fine bits, driven and shaped
    private static long Shape(long sum, long gain, bool hard)
    {
        const long Top = 32767L << Fine, Knee = 32768L << Fine;
        long v = ((sum + (1L << (15 - Fine))) >> (16 - Fine)) * gain >> 15;
        return hard ? Math.Clamp(v, -Top, Top) : v * Top / (Knee + Math.Abs(v));
    }

    /// <summary>
    /// The same shaping in double (ample 3): the taps divided by 65536, the points not rounded, the output not rounded. The scale is the 16-bit one (full scale 32768),
    /// the soft curve and the hard clip keep their 32767 ceiling and 32768 knee. <see cref="Latency"/> zeros follow the end as in <see cref="Run"/>.
    /// </summary>
    /// <param name="x">The input at the 16-bit scale.</param>
    /// <param name="count">The samples.</param>
    /// <param name="gainAt">The drive (1 is 0 dB) of a sample index.</param>
    /// <param name="hard">Hard clip, else the soft curve.</param>
    /// <param name="driven">The output (at least <paramref name="count"/> long).</param>
    public static void RunD(double[] x, int count, Func<int, double> gainAt, bool hard, double[] driven)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(gainAt);
        ArgumentNullException.ThrowIfNull(driven);
        double[] inputs = new double[2 * UpLength], points = new double[2 * Ring];
        int inputAt = 0, pointAt = 0;
        for (int t = 0; t < count + Latency; t++)
        {
            double gain = gainAt(Math.Clamp(t - (Latency / 2), 0, Math.Max(0, count - 1)));
            double v = t < count ? x[t] : 0;
            inputs[inputAt] = v;
            inputs[inputAt + UpLength] = v;
            int newest = inputAt + UpLength;
            for (int phase = 0; phase < 4; phase++)
            {
                int[] taps = Up[phase];
                double sum = 0;
                for (int m = 0; m < taps.Length; m++) sum += taps[m] / 65536.0 * inputs[newest - m];
                double driven4 = sum * gain;
                double shaped = hard ? Math.Clamp(driven4, -32767.0, 32767.0) : driven4 * 32767.0 / (32768.0 + Math.Abs(driven4));
                points[pointAt + phase] = shaped;
                points[pointAt + phase + Ring] = shaped;
            }

            int centre = pointAt + Ring;
            double acc = 0;
            for (int j = 0; j < Down.Length; j++) acc += Down[j] / 65536.0 * points[centre - j];
            inputAt = inputAt == UpLength - 1 ? 0 : inputAt + 1;
            pointAt = pointAt == Ring - 4 ? 0 : pointAt + 4;
            if (t >= Latency) driven[t - Latency] = acc;
        }
    }

    /// <summary>Forgets every sample (silence before the next one).</summary>
    public void Reset()
    {
        Array.Clear(Inputs);
        Array.Clear(Points);
        InputAt = 0;
        PointAt = 0;
        Dry = 0;
    }

    /// <summary>
    /// The driven and shaped samples of a whole channel, in time with the input (the build): <paramref name="count"/> samples of <paramref name="x"/>, then
    /// <see cref="Latency"/> zeros to let the last ones out.
    /// </summary>
    /// <param name="x">The input (only the first <paramref name="count"/> samples are read).</param>
    /// <param name="count">The samples.</param>
    /// <param name="gainAt">The drive (Q15) of a sample index from 0 to count - 1.</param>
    /// <param name="hard">Hard clip, else the soft curve.</param>
    /// <param name="driven">The output (at least <paramref name="count"/> long).</param>
    public static void Run(int[] x, int count, Func<int, long> gainAt, bool hard, int[] driven)
    {
        ArgumentNullException.ThrowIfNull(x);
        ArgumentNullException.ThrowIfNull(gainAt);
        ArgumentNullException.ThrowIfNull(driven);
        DistortionOversampler shaper = new();
        for (int t = 0; t < count + Latency; t++)
        {
            int middle = Math.Clamp(t - (Latency / 2), 0, Math.Max(0, count - 1));
            int y = shaper.Step(t < count ? x[t] : 0, gainAt(middle), hard);
            if (t >= Latency) driven[t - Latency] = y;
        }
    }
}
