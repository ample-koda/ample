namespace Ample.Plugins.Glue;

/// <summary>The events of one block in memory a plugin reads: one place of the same size per event. It grows, so no event is left out and none is written past the end.</summary>
/// <param name="place">The bytes of one event.</param>
internal sealed unsafe class EventRoom(int place) : IDisposable
{
    private nint memory;
    private int room;

    /// <summary>Gets how many events there are.</summary>
    public int Count { get; private set; }

    /// <summary>Forgets the events; the memory stays.</summary>
    public void Clear() => Count = 0;

    /// <summary>Makes a place for one more event. The places of before can move: ask for them with <see cref="At"/> once the last one is made.</summary>
    /// <returns>The place, all zeros.</returns>
    public byte* Add()
    {
        if (Count == room)
        {
            int more = room == 0 ? 256 : checked(room * 2);
            memory = (nint)System.Runtime.InteropServices.NativeMemory.Realloc((void*)memory, checked((nuint)more * (nuint)place));
            room = more;
        }

        byte* at = (byte*)memory + ((nint)Count * place);
        new Span<byte>(at, place).Clear();
        Count++;
        return at;
    }

    /// <summary>Gets the place of an event.</summary>
    /// <param name="index">Its number.</param>
    /// <returns>The place, or 0 for a number there is no event for.</returns>
    public nint At(uint index) => index < (uint)Count ? memory + ((nint)index * place) : 0;

    /// <inheritdoc/>
    public void Dispose()
    {
        System.Runtime.InteropServices.NativeMemory.Free((void*)memory);
        memory = 0;
        room = Count = 0;
    }
}

/// <summary>The values that wait for the next block: the last one of each parameter, in the order the parameters came first.</summary>
internal sealed class WaitingValues
{
    private readonly List<(string Key, double Value)> values = [];
    private readonly Dictionary<string, int> places = new(StringComparer.Ordinal);

    /// <summary>Sets a value.</summary>
    /// <param name="key">The parameter.</param>
    /// <param name="value">The value.</param>
    public void Set(string key, double value)
    {
        if (places.TryGetValue(key, out int at))
        {
            values[at] = (key, value);
            return;
        }

        places[key] = values.Count;
        values.Add((key, value));
    }

    /// <summary>Gives every value and forgets them.</summary>
    /// <returns>The values.</returns>
    public (string Key, double Value)[] Take()
    {
        (string Key, double Value)[] all = [.. values];
        values.Clear();
        places.Clear();
        return all;
    }
}
