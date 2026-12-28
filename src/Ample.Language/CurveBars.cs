namespace Ample.Language;

/// <summary>
/// Which bar of the song is bar 1 of the curves of a block. A curve counts bars from the start of what the build makes the block on: the song for a mixer, a bus, the master and what
/// follows them, else the first bar of the block or of the block that feeds it (its notes or its sound). The rule of the build (<c>BlockTiming.Origin</c>), for the editors; the web has it as
/// <c>blockOrigin</c> in <c>web/lib/range-take.mjs</c>. spec-tests/nectar/curve-bars.json holds the three to the same answers.
/// </summary>
public static class CurveBars
{
    /// <summary>The bar of the song that is bar 1 of a curve on a block.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>1 for a block on the time of the song.</returns>
    public static int Origin(AmpleDocument document, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(block);
        return OnSongTime(document, block, []) ? 1 : Origin(document, block, []);
    }

    /// <summary>The bars a curve on a block is heard for: the length of a placed block, else the bars of the song.</summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The bars, at least 1.</returns>
    public static int Length(AmpleDocument document, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(block);
        return block.Parts.Count > 0
            ? Math.Max(1, block.Parts.Max(p => p.At + p.Length) - block.Parts.Min(p => p.At))
            : Math.Max(16, document.Blocks.SelectMany(b => b.Parts).Select(p => p.At + p.Length - 1).DefaultIfEmpty(16).Max());
    }

    /// <summary>
    /// How much later than its own time a block is heard, in bars. The Playlist lays the clip of a block that makes its own sound inside a bar with a shift block behind it that says
    /// <c>of clip</c> (<see cref="PlacedClips"/>). The curves of the block count in its own time, so they are heard that much later as well: what draws a curve, reads its value at
    /// a place of the song, or writes the moves of a knob at the places where they were heard, counts this in. 0 for every other block, and in a song whose bars are not all as long
    /// (the Playlist writes no such shift there). The web has it as <c>blockLate</c> in <c>web/lib/range-take.mjs</c>; spec-tests/nectar/curve-bars.json holds both (<c>late</c>).
    /// </summary>
    /// <param name="document">The song.</param>
    /// <param name="block">The block.</param>
    /// <returns>The bars, 0 or more for a clip that begins inside its bar.</returns>
    public static double Late(AmpleDocument document, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(block);
        if (PlacedClips.Shift(document, block.Name) is not { } shift) return 0;
        ClipBars meter = ClipBars.Of(document.Project, 1);
        if (!meter.Same || meter.First <= 0) return 0;
        return PlacedClips.Micros(PlacedClips.Value(shift, "beats") ?? "0") / (double)meter.First;
    }

    private static bool OnSongTime(AmpleDocument document, BlockNode block, HashSet<string> seen)
    {
        for (BlockNode? at = block; at is not null; at = Feeding(document, at, "in", "render_in"))
        {
            if (at.Type is "mixer" or "bus" or "master") return true;
            if (!seen.Add(at.Name) || EffectWindow.Of(at, document.Blocks, AmpleVersions.Of(document.Project)) is not null) return false;
        }

        return false;
    }

    private static int Origin(AmpleDocument document, BlockNode block, HashSet<string> seen)
    {
        for (BlockNode? at = block; at is not null; at = Feeding(document, at, "in", "render_in", "notes"))
        {
            if (at.Type is "mixer" or "bus" or "master" || !seen.Add(at.Name)) return 1;
            if (at.Parts.Count > 0) return at.Parts.Min(p => p.At);
        }

        return 1;
    }

    private static BlockNode? Feeding(AmpleDocument document, BlockNode block, params string[] inputs)
    {
        FromLine? input = block.Froms.FirstOrDefault(f => !f.Disabled && inputs.Contains(f.Input, StringComparer.Ordinal));
        return input is null ? null : document.Blocks.FirstOrDefault(b => b.Name == input.Block);
    }
}
