namespace Ample.Stairway.Performance;

/// <summary>Where a prepared slot is.</summary>
public enum SlotState
{
    /// <summary>Nothing in the slot.</summary>
    Empty,

    /// <summary>The song of the slot is being warmed up in the background (notes, takes, the set made but silent).</summary>
    Warming,

    /// <summary>The song is ready: cueing it on deck B is instant.</summary>
    Ready,

    /// <summary>The song could not be prepared.</summary>
    Failed,
}

/// <summary>One of the virtual decks of the Prepared strip.</summary>
public sealed class PreparedSlot
{
    /// <summary>Gets the place of the slot, from 0.</summary>
    public int Index { get; init; }

    /// <summary>Gets or sets the song file (its path in the project).</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Gets or sets the name shown.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the state.</summary>
    public SlotState State { get; set; }

    /// <summary>Gets or sets whether the slot waits for its turn: songs are warmed one at a time, so the deck that plays keeps its sound.</summary>
    public bool Queued { get; set; }

    /// <summary>Gets or sets how far the warm-up is, 0 to 100.</summary>
    public int Percent { get; set; }

    /// <summary>Gets or sets why it failed.</summary>
    public string Why { get; set; } = string.Empty;

    /// <summary>Gets or sets when the slot was used last (a tick count; the least recently used set is dropped first).</summary>
    public long Used { get; set; }

    /// <summary>Gets or sets what the slot holds (the made set, the song's info and its plan; the screen decides the type).</summary>
    public object? Payload { get; set; }

    /// <summary>Gets the line the strip shows for the slot.</summary>
    public string Text => State switch
    {
        SlotState.Empty => "drop a song here",
        SlotState.Warming => Queued ? $"{Name}: queued" : $"{Name}: warming {Percent} %",
        SlotState.Ready => $"{Name}: READY",
        _ => $"{Name}: {(Why.Length == 0 ? "could not be prepared" : Why)}",
    };
}

/// <summary>
/// The Prepared strip (PF21): a few virtual decks that hold songs warmed up in the background, so cueing one on deck B is instant. This is the pure bookkeeping
/// (states, percent, which slot to let go of when
/// the memory cap is full); the screen does the warming. A slot that is let go keeps its takes on disk, only its made set goes.
/// </summary>
public sealed class PreparedSlots
{
    private readonly PreparedSlot[] slots;

    /// <summary>Initializes a new instance of the <see cref="PreparedSlots"/> class.</summary>
    /// <param name="count">The slots.</param>
    /// <param name="maxWarm">The most songs that are held made at once (the memory cap, a setting).</param>
    public PreparedSlots(int count = 4, int maxWarm = 4)
    {
        slots = [.. Enumerable.Range(0, Math.Max(1, count)).Select(i => new PreparedSlot { Index = i })];
        MaxWarm = Math.Max(1, maxWarm);
    }

    /// <summary>Gets the slots.</summary>
    public IReadOnlyList<PreparedSlot> Slots => slots;

    /// <summary>Gets or sets the most songs held made (warming or ready) at once.</summary>
    public int MaxWarm { get; set; }

    /// <summary>A song is put in a slot and starts warming.</summary>
    /// <param name="index">The slot.</param>
    /// <param name="path">The song file.</param>
    /// <param name="name">The name.</param>
    /// <param name="now">The time (a tick count).</param>
    /// <returns>The slot.</returns>
    public PreparedSlot Begin(int index, string path, string name, long now)
    {
        PreparedSlot s = slots[index];
        s.Path = path;
        s.Name = name;
        s.State = SlotState.Warming;
        s.Percent = 0;
        s.Queued = true;   // it waits for its turn until the screen says it warms (<see cref="Started"/>)
        s.Why = string.Empty;
        s.Used = now;
        s.Payload = null;
        return s;
    }

    /// <summary>The slot's turn has come: it warms now.</summary>
    /// <param name="index">The slot.</param>
    public void Started(int index) => slots[index].Queued = false;

    /// <summary>Sets how far a slot is (0 to 100; it only goes forward).</summary>
    /// <param name="index">The slot.</param>
    /// <param name="percent">The percent.</param>
    public void SetPercent(int index, int percent)
    {
        PreparedSlot s = slots[index];
        if (s.State == SlotState.Warming) s.Percent = Math.Max(s.Percent, Math.Clamp(percent, 0, 99));
    }

    /// <summary>The percent of a warm-up for the clips made of the clips there are.</summary>
    /// <param name="done">The clips made.</param>
    /// <param name="total">The clips.</param>
    /// <returns>0 to 100.</returns>
    public static int PercentOf(int done, int total) => total <= 0 ? 0 : (int)Math.Clamp(done * 100L / total, 0, 100);

    /// <summary>A slot is ready.</summary>
    /// <param name="index">The slot.</param>
    public void MarkReady(int index)
    {
        PreparedSlot s = slots[index];
        if (s.State != SlotState.Warming) return;
        s.State = SlotState.Ready;
        s.Percent = 100;
    }

    /// <summary>A slot could not be prepared.</summary>
    /// <param name="index">The slot.</param>
    /// <param name="why">Why.</param>
    public void Fail(int index, string why)
    {
        PreparedSlot s = slots[index];
        s.State = SlotState.Failed;
        s.Why = why ?? string.Empty;
        s.Payload = null;
    }

    /// <summary>Empties a slot.</summary>
    /// <param name="index">The slot.</param>
    public void Clear(int index)
    {
        PreparedSlot s = slots[index];
        s.State = SlotState.Empty;
        s.Path = string.Empty;
        s.Name = string.Empty;
        s.Percent = 0;
        s.Payload = null;
    }

    /// <summary>A slot was used (cued or looked at): it is the last one to go.</summary>
    /// <param name="index">The slot.</param>
    /// <param name="now">The time.</param>
    public void Touch(int index, long now) => slots[index].Used = now;

    /// <summary>The slot that holds a song that is ready, or null.</summary>
    /// <param name="path">The song file.</param>
    /// <returns>The slot.</returns>
    public PreparedSlot? FindReady(string path) => slots.FirstOrDefault(s => s.State == SlotState.Ready && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The slot that holds a song that is warming or ready, or null (the same song is not warmed twice).</summary>
    /// <param name="path">The song file.</param>
    /// <returns>The slot.</returns>
    public PreparedSlot? Find(string path) => slots.FirstOrDefault(s => s.State is SlotState.Ready or SlotState.Warming && string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The slots whose made set must be let go so that no more than <see cref="MaxWarm"/> are held: the least recently used ready ones. A warming slot is never chosen.</summary>
    /// <returns>The slots to let go, oldest first.</returns>
    public IReadOnlyList<PreparedSlot> Overflow()
    {
        int held = slots.Count(s => s.State == SlotState.Ready);   // a warming song is not dropped; it counts when it is ready
        int over = held - MaxWarm;
        if (over <= 0) return [];
        return [.. slots.Where(s => s.State == SlotState.Ready).OrderBy(s => s.Used).ThenBy(s => s.Index).Take(over)];
    }
}
