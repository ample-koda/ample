namespace Ample.Serendipity;

/// <summary>A mixer or bus of a song, and how many mixers stand between it and the last one.</summary>
/// <param name="Name">The block.</param>
/// <param name="Depth">0 for the last mixer, 1 for a mixer that goes into it, and so on.</param>
internal sealed record MixerPlaceInTree(string Name, int Depth);

/// <summary>Which mixer goes into which: the last mixer of the song first, and under each mixer the ones that go into it. Pure, without WPF.</summary>
internal sealed class MixerTree
{
    /// <summary>A song without mixers.</summary>
    public static readonly MixerTree None = new([], [], null);

    private readonly Dictionary<string, string> into = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="MixerTree"/> class.</summary>
    /// <param name="names">The mixers and buses, in the order of the song.</param>
    /// <param name="inputs">Every input: its mixer, and the block whose sound it is.</param>
    /// <param name="last">The mixer before the master, or null when the song has none that is alone there.</param>
    public MixerTree(IReadOnlyList<string> names, IEnumerable<(string Mixer, string Source)> inputs, string? last)
    {
        HashSet<string> known = new(names, StringComparer.Ordinal);
        Dictionary<string, List<string>> under = new(StringComparer.Ordinal);
        foreach ((string mixer, string source) in inputs)
        {
            // a mixer that goes into two others stands under the first
            if (source == mixer || source == last || !known.Contains(source) || !known.Contains(mixer) || !into.TryAdd(source, mixer)) continue;
            if (!under.TryGetValue(mixer, out List<string>? list)) under[mixer] = list = [];
            list.Add(source);
        }

        List<MixerPlaceInTree> all = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        void Add(string name, int depth)
        {
            if (!seen.Add(name)) return;
            all.Add(new(name, depth));
            foreach (string next in under.GetValueOrDefault(name, [])) Add(next, depth + 1);
        }

        if (last is not null && known.Contains(last)) Add(last, 0);
        foreach (string name in names.Where(n => !into.ContainsKey(n))) Add(name, 0);
        foreach (string name in names) Add(name, 0);   // mixers that only go into each other
        All = all;
    }

    /// <summary>Gets the mixers, each after the one it goes into.</summary>
    public IReadOnlyList<MixerPlaceInTree> All { get; }

    /// <summary>Gets the mixer a song opens with, or null without any.</summary>
    public string? Main => All.Count > 0 ? All[0].Name : null;

    /// <summary>The mixers from the last one down to the one a mixer goes into, without the mixer itself.</summary>
    /// <param name="name">The mixer.</param>
    /// <returns>Their names; empty for the last mixer.</returns>
    public IReadOnlyList<string> Above(string name)
    {
        List<string> way = [];
        for (string at = name; into.TryGetValue(at, out string? next) && next != name && !way.Contains(next); at = next) way.Insert(0, next);
        return way;
    }
}
