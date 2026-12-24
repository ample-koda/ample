namespace Ample.Audio.Tracker;

/// <summary>
/// Saved states of one tracker block that plays, so that an edit or a jump need not walk from the start: one every two seconds for the last minute, one every fifteen seconds
/// before that, and never more bytes than its bound (the oldest go first, every other one, so that a part of the whole song stays). It may be used from several threads.
/// </summary>
/// <param name="rate">Frames per second.</param>
/// <param name="mostBytes">The most bytes.</param>
public sealed class TrackerStates(int rate, long mostBytes = TrackerStates.MostBytes)
{
    /// <summary>The bound of a block that plays: 64 MiB.</summary>
    public const long MostBytes = 64L << 20;

    /// <summary>The seconds between two states of the last minute.</summary>
    public const int NearSeconds = 2;

    /// <summary>The seconds between two older states.</summary>
    public const int FarSeconds = 15;

    /// <summary>How many seconds before the newest state are near.</summary>
    public const int NearWindow = 60;

    private readonly Lock gate = new();
    private readonly SortedList<long, (long[] State, TrackerPrepared? Of)> kept = [];
    private long bytes;

    /// <summary>Gets the bytes it holds.</summary>
    public long Bytes
    {
        get
        {
            lock (gate) return bytes;
        }
    }

    /// <summary>Gets how many states it holds.</summary>
    public int Count
    {
        get
        {
            lock (gate) return kept.Count;
        }
    }

    /// <summary>Whether a state at a frame is worth keeping: there is none in the two seconds before it.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>True when it is.</returns>
    public bool Wants(long frame)
    {
        if (frame <= 0) return false;
        lock (gate)
        {
            int at = Before(frame);
            return at < 0 ? frame >= (long)NearSeconds * rate : frame - kept.Keys[at] >= (long)NearSeconds * rate;
        }
    }

    /// <summary>Keeps a state.</summary>
    /// <param name="frame">The frame it stands at.</param>
    /// <param name="state">The state.</param>
    /// <param name="of">The block it is a state of, or null when all states are of one block.</param>
    public void Add(long frame, long[] state, TrackerPrepared? of = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (gate)
        {
            if (kept.TryGetValue(frame, out (long[] State, TrackerPrepared? Of) old)) bytes -= 8L * old.State.Length;
            kept[frame] = (state, of);
            bytes += 8L * state.Length;
            Thin(frame);
        }
    }

    /// <summary>The last state at or before a frame.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The frame and the state, or null.</returns>
    public (long Frame, long[] State)? At(long frame)
    {
        lock (gate)
        {
            int at = Before(frame);
            return at < 0 ? null : (kept.Keys[at], kept.Values[at].State);
        }
    }

    /// <summary>The last state at or before a frame that a block may go on from, its own or one of the block before an edit.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="holds">Whether a state of this block (null: the block itself) at this frame is one of the block that asks.</param>
    /// <returns>The frame, the state and its block, or null.</returns>
    internal (long Frame, long[] State, TrackerPrepared? Of)? At(long frame, Func<TrackerPrepared?, long, bool> holds)
    {
        lock (gate)
        {
            for (int at = Before(frame); at >= 0; at--)
            {
                if (holds(kept.Values[at].Of, kept.Keys[at])) return (kept.Keys[at], kept.Values[at].State, kept.Values[at].Of);
            }

            return null;
        }
    }

    /// <summary>Lets go of every state that a block may not go on from.</summary>
    /// <param name="holds">Whether a state of this block at this frame stays.</param>
    internal void Keep(Func<TrackerPrepared?, long, bool> holds)
    {
        lock (gate)
        {
            for (int at = kept.Count - 1; at >= 0; at--)
            {
                if (!holds(kept.Values[at].Of, kept.Keys[at])) Drop(at);
            }
        }
    }

    /// <summary>Every state, oldest first (a new player of the same block after an edit).</summary>
    /// <returns>The frames, the states and their blocks.</returns>
    internal IReadOnlyList<(long Frame, long[] State, TrackerPrepared? Of)> All()
    {
        lock (gate) return [.. kept.Select(k => (k.Key, k.Value.State, k.Value.Of))];
    }

    /// <summary>Lets go of all.</summary>
    public void Clear()
    {
        lock (gate)
        {
            kept.Clear();
            bytes = 0;
        }
    }

    // the place of the last state at or before a frame, or -1
    private int Before(long frame)
    {
        int low = 0, high = kept.Count - 1, found = -1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (kept.Keys[middle] <= frame) (found, low) = (middle, middle + 1);
            else high = middle - 1;
        }

        return found;
    }

    private void Thin(long newest)
    {
        // the states that are no longer near: one in fifteen seconds stays, counted from the one before it
        long near = newest - ((long)NearWindow * rate);
        for (int i = 1; i < kept.Count && kept.Keys[i] < near;)
        {
            if (kept.Keys[i] - kept.Keys[i - 1] < (long)FarSeconds * rate) Drop(i);
            else i++;
        }

        // over the bound: every other one of the oldest half, until it fits; the first and the newest stay as long as there are two
        while (bytes > mostBytes && kept.Count > 1)
        {
            if (kept.Count == 2) Drop(0);
            else for (int i = 1; i < Math.Max(2, kept.Count / 2); i++) Drop(i);
        }
    }

    private void Drop(int at)
    {
        bytes -= 8L * kept.Values[at].State.Length;
        kept.RemoveAt(at);
    }
}
