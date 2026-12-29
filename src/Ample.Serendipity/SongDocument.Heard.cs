using Ample.Language;

namespace Ample.Serendipity;

/// <summary>Where the sound is, for the views that show a pattern: the rack and the Patterns window.</summary>
public sealed partial class SongDocument
{
    /// <summary>Raised when the place of the sound moved, or when nothing plays any more.</summary>
    internal event Action? HeardMoved;

    /// <summary>Raised when another pattern of a block is shown: a pattern that goes round alone follows it.</summary>
    internal event Action<string>? PatternShown;

    /// <summary>Raised when the Patterns window asks to play the pattern it shows, or to stop it.</summary>
    internal event Action<string>? PatternLoopRequested;

    /// <summary>Gets what is heard now, or null.</summary>
    internal HeardPlace? Heard { get; private set; }

    /// <summary>Shows what is heard.</summary>
    /// <param name="place">The place, or null when nothing plays.</param>
    internal void ShowHeard(HeardPlace? place)
    {
        if (Heard is null && place is null) return;
        Heard = place;
        HeardMoved?.Invoke();
    }

    /// <summary>Shows where a block that plays on its own is.</summary>
    /// <param name="block">The block.</param>
    /// <param name="takeSeconds">The length of its sound.</param>
    /// <param name="position">The place in it, in seconds.</param>
    /// <param name="pattern">The pattern that goes round alone, or null.</param>
    internal void ShowSoloHeard(string block, double takeSeconds, double position, string? pattern)
    {
        if (pattern is null)
        {
            ShowHeard(new HeardPlace(SoloBarOf(block, takeSeconds, position), block == PlaylistMixBlock ? null : block, null));
            return;
        }

        ProjectInfo? project = Parsed?.Project;
        int first = Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Parts.Select(p => p.At).DefaultIfEmpty(1).Min() ?? 1;
        ShowHeard(new HeardPlace(SongPlaces.BarsAt(project, SongPlaces.SecondsAt(project, first) + position) - first, block, pattern));
    }

    /// <summary>Where a pattern of a block is now.</summary>
    /// <param name="block">The block.</param>
    /// <param name="pattern">The pattern (<see cref="DrumPatternSet.Main"/> for the pattern line of a drums block).</param>
    /// <param name="bars">Its bars.</param>
    /// <param name="sequence">Reads the sequence of a sequencer.</param>
    /// <returns>The bars since its start, from 0, or null when it is not heard.</returns>
    internal double? PlaceIn(string block, string pattern, int bars, Func<BlockNode, SequenceFile?>? sequence = null)
    {
        if (Heard is not { } now || (now.Block is { } alone && alone != block)) return null;
        if (now.Pattern is { } own) return own == pattern && now.Bar >= 0 ? now.Bar % Math.Max(1, bars) : null;
        return Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? PatternPlace.In(node, sequence?.Invoke(node), pattern, bars, now.Bar) : null;
    }

    /// <summary>Where the notes of an instrument are now.</summary>
    /// <param name="block">The instrument.</param>
    /// <param name="art">The drawing of its notes.</param>
    /// <returns>The bars since the first bar of the drawing, from 0, or null when it is not heard.</returns>
    internal double? PlaceIn(string block, NoteArt art)
    {
        ArgumentNullException.ThrowIfNull(art);
        if (Heard is not { Pattern: null } now || (now.Block is { } alone && alone != block)) return null;
        return Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is { } node ? art.PlaceAt(now.Bar, [.. node.Parts.Select(p => ((double)p.At, (double)p.Length))]) : null;
    }

    /// <summary>The pattern of a drums block that its Patterns window shows.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The pattern, or null when the block is no drums block.</returns>
    internal OpenPattern? PatternInWindow(string block)
    {
        AmpleDocument doc = ModelNow();
        return doc.Blocks.FirstOrDefault(b => b.Name == block) is { Type: "drums" } node ? DrumsOpen(doc, node, StepEditors.ChosenPattern(Path + "\n" + block)) : null;
    }

    /// <summary>Asks to play the pattern the Patterns window shows, round and round, or to stop it.</summary>
    /// <param name="block">The block.</param>
    internal void RequestPatternLoop(string block) => PatternLoopRequested?.Invoke(block);

    /// <summary>Tells that the Patterns window shows another pattern.</summary>
    /// <param name="block">The block.</param>
    internal void TellPatternShown(string block) => PatternShown?.Invoke(block);

    private static OpenPattern DrumsOpen(AmpleDocument doc, BlockNode node, string? chosen)
    {
        (string pattern, string grid) = ChannelRackSong.DrumPattern(node, chosen);
        string? steps = node.Parameters.LastOrDefault(p => p.Name == "steps")?.Value.Trim().Trim('"');
        int bar = StepPatterns.StepsOfBlock(steps, SongPlaces.BeatsOf(doc.Project, node));
        return new OpenPattern(node.Name, pattern, ChannelRackSong.FirstBar(node, pattern, null),
            StepPatterns.GridWidth(grid, bar, AmpleVersions.OfBlock(node, AmpleVersions.Of(doc.Project))) / bar);
    }

    // the bar of the song a block that plays on its own is at
    private double SoloBarOf(string block, double takeSeconds, double position)
    {
        ProjectInfo? line = Parsed?.Project;
        IReadOnlyList<(int At, int Length)>? parts = activityGraph.Nodes.FirstOrDefault(n => n.Id == block)?.Parts;
        return SongPlaces.Changes(line)
            ? BlockActivity.SoloBar(takeSeconds, position, line!, parts)
            : BlockActivity.SoloBar(takeSeconds, position, line?.Tempo is { } t and > 0 ? t : 120, parts, 4);
    }
}
