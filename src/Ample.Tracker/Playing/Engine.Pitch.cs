// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
using Ample.Speech;

namespace Ample.Tracker.Playing;

// What a note, a slide and a period are in the numbers of each program (plan/tracker/CORE-ENGINE.md section 5).

internal sealed partial class Engine
{
    /// <summary>The lowest and the highest place that a sample can have in pitch, in 1/16 Hz.</summary>
    private const double MostFrequency = 4294967295.0;

    /// <summary>The period of a note from 1, with the fine tune and the rate of its sample.</summary>
    internal int PeriodOf(int written, int fineTune, int c5)
    {
        if (written < 1) return 0;
        int note = written - 1;
        if (!Score.IsMod && !Score.IsXm)
        {
            int octave = note / 12;
            if (Score.Hertz)
            {
                double hertz = Math.Floor((double)c5 * Tables.SlideUp[note % 12 * 16] * (1 << octave) / 2097152.0);
                return (int)Math.Clamp(hertz, 1.0, 1073741823.0);
            }

            int base0 = Tables.S3mPeriods[note % 12] << 5;
            if (Score.Linear) return base0 >> octave;
            double rate = c5 < 1 ? 8363.0 : c5;
            return (int)Math.Clamp(Math.Floor(8363.0 * base0 / (rate * (1 << octave))), 1.0, 1073741823.0);
        }

        if (Score.IsXm)
        {
            if (note < 12) note = 12;
            note -= 12;
            int fine = quirks.Has(Quirk.Ft2FinetunePrecision) ? fineTune & ~7 : fineTune;
            if (Score.Profile.Pitch == PitchLaw.Ft2Linear) return Math.Max(1, ((120 - note) << 6) - fine / 2);
            int step = (note % 12) << 3, eighth = fine / 16, part = Math.Abs(fine) & 15;
            int one = Tables.XmPeriods[Math.Clamp(step + eighth + 8, 0, 103)];
            int next = fine < 0 ? eighth - 1 : eighth + 1;
            int two = Tables.XmPeriods[Math.Clamp(step + next + 8, 0, 103)];
            return ((one * (16 - part) + two * part) << 1) >> (note / 12);
        }

        if (fineTune != 0 || note < 24 || note >= 24 + Tables.ModPeriods.Length)
        {
            return (Tables.TunedPeriods[(fineTune & 15) * 12 + note % 12] << 5) >> (note / 12);
        }

        return Tables.ModPeriods[note - 24] << 2;
    }

    /// <summary>The note whose period is nearest below, 1 to 128.</summary>
    internal int NoteFrom(int period, int fineTune, int c5)
    {
        if (period == 0) return 0;
        int fine = quirks.Has(Quirk.Ft2Periods) ? fineTune + 64 : fineTune;
        int low = 1, count = 128;
        while (count > 0)
        {
            int step = count / 2, middle = low + step, there = PeriodOf(middle, fine, c5);
            if ((there > period && !Score.Hertz) || (there < period && Score.Hertz) || there == 0)
            {
                low = middle + 1;
                count -= step + 1;
            }
            else count = step;
        }

        return low;
    }

    /// <summary>The pitch of a period in 1/16 Hz, a whole number; part is 1/256 of a period.</summary>
    internal double FrequencyOf(int written, int part, int c5)
    {
        if (written < 1) return 0;
        int period = written;
        if (Score.IsXm)
        {
            bool ft2 = quirks.Has(Quirk.Ft2Periods);
            if (ft2) period &= 0xFFFF;
            if (Score.Profile.Pitch == PitchLaw.Ft2Linear)
            {
                if (!ft2 && period > 29 * 768) return 0;
                // a period past the table makes a number without sign turn round (GetFreqFromPeriod)
                int octave = ft2 ? (14 - (int)((uint)(9216 + 767 - period) / 768)) & 0x1F : period / 768 + 2;
                return Math.Floor(Tables.XmLinear[period % 768] * 64.0 / PowerOfTwo(octave));
            }

            return Math.Floor(8363.0 * 1712 * 16 / Math.Max(1, period));
        }

        if (Score.IsMod) return Math.Floor(3546895.0 * 4 * 16 / period);
        // a period has 24 bits there, which in hertz is the highest pitch (GetFreqFromPeriod)
        double fine = Math.Min(period, 0xFFFFFF) * 256.0 + part;
        if (Score.Hertz) return Math.Floor(fine / 16);
        double top = Score.Linear ? c5 : 8363.0;
        return Math.Min(MostFrequency, Math.Floor(top * 1712 * 256 * 16 / fine));
    }

    private static double PowerOfTwo(int n)
    {
        double value = 1;
        for (int i = 0; i < n; i++) value *= 2;
        return value;
    }

    /// <summary>Moves a period; amount above 0 is up in pitch. 0 comes back when the pitch left the range of the program and the voice stops.</summary>
    internal int SlidePeriod(int period, int amount, bool glides)
    {
        if (period == 0 || amount == 0) return period;
        long next;
        if (Score.Linear && !Score.IsXm)
        {
            int size = Math.Abs(amount);
            bool rises = (amount > 0) == Score.Hertz;
            next = period;
            if (size < 16) next = Rounded(next, rises ? Tables.FineSlideUp[size] : Tables.FineSlideDown[size]);
            else
            {
                for (int left = size / 4; left > 0; left -= 255)
                {
                    int part = Math.Min(left, 255);
                    next = Rounded(next, rises ? Tables.SlideUp[part] : Tables.SlideDown[part]);
                }
            }

            if (next == period) next = rises ? period + 1 : Math.Max(1, period - 1);
        }
        else if (Score.Hertz)
        {
            double under = 14317456.0 - (double)amount * period;
            if (under <= 0) return glides ? 0x3FFFFFFF : 0;
            next = (long)Math.Floor(14317456.0 * period / under);
        }
        else next = (long)period - amount;

        if (next < 1) return Score.IsS3m && !glides ? 0 : 1;
        return (int)Math.Min(next, 0x3FFFFFFF);
    }

    /// <summary>A period times a factor of 1/65536, rounded.</summary>
    private static long Rounded(long period, int factor) => Math.Min(0x3FFFFFFF, (period * factor + 32768) / 65536);

    /// <summary>Slides the pitch of a voice.</summary>
    private void Slide(int v, int amount, bool glides)
    {
        if (Vi[v + V.Period] == 0) return;
        Vi[v + V.Period] = SlideOrStop(v, Vi[v + V.Period], amount, glides);
    }

    /// <summary>Moves a period, and stops the voice when it left the range of the program.</summary>
    private int SlideOrStop(int v, int period, int amount, bool glides)
    {
        int next = SlidePeriod(period, amount, glides);
        if (next != 0 || period == 0) return next;
        StopVoice(v);
        return Score.Hertz ? 0 : 1;
    }

    /// <summary>The fine steps from one note to another.</summary>
    private static int StepsBetween(TrackerTuning tuning, int from, int to) => (to - from) * (tuning.FineSteps + 1);

    /// <summary>The factor of a number of cents.</summary>
    internal static double CentsToRatio(double cents) => cents == 0 ? 1 : DeterministicMath.Exp2(cents / 1200);
}
