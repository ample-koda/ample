using System.Globalization;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The controls the blocks on the way of a live note read (<c>cutoff 600 + 3000 * env.level</c>), worked out once as the build does; a block then has the value of one
/// place in the song. A control that cannot be worked out leaves the parameter at its default.
/// </summary>
internal sealed class LiveControls
{
    private readonly Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>>> points = new(StringComparer.Ordinal);

    /// <summary>Gets the controls of a song without any.</summary>
    public static LiveControls None { get; } = new();

    /// <summary>Works out the controls of the blocks on the way.</summary>
    /// <param name="project">The project.</param>
    /// <param name="path">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="doc">The whole song.</param>
    /// <param name="way">The part a live note goes through.</param>
    /// <returns>The controls.</returns>
    public static async Task<LiveControls> OfAsync(IFuseProject project, string path, string text, AmpleDocument doc, AmpleDocument way)
    {
        // read in the song itself: the way has no links to the controls
        BlockNode[] reading = [.. way.Blocks.Select(b => doc.Blocks.FirstOrDefault(w => w.Name == b.Name)).OfType<BlockNode>()
            .Where(b => ControlLines.Of(b, project.Spec).Count > 0)];
        if (reading.Length == 0) return None;
        LiveControls found = new();
        foreach (BlockNode written in reading)
        {
            if (await FuseChainHost.SteeredAsync(project, path, text, doc, written).ConfigureAwait(false) is { } steered) found.points[written.Name] = steered.Points;
        }

        return found;
    }

    /// <summary>Whether a control steers a block.</summary>
    /// <param name="block">The name of the block.</param>
    /// <returns>True when one does.</returns>
    public bool Steers(string block) => points.ContainsKey(block);

    /// <summary>A song with the controls of its blocks at their value in one place.</summary>
    /// <param name="song">The song.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The song.</returns>
    public AmpleDocument At(AmpleDocument song, long frame) =>
        song.Blocks.All(b => b.ControlRefs.Count == 0 && !points.ContainsKey(b.Name)) ? song : song.WithBlocksOf([.. song.Blocks.Select(b => At(b, frame))]);

    /// <summary>A block with its controls at their value in one place.</summary>
    /// <param name="block">The block.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>The block, or a copy that reads no control.</returns>
    public BlockNode At(BlockNode block, long frame)
    {
        points.TryGetValue(block.Name, out IReadOnlyDictionary<string, IReadOnlyList<(long Sample, int Value)>>? of);
        if (block.ControlRefs.Count == 0 && of is null) return block;
        HashSet<string> bound = new(block.ControlRefs.Select(r => r.Parameter), StringComparer.Ordinal);
        if (of is not null) bound.UnionWith(of.Keys.Select(k => k[ControlBinding.Prefix.Length..]));
        BlockNode copy = block.CopyHeader();
        copy.Froms.AddRange(block.Froms);
        copy.Parameters.AddRange(block.Parameters.Where(p => !bound.Contains(p.Name)));
        foreach (string name in bound)
        {
            if (of is null || !of.TryGetValue(ControlBinding.Prefix + name, out IReadOnlyList<(long Sample, int Value)>? curve) || curve.Count == 0) continue;
            copy.Parameters.Add(new Parameter(name, ValueAt(curve, frame).ToString(CultureInfo.InvariantCulture), block.Line));
        }

        return copy;
    }

    // the last point at or before the frame (there is one every millisecond)
    private static int ValueAt(IReadOnlyList<(long Sample, int Value)> curve, long frame)
    {
        int low = 0, high = curve.Count - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (curve[middle].Sample <= frame) low = middle;
            else high = middle - 1;
        }

        return curve[low].Value;
    }
}
