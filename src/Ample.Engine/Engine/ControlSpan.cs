using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The bars over which a whole-song build works out the controls a block reads (<see cref="Ample.Audio.Engine.ControlBinding.Resolve"/>, from bar 1): the song for a
/// block on the song's time, else its own bars. One rule for the segment planner and the live tree, so both make the build's points.
/// </summary>
public static class ControlSpan
{
    /// <summary>The bars the controls of a block are worked out over.</summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="songBars">The bars of the song as the build counts them.</param>
    /// <returns>The bars, counted from bar 1.</returns>
    public static int Bars(BlockNode block, AmpleDocument doc, int songBars)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(doc);
        return BlockTiming.IsArranged(block, doc, []) ? songBars : BlockTiming.Bars(block, doc, [], null);
    }
}
