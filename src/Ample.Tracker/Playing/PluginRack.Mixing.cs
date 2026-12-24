// After OpenMPT soundlib/plugins/PlugInterface.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

internal sealed partial class PluginRack
{
    // where the sound of a slot goes: another place, or Count for the sum; and what a slot of the master takes in first, -1 for nothing
    private readonly int[] goal;
    private readonly int[] gather;

    // delay lines that make up for slow plugins: the voices of every slot, the voices of the sum, the result of every slot, and what a
    // slot of the master takes in
    private readonly float[][] delays;
    private readonly int[] delayAt;

    // the dry sound of a slow plugin waits for the wet one
    private readonly float[][] dryDelays;
    private readonly int[] dryAt;

    // The way of the sound through the slots, in their order. A slot of the master takes in all that was mixed until then, and what comes out
    // is the new mix: a later slot is added behind it. Every buffer that is taken over starts anew, so it counts as another place in time.
    private int MeasureLatency()
    {
        int[] late = new int[Count * 2 + 1], now = new int[Count + 1], into = new int[Count], from = new int[Count], result = new int[Count];
        int[] mixed = new int[Count];
        for (int b = 0; b <= Count; b++) now[b] = b;
        int mix = Count, next = Count + 1;
        for (int i = 0; i < Count; i++)
        {
            bool here = mix == i;
            if (here) mix = Count;
            goal[i] = output[i] >= 0 ? output[i] : mix;
            gather[i] = -1;
            into[i] = now[i];
            if ((slots[i].Routing & 1) != 0)
            {
                if (!here)
                {
                    gather[i] = mix;
                    mixed[i] = now[mix];
                    late[into[i]] = Math.Max(late[into[i]], late[now[mix]]);
                    now[mix] = next++;
                }

                mix = goal[i];
            }

            int own = hosted[i] && (slots[i].Routing & 2) == 0 ? Math.Max(0, host!.Latency(slots[i].Slot)) : 0;
            from[i] = late[into[i]] + own;
            dryDelays[i] = new float[own * 2];
            result[i] = now[goal[i]];
            late[result[i]] = Math.Max(late[result[i]], from[i]);
        }

        for (int b = 0; b <= Count; b++) delays[b] = new float[late[b] * 2];
        for (int i = 0; i < Count; i++)
        {
            delays[Count + 1 + i] = new float[(late[result[i]] - from[i]) * 2];
            delays[Count * 2 + 1 + i] = new float[(gather[i] < 0 ? 0 : late[into[i]] - late[mixed[i]]) * 2];
        }

        return late[now[Count]];
    }

    private void ClearDelays()
    {
        foreach (float[] line in delays) Array.Clear(line);
        foreach (float[] line in dryDelays) Array.Clear(line);
        Array.Clear(delayAt);
        Array.Clear(dryAt);
    }

    /// <summary>Lets a sound wait for the length of a line.</summary>
    private static void Delay(float[] line, int[] places, int number, double[] left, double[] right, int frames)
    {
        int size = line.Length / 2, at = places[number];
        if (size == 0) return;
        for (int i = 0; i < frames; i++)
        {
            double l = line[at * 2], r = line[at * 2 + 1];
            line[at * 2] = (float)left[i];
            line[at * 2 + 1] = (float)right[i];
            left[i] = l;
            right[i] = r;
            at++;
            if (at == size) at = 0;
        }

        places[number] = at;
    }

    /// <summary>Makes a block at the start of the buses empty.</summary>
    internal void ClearBuses(int frames)
    {
        for (int i = 0; i < Count; i++)
        {
            Array.Clear(BusL[i], 0, frames);
            Array.Clear(BusR[i], 0, frames);
        }
    }

    /// <summary>Runs all slots, in their order, over the block that lies in the buses, and adds what comes out to the sum or to the slot behind
    /// it. A slot of the master takes the whole mix until then.</summary>
    internal void Run(double[] sumL, double[] sumR, int frames)
    {
        for (int i = 0; i < Count; i++) Delay(delays[i], delayAt, i, BusL[i], BusR[i], frames);
        Delay(delays[Count], delayAt, Count, sumL, sumR, frames);
        for (int i = 0; i < Count; i++)
        {
            if (gather[i] >= 0)
            {
                double[] mixL = gather[i] < Count ? BusL[gather[i]] : sumL, mixR = gather[i] < Count ? BusR[gather[i]] : sumR;
                Delay(delays[Count * 2 + 1 + i], delayAt, Count * 2 + 1 + i, mixL, mixR, frames);
                Add(mixL, mixR, BusL[i], BusR[i], frames);
                Array.Clear(mixL, 0, frames);
                Array.Clear(mixR, 0, frames);
            }

            double[] toL = goal[i] < Count ? BusL[goal[i]] : sumL, toR = goal[i] < Count ? BusR[goal[i]] : sumR;
            RunSlot(i, BusL[i], BusR[i], toL, toR, frames);
            Delay(delays[Count + 1 + i], delayAt, Count + 1 + i, wetL, wetR, frames);
            Add(wetL, wetR, toL, toR, frames);
        }

        waiting = 0;
    }

    private static void Add(double[] fromL, double[] fromR, double[] toL, double[] toR, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            toL[i] += fromL[i];
            toR[i] += fromR[i];
        }
    }

    /// <summary>One slot: from its bus into the wet block, mixed as the slot says; one way of mixing looks at what the goal holds already.</summary>
    private void RunSlot(int place, double[] inL, double[] inR, double[] toL, double[] toR, int frames)
    {
        bool pass = (slots[place].Routing & 2) != 0 || (!hosted[place] && Effects[place].Kind == BuiltInKind.None);
        if (pass)
        {
            Follow(place);
            for (int i = 0; i < frames; i++)
            {
                wetL[i] = inL[i];
                wetR[i] = inR[i];
            }

            return;
        }

        for (int i = 0; inside != 1 && i < frames; i++)
        {
            inL[i] *= inside;
            inR[i] *= inside;
        }

        if (hosted[place])
        {
            for (int i = 0; i < frames; i++)
            {
                given[i * 2] = (float)inL[i];
                given[i * 2 + 1] = (float)inR[i];
            }

            host!.Process(slots[place].Slot, given, taken, frames);
            for (int i = 0; i < frames; i++)
            {
                double l = taken[i * 2], r = taken[i * 2 + 1];
                wetL[i] = double.IsFinite(l) ? l : 0;
                wetR[i] = double.IsFinite(r) ? r : 0;
            }

            Delay(dryDelays[place], dryAt, place, inL, inR, frames);
        }

        int done = 0;
        for (int e = 0; e <= waiting; e++)
        {
            if (e < waiting && eventPlace[e] != place) continue;
            int until = e < waiting ? Math.Min(eventAt[e], frames) : frames;
            if (until > done)
            {
                if (!hosted[place]) Effects[place].Run(inL, inR, wetL, wetR, done, until - done);
                Mix(place, inL, inR, toL, toR, done, until);
                done = until;
            }

            if (e < waiting) Apply(place, eventWhat[e], eventValue[e]);
        }
    }

    /// <summary>A slot that rests still takes its values.</summary>
    private void Follow(int place)
    {
        for (int e = 0; e < waiting; e++)
        {
            if (eventPlace[e] == place) Apply(place, eventWhat[e], eventValue[e]);
        }
    }

    /// <summary>The wet and the dry sound together, in the six ways of OpenMPT; the result takes the place of the wet one.</summary>
    private void Mix(int place, double[] inL, double[] inR, double[] toL, double[] toR, int from, int until)
    {
        TrackerPlugin slot = slots[place];
        double wet = 1 - mixedDry[place], dry = mode[place] == 6 ? 1 : mixedDry[place];
        if (wide[place])
        {
            wet = 2 * wet - 1;
            dry = -wet;
        }

        wet *= gain[place];
        dry *= gain[place];
        bool also = (slot.Routing & 4) != 0 && mode[place] != 6, wave = Effects[place].Kind == BuiltInKind.Lfo;
        for (int i = from; i < until; i++)
        {
            double a = inL[i], b = inR[i], l = wave ? a : wetL[i], r = wave ? b : wetR[i], outL, outR;
            switch (mode[place])
            {
                case 1:
                    outL = a - l * wet;
                    outR = b - r * wet;
                    break;
                case 2:
                    outL = l - a * dry;
                    outR = r - b * dry;
                    break;
                case 3:
                    outL = a * wet - l;
                    outR = b * wet - r;
                    break;
                case 4:
                    double middle = (toL[i] + toR[i]) * inside + a + b;
                    outL = l * wet + a - middle;
                    outR = r * wet + b - middle;
                    break;
                case 5:
                    double w = wide[place] ? wet / 2 : wet, d = wide[place] ? dry / 2 : dry;
                    outL = w * (l - a) + d * (b - r);
                    outR = d * (l - a) + w * (b - r);
                    break;
                default:
                    outL = l * wet + a * dry;
                    outR = r * wet + b * dry;
                    break;
            }

            wetL[i] = (also ? outL + a : outL) / inside;
            wetR[i] = (also ? outR + b : outR) / inside;
        }
    }
}
