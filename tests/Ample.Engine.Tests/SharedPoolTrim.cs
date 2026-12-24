using System.Buffers;
using System.Collections;
using System.Reflection;

namespace Ample.Core.Tests;

/// <summary>
/// Empties <see cref="ArrayPool{T}.Shared"/> as the runtime's trim does under high memory pressure at a gen2 collection (plan D step 10, piece 3b): the
/// array each thread keeps per size, and the arrays kept per core. Reflection on the private fields of .NET 9's SharedArrayPool, for tests only: when the
/// fields are not found it says so (a test that needs it fails), it never empties nothing silently.
/// </summary>
internal static class SharedPoolTrim
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    /// <summary>Empties the shared pools of the element types the voices rent.</summary>
    public static void EmptyAll()
    {
        Empty<double>();
        Empty<float>();
        Empty<int>();
        Empty<bool>();
    }

    /// <summary>Empties <see cref="ArrayPool{T}.Shared"/>.</summary>
    /// <typeparam name="T">The element type.</typeparam>
    public static void Empty<T>()
    {
        object pool = ArrayPool<T>.Shared;
        Type type = pool.GetType();
        FieldInfo tls = type.GetField("_allTlsBuckets", Private) ?? throw new InvalidOperationException("SharedArrayPool._allTlsBuckets is not there (another .NET?)");
        FieldInfo perCore = type.GetField("_buckets", Private) ?? throw new InvalidOperationException("SharedArrayPool._buckets is not there (another .NET?)");
        foreach (object entry in (IEnumerable)tls.GetValue(pool)!)
        {
            Array buckets = (Array)entry.GetType().GetProperty("Key")!.GetValue(entry)!;
            for (int i = 0; i < buckets.Length; i++)
            {
                object slot = buckets.GetValue(i)!;
                FieldInfo array = slot.GetType().GetField("Array") ?? throw new InvalidOperationException("SharedArrayPoolThreadLocalArray.Array is not there");
                array.SetValue(slot, null);
                buckets.SetValue(slot, i);
            }
        }

        foreach (object? partitions in (Array)perCore.GetValue(pool)!)
        {
            if (partitions is null) continue;
            FieldInfo list = partitions.GetType().GetField("_partitions", Private) ?? throw new InvalidOperationException("SharedArrayPoolPartitions._partitions is not there");
            foreach (object partition in (Array)list.GetValue(partitions)!)
            {
                lock (partition)
                {
                    Array arrays = (Array)partition.GetType().GetField("_arrays", Private)!.GetValue(partition)!;
                    Array.Clear(arrays);
                    partition.GetType().GetField("_count", Private)!.SetValue(partition, 0);
                }
            }
        }
    }
}
