using System.Runtime.InteropServices;

namespace Ample.Storage.Takes;

/// <summary>A take whose ids are known (hashed on the render worker) and whose bytes are still in memory, on its way to the writer (plan D step 6).</summary>
/// <param name="Attempt">The attempt the take completes.</param>
/// <param name="PlanId">The plan it was made from.</param>
/// <param name="TakeId">The take id.</param>
/// <param name="Refs">Role and data id of every output.</param>
/// <param name="Buffers">The bytes of every distinct data id.</param>
/// <param name="Meta">The canonical metadata.</param>
/// <param name="Created">When it was rendered (the take's created time, not when the writer got to it).</param>
internal sealed record PreparedTake(Guid Attempt, string PlanId, string TakeId, IReadOnlyList<TakeDataRef> Refs,
    IReadOnlyDictionary<string, ReadOnlyMemory<byte>> Buffers, string Meta, string Created);

/// <summary>
/// The takes of this process that are rendered but not written yet (plan D step 6), with their bytes and their record, so every reader in the process
/// (<see cref="Takebank.OpenData"/>, <see cref="Takebank.GetTake"/>) gets them before they reach the disk. Keyed by the database of the takebank, so
/// every <see cref="Takebank"/> object of one project sees them. One lock, the pending-takes table, held only to add, look up and remove, never over I/O.
/// </summary>
internal static class PendingTakes
{
    private static readonly object Table = new();
    private static readonly Dictionary<string, (ReadOnlyMemory<byte> Bytes, int Holders)> Data = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (TakeRecord Take, int Holders)> Takes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a take and its bytes (two pending takes may share data: the bytes stay until the last one is written).</summary>
    internal static void Add(string bank, PreparedTake take)
    {
        TakeRecord record = new(take.TakeId, take.PlanId, DateTimeOffset.Parse(take.Created, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.RoundtripKind), take.Refs, take.Meta, false, null);
        lock (Table)
        {
            foreach ((string id, ReadOnlyMemory<byte> bytes) in take.Buffers)
            {
                string key = bank + "|" + id;
                Data[key] = Data.TryGetValue(key, out var held) ? (held.Bytes, held.Holders + 1) : (bytes, 1);
            }

            string takeKey = bank + "|" + take.TakeId;
            Takes[takeKey] = Takes.TryGetValue(takeKey, out var heldTake) ? (heldTake.Take, heldTake.Holders + 1) : (record, 1);
        }
    }

    /// <summary>Removes a take once it is written (or dropped): after its rows are in, so a reader always finds it in memory or on disk.</summary>
    internal static void Remove(string bank, PreparedTake take)
    {
        lock (Table)
        {
            foreach (string id in take.Buffers.Keys) Drop(Data, bank + "|" + id);
            Drop(Takes, bank + "|" + take.TakeId);
        }
    }

    /// <summary>Gets the bytes of a pending data id as a read-only stream over them (no copy), or null.</summary>
    internal static Stream? OpenData(string bank, string dataId)
    {
        ReadOnlyMemory<byte> bytes;
        lock (Table)
        {
            if (!Data.TryGetValue(bank + "|" + dataId, out var held)) return null;
            bytes = held.Bytes;
        }

        if (!MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment) || segment.Array is null) return new MemoryStream(bytes.ToArray(), false);
        // publiclyVisible: a reader may take the bytes without a copy, as it does with a decoded take (BuildEngine.ReadAllAsync)
        return new MemoryStream(segment.Array, segment.Offset, segment.Count, writable: false, publiclyVisible: true);
    }

    /// <summary>Gets whether a data id is pending.</summary>
    internal static bool HasData(string bank, string dataId)
    {
        lock (Table) return Data.ContainsKey(bank + "|" + dataId);
    }

    /// <summary>Gets a pending take, or null.</summary>
    internal static TakeRecord? Take(string bank, string takeId)
    {
        lock (Table) return Takes.TryGetValue(bank + "|" + takeId, out var held) ? held.Take : null;
    }

    /// <summary>Gets how many takes of one takebank are pending (for tests and the closing drain).</summary>
    internal static int Count(string bank)
    {
        lock (Table) return Takes.Keys.Count(k => k.StartsWith(bank + "|", StringComparison.OrdinalIgnoreCase));
    }

    private static void Drop<T>(Dictionary<string, (T Value, int Holders)> map, string key)
    {
        if (!map.TryGetValue(key, out var held)) return;
        if (held.Holders <= 1) map.Remove(key);
        else map[key] = (held.Value, held.Holders - 1);
    }
}

