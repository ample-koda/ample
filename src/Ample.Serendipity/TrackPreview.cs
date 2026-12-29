using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A song without some of its clips, for listening. The text is never written to the song.</summary>
internal static class TrackPreview
{
    /// <summary>The text of a song without the clips on the muted tracks.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="clips">All its clips.</param>
    /// <param name="muted">The muted tracks.</param>
    /// <param name="sequenceOf">Gives the sequence of a sequencer in a text.</param>
    /// <returns>The text, or why there is none.</returns>
    public static (string? Text, string? Error) Without(
        string text, SongEditContext context, IReadOnlyList<TrackClip> clips, IReadOnlySet<int> muted, Func<string, BlockNode, string?> sequenceOf)
    {
        SongEditResult last = SongEditResult.Of(text);
        HashSet<string> off = [];
        foreach (IGrouping<string, TrackClip> block in clips.GroupBy(c => c.Block, StringComparer.Ordinal))
        {
            List<TrackClip> silent = [.. block.Where(c => muted.Contains(c.Track))];
            if (silent.Count == 0) continue;
            AmpleDocument doc = context.Parse(last.Text!);
            if (silent.Count == block.Count())
            {
                // all of it: the instrument is switched off, or only its notes when it plays other notes too
                string source = silent[0].Source;
                string name = clips.Where(c => c.Source == source).All(c => muted.Contains(c.Track)) ? source : block.Key;
                if (off.Add(name)) last = SongEditResult.From(last.Text!, Edits.AddFlag(doc, name, "disabled"));
            }
            else if (block.First().Pattern is not null)
            {
                if (doc.Blocks.FirstOrDefault(b => b.Name == block.Key) is not { } node || sequenceOf(last.Text!, node) is not { } own) return (null, $"The sequence of {block.Key} cannot be read.");
                SongEditResult made = WithoutClips(own, silent.Select(c => c.Index));
                last = made.Ok ? EmbeddedSequence.Embed(last.Text!, context.Parse, block.Key, made.Text!) : made;
            }
            else if (silent[0].Drum is not null)
            {
                int[] gone = [.. silent.Select(c => c.Index)];
                last = DrumClips.Edit(last.Text!, context, block.Key, silent[0].Room, now => gone.OrderDescending().Aggregate(now, DrumClips.Clear));
            }
            else
            {
                last = WithoutParts(last.Text!, context, block.Key, [.. silent.Select(c => c.Index)], block.Any(c => c.Fine));
            }

            if (!last.Ok) return (null, last.Error);
        }

        return (last.Text, null);
    }

    /// <summary>A sequence without some clips.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <param name="clips">Their places in it.</param>
    /// <returns>The result.</returns>
    public static SongEditResult WithoutClips(string sequence, IEnumerable<int> clips)
    {
        SongEditResult last = SongEditResult.Of(sequence);
        foreach (int index in clips.Distinct().OrderDescending())
        {
            last = SequenceEdits.RemoveClip(last.Text!, index);
            if (!last.Ok) break;
        }

        return last;
    }

    /// <summary>A song without some clips of a block.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="block">The block.</param>
    /// <param name="parts">The clips that go.</param>
    /// <param name="fine">Whether a clip of the block begins or ends inside a bar.</param>
    /// <returns>The result.</returns>
    public static SongEditResult WithoutParts(string text, SongEditContext context, string block, IReadOnlyCollection<int> parts, bool fine)
    {
        if (fine)
        {
            AmpleDocument doc = context.Parse(text);
            return doc.Blocks.FirstOrDefault(b => b.Name == block) is { } node && PlacedClips.Of(doc, node) is { } spots
                ? ClipRepeats.Layout(text, context, block, [.. spots.Clips.Select((c, i) => new ClipWish(i, c.At, c.Length)).Where(w => !parts.Contains(w.Clip))])
                : SongEditResult.Refuse($"{block} changed: try again.");
        }

        SongEditResult last = SongEditResult.Of(text);
        foreach (int part in parts.Distinct().OrderDescending())
        {
            (string? next, string? error) = TimelineEdits.WithoutPart(context.Parse(last.Text!), last.Text!, block, part);
            if (next is null) return SongEditResult.Refuse(error ?? "The clip could not be removed.");
            last = SongEditResult.Of(next);
        }

        return last;
    }
}
