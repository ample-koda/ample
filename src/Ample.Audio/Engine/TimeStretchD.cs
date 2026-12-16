namespace Ample.Audio.Engine;

/// <summary>
/// <see cref="TimeStretch"/> in double (ample 3, plan/float-ample4): the same grains, windows (integer, Q15), search for the best grain, pitch marks and Q16 ratios, but
/// the samples are doubles at the 16-bit scale and every shift of a sum is a division, so nothing is rounded and nothing is clipped. The 16-bit path stays as it was.
/// </summary>
internal static class TimeStretchD
{
    /// <summary>Plays the sound faster or slower, cut or padded with silence to the same length.</summary>
    /// <param name="x">The samples (16-bit scale).</param>
    /// <param name="percent">The speed in hundredths of a percent.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The sound.</returns>
    internal static double[] Speed(double[] x, int percent, int rate)
    {
        int clamped = Math.Clamp(percent, 2500, 40000);
        return clamped == 10000 ? x : Stretch(x, x.Length, clamped * 65536L / 10000, rate);
    }

    /// <summary>Changes the speed along the output timeline while keeping the length (the curve of <see cref="TimeStretch.Speed(int[], int[], int)"/>).</summary>
    /// <param name="x">The samples (16-bit scale).</param>
    /// <param name="percent">The speed at every output sample, hundredths of a percent.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The sound.</returns>
    internal static double[] Speed(double[] x, int[] percent, int rate)
    {
        if (percent.Length == 0 || percent.All(value => value == 10000)) return x;
        int grain = Math.Max(64, rate / 20), hopOut = grain / 2;
        int[] window = Window(grain);
        double[] y = new double[x.Length];
        long inPosQ16 = 0;
        for (int outPos = 0; outPos < y.Length; outPos += hopOut)
        {
            int inPos = (int)(inPosQ16 >> 16);
            if (inPos >= x.Length) break;
            for (int i = 0; i < grain && outPos + i < y.Length; i++)
            {
                if (inPos + i < x.Length) y[outPos + i] += x[inPos + i] * window[i] / 32768.0;
            }

            inPosQ16 += (long)hopOut * Math.Clamp(percent[Math.Min(outPos, percent.Length - 1)], 2500, 40000) * 65536 / 10000;
        }

        return y;
    }

    /// <summary>Moves the pitch by hundredths of a semitone and keeps the length.</summary>
    /// <param name="x">The samples (16-bit scale).</param>
    /// <param name="cents">The shift in hundredths of a semitone.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="method">The method (granular, wsola, voice).</param>
    /// <returns>The sound.</returns>
    internal static double[] PitchShift(double[] x, int cents, int rate, int method)
    {
        int clamped = Math.Clamp(cents, -2400, 2400);
        if (clamped == 0) return x;
        long ratio = TimeStretch.RatioQ16Cents(clamped);
        if (method == TimeStretch.MethodVoice) return Psola(x, ratio, rate);
        int stretchedLength = (int)Math.Min(int.MaxValue / 2, (long)x.Length * ratio >> 16) + 2;
        double[] stretched = method == TimeStretch.MethodWsola ? StretchWsola(x, stretchedLength, 65536L * 65536 / ratio, rate) : Stretch(x, stretchedLength, 65536L * 65536 / ratio, rate);
        double[] y = new double[x.Length];
        for (int i = 0; i < y.Length; i++)
        {
            long position = i * ratio;
            int index = (int)(position >> 16), fraction = (int)(position & 0xFFFF);
            if (index + 1 >= stretched.Length) break;
            y[i] = ((stretched[index] * (65536 - fraction)) + (stretched[index + 1] * fraction)) / 65536.0;
        }

        return y;
    }

    private static int[] Window(int grain)
    {
        int[] window = new int[grain];
        for (int i = 0; i < grain; i++) window[i] = (int)(32768L * Math.Min(i, grain - i) * 2 / grain);
        return window;
    }

    private static double[] Stretch(double[] x, int outputLength, long speedQ16, int rate)
    {
        int grain = Math.Max(64, rate / 20), hopOut = grain / 2;
        long hopIn = hopOut * speedQ16 >> 16;
        int[] window = Window(grain);
        double[] y = new double[outputLength];
        for (long count = 0, outPos = 0; outPos < outputLength; count++, outPos += hopOut)
        {
            long inPos = count * hopIn;
            if (inPos >= x.Length) break;
            for (int i = 0; i < grain; i++)
            {
                long o = outPos + i, s = inPos + i;
                if (o >= outputLength) break;
                if (s < x.Length) y[o] += x[s] * window[i] / 32768.0;
            }
        }

        return y;
    }

    private static double[] StretchWsola(double[] x, int outputLength, long speedQ16, int rate)
    {
        int grain = Math.Max(256, rate / 25), hopOut = grain / 2, reach = Math.Max(16, rate / 200), step = 4;
        long hopIn = hopOut * speedQ16 >> 16;
        int[] window = Window(grain);
        double[] y = new double[outputLength];
        long previous = 0;
        bool first = true;
        for (long count = 0, outPos = 0; outPos < outputLength; count++, outPos += hopOut)
        {
            long nominal = count * hopIn, best = nominal;
            if (nominal >= x.Length) break;
            if (!first)
            {
                long target = previous + hopOut;
                double bestScore = double.NegativeInfinity;
                for (long candidate = Math.Max(0, nominal - reach); candidate <= nominal + reach; candidate += 1)
                {
                    double score = 0;
                    for (int i = 0; i < grain / 2; i += step)
                    {
                        long a = target + i, b = candidate + i;
                        if (a >= x.Length || b >= x.Length) break;
                        score += x[a] * x[b];
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = candidate;
                    }
                }
            }

            first = false;
            previous = best;
            for (int i = 0; i < grain; i++)
            {
                long o = outPos + i, src = best + i;
                if (o >= outputLength) break;
                if (src < x.Length) y[o] += x[src] * window[i] / 32768.0;
            }
        }

        return y;
    }

    private static double[] Psola(double[] x, long ratioQ16, int rate)
    {
        int frame = Math.Max(1, rate / 100), minLag = Math.Max(2, rate / 800), maxLag = Math.Max(minLag + 2, rate / 70), window = Math.Max(maxLag * 2, rate / 25);
        int frames = (x.Length / frame) + 1;
        int[] period = new int[frames];
        int fallback = rate / 100;
        for (int f = 0; f < frames; f++)
        {
            long start = ((long)f * frame) - (window / 2);
            double bestScore = 0, energy = 0;
            int bestLag = 0;
            int to = (int)Math.Min(x.Length - 1, start + window), from = (int)Math.Max(0, start);
            for (int i = from; i <= to; i += 2) energy += x[i] * x[i];
            if (energy > 0)
            {
                for (int lag = minLag; lag <= maxLag; lag++)
                {
                    double sum = 0;
                    for (int i = from; i + lag <= to; i += 2) sum += x[i] * x[i + lag];
                    if (sum > bestScore)
                    {
                        bestScore = sum;
                        bestLag = lag;
                    }
                }
            }

            period[f] = bestLag > 0 && bestScore * 10 > energy * 3 ? bestLag : fallback;
        }

        int PeriodAt(long position) => period[(int)Math.Clamp(position / frame, 0, frames - 1)];
        List<int> marks = [];
        long mark = PeriodAt(0);
        while (mark < x.Length)
        {
            int p = PeriodAt(mark), lo = (int)Math.Max(0, mark - (p / 4)), hi = (int)Math.Min(x.Length - 1, mark + (p / 4)), peak = (int)mark;
            if (p != fallback)
            {
                for (int i = lo; i <= hi; i++)
                {
                    if (Math.Abs(x[i]) > Math.Abs(x[peak])) peak = i;
                }
            }

            marks.Add(peak);
            int next = peak + PeriodAt(peak);
            mark = next > mark ? next : mark + Math.Max(2, PeriodAt(peak));
            if (marks.Count > x.Length) break;
        }

        if (marks.Count == 0) return x;
        double[] y = new double[x.Length];
        long gain = 65536L * 65536 / ratioQ16;
        long at = marks[0];
        while (at < x.Length)
        {
            int nearest = 0, bestDistance = int.MaxValue;
            int lowIndex = 0, highIndex = marks.Count - 1;
            while (lowIndex <= highIndex)
            {
                int mid = (lowIndex + highIndex) / 2;
                int distance = Math.Abs(marks[mid] - (int)at);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = mid;
                }

                if (marks[mid] < at) lowIndex = mid + 1; else highIndex = mid - 1;
            }

            int center = marks[nearest], p = Math.Max(2, PeriodAt(center));
            for (int i = -p; i < p; i++)
            {
                long o = at + i, src = center + i;
                if (o < 0 || o >= y.Length || src < 0 || src >= x.Length) continue;
                long weight = 32768L * (p - Math.Abs(i)) / p;
                y[o] += x[src] * weight / 32768.0 * gain / 65536.0;
            }

            at += Math.Max(1, p * 65536L / ratioQ16);
        }

        return y;
    }
}
