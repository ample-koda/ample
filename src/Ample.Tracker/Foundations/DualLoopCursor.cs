namespace Ample.Tracker.Foundations;

public partial struct DualLoopCursor
{
    private LoopSpec spec;
    private int at;         // the way walked: a frame, and inside a loop its start plus the place in the period
    private long part;      // 1/2^32
    private bool held;
    private bool wrapped;   // the loop has turned at least once

    private int Start0 => held && spec.HoldEnd > spec.HoldStart ? spec.HoldStart : spec.LoopStart;

    private int End0 => held && spec.HoldEnd > spec.HoldStart ? spec.HoldEnd : spec.LoopEnd;

    private bool Turns => held && spec.HoldEnd > spec.HoldStart ? spec.HoldPingPong : spec.LoopPingPong;

    private int Period => Turns ? 2 * (End0 - Start0) : End0 - Start0;

    public partial void Start(in LoopSpec spec, int start)
    {
        this.spec = spec;
        at = Math.Max(0, start);
        part = 0;
        held = true;
        wrapped = false;
        Settle();
    }

    public partial void Release()
    {
        if (!held) return;
        int frame = Position;
        bool back = Backward;
        held = false;
        wrapped = false;
        at = frame;
        if (back && Turns && frame >= Start0 && frame < End0) at = Start0 + Period - 1 - (frame - Start0);
        Settle();
    }

    /// <summary>Puts a place behind the end of the loop back in it.</summary>
    private void Settle()
    {
        int start = Start0, period = Period;
        if (period <= 0) { at = Math.Min(at, spec.Length); return; }
        if (at < start + period) return;
        at = start + (at - start) % period;
        wrapped = true;
    }

    public partial void Advance(int whole, uint fraction, long steps)
    {
        long left = steps;
        while (left > 0 && !Ended)
        {
            long now = Math.Min(left, 1L << 20);
            long sum = part + fraction * now, carry = sum / 4294967296L;
            part = sum - carry * 4294967296L;
            long target = at + whole * now + carry;
            int start = Start0, period = Period;
            if (period <= 0) at = (int)Math.Min(target, spec.Length);
            else if (target < start + period) at = (int)target;
            else
            {
                at = (int)(start + (target - start) % period);
                wrapped = true;
            }

            left -= now;
        }

        if (Ended) part = 0;
    }

    public partial int Position => FrameAt(at);

    public partial uint Fraction => (uint)part;

    public partial bool Backward => Period > 0 && Turns && at >= End0;

    public partial bool Ended => Period <= 0 && at >= spec.Length;

    private int FrameAt(int place)
    {
        if (Period <= 0 || !Turns || place < End0) return place;
        return End0 - 1 - (place - End0);
    }

    public partial int Neighbour(int offset)
    {
        int place = at + offset, start = Start0, period = Period;
        if (period > 0)
        {
            if (place >= start + period) place = start + (place - start) % period;
            else if (place < start && wrapped) place += period;
            return place < 0 ? -1 : FrameAt(place);
        }

        return place < 0 || place >= spec.Length ? -1 : place;
    }
}
