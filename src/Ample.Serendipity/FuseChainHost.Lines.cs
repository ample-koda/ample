using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>What a mark on a line of the Playlist does to the sound that plays.</summary>
public enum LineMarksHeard
{
    /// <summary>The song does not play here.</summary>
    NotPlaying,

    /// <summary>The lines are silent or heard from the next buffer on.</summary>
    Heard,

    /// <summary>The bus of a line plays from its take, where no line can be taken out.</summary>
    FromTake,
}

/// <summary>Mute and solo of the Playlist while the song plays live (<see cref="SilentLines"/>): a mark is heard in the next buffer, nothing is built and the song is not changed.</summary>
public sealed partial class FuseChainHost
{
    // the song and the block of the tree that plays or is being made
    private (SongDocument Song, string Block)? marksFor;

    /// <summary>Takes the marks of the Playlist of a song over into the sound that plays.</summary>
    /// <param name="song">The song.</param>
    /// <returns>Whether they are heard.</returns>
    public LineMarksHeard HearLines(SongDocument song)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (SegmentMode) return ReferenceEquals(PlayingSong, song) ? LineMarksHeard.FromTake : LineMarksHeard.NotPlaying;
        if (marksFor is not { } tree || !ReferenceEquals(tree.Song, song) || !WholeSong(song, tree.Block)) return LineMarksHeard.NotPlaying;
        IReadOnlyDictionary<string, SilentSet> silent = song.SilentInputs();
        SilentLines.Shared.Set(song.Path, silent);   // also for a tree that is still being made
        if (plan is not { } playing || !ReferenceEquals(doc, song)) return listening > 0 ? LineMarksHeard.Heard : LineMarksHeard.NotPlaying;
        string[] taken = [.. silent.Keys.Except(LiveSums(playing), StringComparer.Ordinal)];
        if (taken.Length == 0) return LineMarksHeard.Heard;
        if (!hotOnly) return LineMarksHeard.FromTake;
        // Fuse plays the song from its takes: the bus becomes hot, as with a knob that is dragged, and the tree is made again with it live
        hotOrder.AddRange(taken.Except(hotOrder, StringComparer.Ordinal).ToList());
        RelistenForDrag(taken[0]);
        return LineMarksHeard.Heard;
    }

    /// <summary>The mixers and sends that sum live in a tree, in all its branches.</summary>
    /// <param name="plan">The plan of the tree.</param>
    /// <returns>Their names.</returns>
    internal static IEnumerable<string> LiveSums(FusePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        IEnumerable<string> under = (plan.Inputs?.Values ?? []).Concat(plan.Keys?.Values ?? []).SelectMany(LiveSums);
        return plan.Inputs is { Count: > 0 } ? under.Prepend(plan.Source) : under;
    }

    // the marks of a song whose tree is made now; a block that is heard on its own has all its lines
    private void SetLineMarks(SongDocument song, string block)
    {
        marksFor = (song, block);
        SilentLines.Shared.Set(song.Path, WholeSong(song, block) ? song.SilentInputs() : new Dictionary<string, SilentSet>());
    }

    private static bool WholeSong(SongDocument song, string block) => song.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || node.Type == "master";
}
