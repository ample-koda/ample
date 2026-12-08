using Ample.Language;

namespace Ample.Stairway.Performance;

/// <summary>
/// The capture of a set as a new song (plan/native-studio-performance.md 8; owner, 2026-11-26: "empty them, I think; the idea is that you record your
/// performance (into a 'new song')"). The text of the song with the parts of every block that was played (through <see cref="Edits.SetParts"/>, the one
/// rule that writes a placement), and every other placed block made silent; the song it comes from is not changed. A block without a placement plays on
/// every bar in AMPLE, so "emptied" is written as the header flag <c>disabled</c> (the block stays, the song still builds); the blocks that feed a played
/// block or that it feeds keep their parts, else the played sound itself would go silent.
/// </summary>
public static class CaptureEdit
{
    /// <summary>The new song's text, the blocks that were emptied, or null and why (nothing was played, a block is not in the song, a part past bar 256).</summary>
    /// <param name="doc">The parsed song.</param>
    /// <param name="text">Its text (not changed).</param>
    /// <param name="parts">The parts per clip id (a block, or <c>chain:block</c>; a pattern clip is left out).</param>
    /// <returns>The text of the new song and the emptied blocks, or the reason.</returns>
    public static (string? Text, IReadOnlyList<string> Emptied, string? Error) NewSong(
        AmpleDocument doc, string text, IReadOnlyDictionary<string, IReadOnlyList<Part>> parts)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(parts);
        Dictionary<string, List<Part>> byBlock = new(StringComparer.Ordinal);
        foreach ((string clip, IReadOnlyList<Part> list) in parts)
        {
            if (new PerformanceClip(clip, clip).Block is not { } block) continue;
            if (!byBlock.TryGetValue(block, out List<Part>? all)) byBlock[block] = all = [];
            all.AddRange(list);
        }

        if (byBlock.Count == 0) return (null, [], "Nothing was played while the capture ran.");
        List<TextEdit> edits = [];
        foreach ((string block, List<Part> list) in byBlock.OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            // a block that was a clip twice (itself and its chain) gets one list: the parts merged again
            EditResult result = Edits.SetParts(doc, block, Merge(list));
            if (!result.Ok) return (null, [], result.Error);
            edits.AddRange(result.Edits);
        }

        HashSet<string> keep = Connected(doc, byBlock.Keys);
        List<string> emptied = [];
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped && b.Parts.Count > 0 && !keep.Contains(b.Name)))
        {
            EditResult off = Edits.AddFlag(doc, b.Name, "disabled");   // its own header line: never the line of a played block
            if (!off.Ok) return (null, [], off.Error);
            if (off.Edits.Count > 0) emptied.Add(b.Name);
            edits.AddRange(off.Edits);
        }

        return (Edits.Apply(text, edits), emptied, null);
    }

    /// <summary>The played blocks and every block linked to them up or down the song (what feeds them and what they feed), by name.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="played">The played blocks.</param>
    /// <returns>The blocks that keep their parts.</returns>
    public static HashSet<string> Connected(AmpleDocument doc, IEnumerable<string> played)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(played);
        Dictionary<string, List<string>> up = new(StringComparer.Ordinal), down = new(StringComparer.Ordinal);
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped))
        {
            foreach (FromLine f in b.Froms.Where(f => !f.Disabled))
            {
                (up.TryGetValue(b.Name, out List<string>? u) ? u : up[b.Name] = []).Add(f.Block);
                (down.TryGetValue(f.Block, out List<string>? d) ? d : down[f.Block] = []).Add(b.Name);
            }
        }

        HashSet<string> keep = new(StringComparer.Ordinal);
        foreach (Dictionary<string, List<string>> way in new[] { up, down })
        {
            Stack<string> todo = new(played);
            while (todo.Count > 0)
            {
                string at = todo.Pop();
                if (!keep.Add(at) && !played.Contains(at, StringComparer.Ordinal)) continue;
                foreach (string next in way.GetValueOrDefault(at) ?? []) if (!keep.Contains(next)) todo.Push(next);
            }
        }

        return keep;
    }

    /// <summary>
    /// A free name for the new song next to the one it comes from: <c>&lt;song&gt;-performance-N.amplet</c> with the first N that is not taken, as a path
    /// relative to the project (forward slashes). The caller resolves it inside the project (<c>ProjectPath.Resolve</c>) before it writes.
    /// </summary>
    /// <param name="songRelative">The song, relative to the project.</param>
    /// <param name="taken">Whether a relative path is taken.</param>
    /// <returns>The relative path.</returns>
    public static string FreeName(string songRelative, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(songRelative);
        ArgumentNullException.ThrowIfNull(taken);
        string path = songRelative.Replace('\\', '/');
        int slash = path.LastIndexOf('/');
        string folder = slash >= 0 ? path[..(slash + 1)] : string.Empty;
        string stem = path[(slash + 1)..];
        if (stem.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) stem = stem[..^".amplet".Length];
        for (int n = 1; ; n++)
        {
            string candidate = folder + stem + "-performance-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".amplet";
            if (!taken(candidate)) return candidate;
        }
    }

    /// <summary>What the person is told: how many runs, which were moved to a bar line, and how many blocks were emptied.</summary>
    /// <param name="runs">The runs.</param>
    /// <param name="moved">The runs that did not start and end on a bar line.</param>
    /// <returns>The text.</returns>
    public static string Summary(IReadOnlyList<CapturedRun> runs, IReadOnlyList<CapturedRun> moved)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(moved);
        string said = $"{runs.Count} run(s) of {runs.Select(r => r.Clip).Distinct(StringComparer.Ordinal).Count()} clip(s) become the parts of a new song.";
        if (moved.Count == 0) return said;
        string which = string.Join(", ", moved.Select(r => r.Clip).Distinct(StringComparer.Ordinal));
        return $"{said} {moved.Count} of them were launched or stopped inside a bar and move to the nearest bar line ({which}).";
    }

    private static List<Part> Merge(List<Part> parts)
    {
        List<Part> merged = [];
        foreach (Part p in parts.OrderBy(x => x.At).ThenBy(x => x.Length))
        {
            if (merged.Count > 0 && p.At < merged[^1].At + merged[^1].Length)
            {
                Part m = merged[^1];
                merged[^1] = m with { Length = Math.Max(m.At + m.Length, p.At + p.Length) - m.At };
            }
            else
            {
                merged.Add(p);
            }
        }

        return merged;
    }
}
