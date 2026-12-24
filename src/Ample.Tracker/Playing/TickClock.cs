namespace Ample.Tracker.Playing;

/// <summary>Gives the frames of each tick without ever losing a part of one: a tick is a fraction, and what is left over goes to the next. Or as OpenMPT does it
/// (<see cref="TrackerTicks.OpenMpt"/>), to the frame: GetTickDuration, Sndfile.cpp 1875-1926.</summary>
internal sealed class TickClock
{
    /// <summary>The numbers of the clock, by the names of <see cref="K"/>.</summary>
    internal readonly int[] State = new int[K.Size];

    private readonly int[] work = new int[K.Size];
    private readonly int[] sum = new int[Wide.Size];
    private readonly int[] times = new int[Wide.Size];
    private readonly int rate;
    private readonly TempoMode mode;
    private readonly int up;
    private readonly int down;
    private readonly bool cuts;

    /// <summary>A clock at a rate; factor above 1 plays faster.</summary>
    internal TickClock(int rate, TempoMode mode, Rational factor, TrackerTicks ticks = TrackerTicks.Exact)
    {
        this.rate = rate;
        this.mode = mode;
        up = factor.Numerator;
        down = factor.Denominator;
        cuts = ticks == TrackerTicks.OpenMpt;
    }

    /// <summary>Forgets everything.</summary>
    internal void Reset() => Array.Clear(State);

    /// <summary>Whether what is saved up in a state that was read is a part of a frame.</summary>
    internal bool IsPossible => Loose >= 0 && Loose < 1;

    private double Loose => Bits.Join((uint)State[K.Loose], (uint)State[K.Loose + 1]);

    /// <summary>The frames of the next tick, at least 1.</summary>
    internal int Next(int tempo, int speed, int rows, long weight)
    {
        int high = (int)(weight / 65536), low = (int)(weight % 65536);
        bool modern = mode == TempoMode.Modern;
        if (cuts && modern) return Saved(tempo, speed, rows, weight);
        if (State[K.Tempo] != tempo || (modern && (State[K.Speed] != speed || State[K.Rows] != rows || State[K.Weight] != high || State[K.Weight + 1] != low)))
        {
            Change(tempo, speed, rows, weight);
            State[K.Weight] = high;
            State[K.Weight + 1] = low;
        }

        int frames = State[K.Step];
        if (!cuts)
        {
            Wide.Add(State, K.Rem, State, K.Part);
            if (Wide.Compare(State, K.Rem, State, K.D) >= 0)
            {
                Wide.Subtract(State, K.Rem, State, K.D);
                frames++;
            }
        }

        return Math.Max(1, frames);
    }

    // the modern tempo of OpenMPT: the same sums in the same doubles, so that a frame falls in the same tick
    private int Saved(int tempo, int speed, int rows, long weight)
    {
        double exact = rate * (60.0 / (tempo / 10000.0 * ((double)speed * rows)));
        exact = exact * weight / 16777216.0;
        if (up != down) exact = exact * down / up;
        int frames = (int)Math.Min(exact, 1073741824.0);
        double saved = Loose + (exact - frames);
        if (saved >= 1)
        {
            frames++;
            saved--;
        }

        // past the longest tick there is nothing to save
        if (!(saved >= 0 && saved < 1)) saved = 0;
        State[K.Loose] = unchecked((int)Bits.High(saved));
        State[K.Loose + 1] = unchecked((int)Bits.Low(saved));
        return Math.Max(1, frames);
    }

    private void Change(int tempo, int speed, int rows, long weight)
    {
        int[] w = work;
        Wide.Set(w, K.N, rate);
        Wide.Multiply(w, K.N, mode == TempoMode.Classic ? 25000 : mode == TempoMode.Alternative ? 10000 : 600000);
        Wide.Multiply(w, K.N, down);
        Wide.Set(w, K.D, tempo);
        Wide.Multiply(w, K.D, up);
        if (mode == TempoMode.Modern)
        {
            Wide.Multiply(w, K.N, weight);
            Wide.Multiply(w, K.D, 1L << 24);
            Wide.Multiply(w, K.D, speed);
            Wide.Multiply(w, K.D, rows);
        }

        // whole frames and what is left: long division, one bit at a time
        long step = 0;
        Wide.Set(w, K.Part, 0);
        for (int bit = 127; bit >= 0; bit--)
        {
            Wide.Double(w, K.Part, Wide.Bit(w, K.N, bit));
            step = Math.Min(step * 2, 1L << 40);
            if (Wide.Compare(w, K.Part, w, K.D) < 0) continue;
            Wide.Subtract(w, K.Part, w, K.D);
            step++;
        }

        // what was saved up keeps its size: rem' = floor(rem x D' / D)
        Wide.Set(w, K.Rem, 0);
        if (State[K.Tempo] != 0)
        {
            Wide.Set(sum, 0, 0);
            Wide.Copy(State, K.Rem, times, 0);
            for (int bit = 127; bit >= 0; bit--)
            {
                Wide.Double(w, K.Rem, 0);
                Wide.Double(sum, 0, 0);
                if (Wide.Bit(w, K.D, bit) != 0) Wide.Add(sum, 0, times, 0);
                for (int again = 0; again < 2 && Wide.Compare(sum, 0, State, K.D) >= 0; again++)
                {
                    Wide.Subtract(sum, 0, State, K.D);
                    Increase(w, K.Rem);
                }
            }
        }

        w[K.Step] = (int)Math.Min(step, 1L << 30);
        w[K.Tempo] = tempo;
        w[K.Speed] = speed;
        w[K.Rows] = rows;
        w[K.Loose] = State[K.Loose];
        w[K.Loose + 1] = State[K.Loose + 1];
        for (int i = 0; i < K.Size; i++) State[i] = w[i];
    }

    private static void Increase(int[] a, int at)
    {
        for (int i = 0; i < Wide.Size; i++)
        {
            a[at + i]++;
            if (a[at + i] < 65536) return;
            a[at + i] = 0;
        }
    }
}
