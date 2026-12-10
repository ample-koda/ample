namespace Ample.Serendipity;

/// <summary>
/// Breakpoints on the lines of a block (BL6, Z122): a Debug build waits when a block whose lines hold a breakpoint starts to render. Block expressions are
/// not helper code, so the evaluator's hook never stops there; the first "running" report of a block is the place instead. A block whose take is in the
/// cache is not rendered and does not stop. Safe to call from several render threads; each block stops at most once per build.
/// </summary>
internal sealed class BlockBreakpoints
{
    private readonly Dictionary<string, int> stopLines = new(StringComparer.Ordinal);
    private readonly HashSet<string> seen = new(StringComparer.Ordinal);
    private readonly object gate = new();

    /// <summary>Initializes a new instance of the <see cref="BlockBreakpoints"/> class.</summary>
    /// <param name="blocks">The blocks of the song as written: name, first line and closing line (-1 when the block is one line).</param>
    /// <param name="lines">The breakpoint lines of the song file.</param>
    public BlockBreakpoints(IEnumerable<(string Name, int Line, int CloseLine)> blocks, IEnumerable<int> lines)
    {
        int[] sorted = [.. lines.Where(l => l > 0).Distinct().Order()];
        foreach ((string name, int first, int close) in blocks)
        {
            int last = close >= first ? close : first;
            int hit = Array.Find(sorted, l => l >= first && l <= last);
            if (hit > 0 && name.Length > 0) stopLines.TryAdd(name, hit);
        }
    }

    /// <summary>Gets the number of blocks that hold a breakpoint.</summary>
    public int Count => stopLines.Count;

    /// <summary>Says where to wait when a block reports its state: the breakpoint line on its first "running" report, else null.</summary>
    /// <param name="block">The block as the engine names it (an instance's inner block is <c>name.inner</c> or <c>name/inner</c>).</param>
    /// <param name="state">The reported state.</param>
    /// <returns>The line to wait at, or null.</returns>
    public int? Starting(string block, string state)
    {
        if (stopLines.Count == 0 || state != "running" || string.IsNullOrEmpty(block)) return null;
        if (LineOf(block) is not { } line) return null;
        lock (gate)
        {
            return seen.Add(block) ? line : null;
        }
    }

    private int? LineOf(string block)
    {
        if (stopLines.TryGetValue(block, out int line)) return line;
        int cut = block.IndexOfAny(['.', '/']);
        return cut > 0 && stopLines.TryGetValue(block[..cut], out line) ? line : null;
    }
}
