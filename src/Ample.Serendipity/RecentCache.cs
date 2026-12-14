namespace Ample.Serendipity;

/// <summary>The values asked for last, by key; the one that was not looked at for the longest makes room. Not thread safe: the owner locks.</summary>
/// <typeparam name="T">The value.</typeparam>
internal sealed class RecentCache<T>(int capacity)
{
    private readonly List<(string Key, T Value)> entries = [];   // newest last; a handful, so a list is enough

    public bool TryGet(string key, out T value)
    {
        int at = entries.FindIndex(e => string.Equals(e.Key, key, StringComparison.Ordinal));
        if (at < 0)
        {
            value = default!;
            return false;
        }

        value = entries[at].Value;
        Set(key, value);
        return true;
    }

    public int Count => entries.Count;

    public void Clear() => entries.Clear();

    public void Set(string key, T value)
    {
        entries.RemoveAll(e => string.Equals(e.Key, key, StringComparison.Ordinal));
        entries.Add((key, value));
        if (entries.Count > capacity) entries.RemoveAt(0);
    }
}
