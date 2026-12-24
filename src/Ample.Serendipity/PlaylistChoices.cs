using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the menus of the Playlist offer for a line. The edits themselves are <see cref="LineEdits"/> and <see cref="ClipEdits"/>.</summary>
public static class PlaylistChoices
{
    /// <summary>Gives the block types that can be put in a chain: an effect that takes sound in and gives sound out.</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>The types, by name.</returns>
    public static IReadOnlyList<string> EffectTypes(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. spec.Templates.Values
            .Where(t => !t.Component && t.Category == "Effects" && PlaylistModel.KindOf(t.Id, t) == PlaylistKind.Chain && t.Id is not ("group" or "variants")
                && t.Inputs.Any(p => p.Type == "audio" && p.Name != "key") && t.Outputs.Any(p => p.Type == "audio"))
            .Select(t => t.Id).Order(StringComparer.Ordinal)];
    }

    /// <summary>Gives the block types a new line can start with: the sources.</summary>
    /// <param name="spec">The templates.</param>
    /// <returns>The types, by name.</returns>
    public static IReadOnlyList<string> SourceTypes(SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        return [.. spec.Templates.Values.Where(t => !t.Component && PlaylistModel.KindOf(t.Id, t) == PlaylistKind.Source).Select(t => t.Id).Order(StringComparer.Ordinal)];
    }

    /// <summary>Gives the buses and mixers a line can play into: every one that is not part of the line itself.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>The names, in the order of the song.</returns>
    public static IReadOnlyList<string> Targets(AmpleDocument doc, PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(line);
        HashSet<string> own = [.. line.Blocks];
        return [.. doc.Blocks.Where(b => b.Type is "bus" or "mixer" && !own.Contains(b.Name)).Select(b => b.Name)];
    }

    /// <summary>Gives the buses, mixers and sends a line can also feed: what it can play into and does not feed yet.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>The names, in the order of the song.</returns>
    public static IReadOnlyList<string> SendTargets(AmpleDocument doc, PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(line);
        HashSet<string> own = [.. line.Blocks];
        return [.. doc.Blocks.Where(b => b.Type is "bus" or "mixer" or "send" && !own.Contains(b.Name) && b.Froms.All(f => f.Block != line.TakeBlock))
            .Select(b => b.Name)];
    }

    /// <summary>Gives the blocks of a line that is removed: its chain, its sources, its notes and its lanes. What another line reads of them stays (<see cref="LineEdits.Remove"/>).</summary>
    /// <param name="line">The line.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> OwnBlocks(PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        IEnumerable<string> sources = line.Sources.SelectMany(s => s.Pre).Concat(line.Sources.Select(s => s.Block).OfType<string>());
        return [.. line.Chain.Concat(sources).Concat(line.NoteSides.SelectMany(n => n.Steps)).Concat(line.Lanes).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Gives the bus at the end of a line: the last bus or mixer of its chain.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="line">The line.</param>
    /// <returns>The bus, or null for a line without one of its own.</returns>
    public static string? Bus(AmpleDocument doc, PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(line);
        return line.Chain.LastOrDefault(name => doc.Blocks.Any(b => b.Name == name && b.Type is "bus" or "mixer"));
    }

    /// <summary>Works out how a clip goes to another line: to its bus with its own sound, else to the block that holds the clips there.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="from">The line of the clip.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="to">The other line.</param>
    /// <returns>The move, or null when it cannot be made.</returns>
    public static ClipMove? Move(AmpleDocument doc, PlaylistLine from, PlaylistClip clip, PlaylistLine to)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(clip);
        ArgumentNullException.ThrowIfNull(to);
        if (from.Id == to.Id) return null;
        string? bus = Bus(doc, to), block = to.Clips.FirstOrDefault()?.Block;
        PlaylistSource[] sources = [.. from.Sources.Where(s => s.Block is not null)];
        bool alone = sources.Length == 1 && sources[0].Block == clip.Source && sources[0].Pre.Count == 0;
        bool single = from.Clips.Count(c => c.Block == clip.Block) < 2;
        if (bus is null ? block is null || block == clip.Block || single : single && !alone) return null;
        return new ClipMove(clip.Block, clip.Index, clip.Source, bus, bus is null ? block : null, alone);
    }

    /// <summary>Gives the input a line plays into.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The bus and its input, or null for a line without one.</returns>
    public static (string Bus, string Input)? Cable(PlaylistLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line is { Terminal: { } bus, Input: { } input } ? (bus, input) : null;
    }
}
