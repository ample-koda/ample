using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One colour for several clips of the tracks, or a colour for each of their sounds.</summary>
public sealed partial class SongDocument
{
    // steps through the list, so that two sounds beside each other do not look alike
    private const int ColourStep = 5;

    /// <summary>Colours the sounds and the patterns of clips; all of it is one step of Undo.</summary>
    /// <param name="clips">The clips. A colour belongs to the sound or the pattern, so its other clips get it too.</param>
    /// <param name="colour">The colour of the sound with this number (from 0, in the order of the tracks), or null for none of its own.</param>
    /// <returns>Whether something changed.</returns>
    internal bool ColourClips(IReadOnlyList<TrackClip> clips, Func<int, ColourChoice?> colour)
    {
        ArgumentNullException.ThrowIfNull(clips);
        ArgumentNullException.ThrowIfNull(colour);
        var sounds = clips.Where(c => c.Curve is null).OrderBy(c => c.Track).ThenBy(c => c.At)
            .Select(c => (Block: c.Pattern is null ? c.Source : c.Block, c.Pattern)).Distinct().Select((s, i) => (s.Block, s.Pattern, Colour: colour(i))).ToList();
        string said = $"Coloured {sounds.Count} sound{(sounds.Count == 1 ? string.Empty : "s")}.";
        List<Func<bool>> parts = [];
        IReadOnlyList<PatternItem> patterns = PatternsNow();
        bool Differs(string block, string pattern, ColourChoice? own) =>
            !string.Equals(
                patterns.FirstOrDefault(i => i.Block == block && i.Pattern == pattern)?.Colour ?? string.Empty,
                own is null ? string.Empty : BlockTints.Hex(own.Colour),
                StringComparison.OrdinalIgnoreCase);
        foreach (var block in sounds.Where(s => s.Pattern is { } own && Differs(s.Block, own, s.Colour)).GroupBy(s => s.Block))
        {
            parts.Add(() => Made(() => EditSequencerClips(
                block.Key,
                s => block.Aggregate(SongEditResult.Of(s), (made, p) => !made.Ok ? made
                    : SequenceEdits.SetPattern(made.Text!, p.Pattern!, color: p.Colour is { } own ? BlockTints.Hex(own.Colour) : string.Empty)),
                null,
                said)));
        }

        var blocks = sounds.Where(s => s.Pattern is null && s.Colour?.Value != TintNow(s.Block)).ToList();
        if (blocks.Count > 0)
        {
            parts.Add(() => Made(() => EditSong(
                (text, context) => blocks.Aggregate(SongEditResult.Of(text), (made, b) => made.Ok ? Tinted(made.Text!, context, b.Block, b.Colour?.Value) : made), said)));
        }

        if (parts.Count == 0) return false;
        bool done = false;
        OnTracks([], () => done = InOneStep(parts));
        if (done) Say(said);
        return done;
    }

    private MenuColourItem ClipsColour(IReadOnlyList<TrackClip> clips) => new(null, true, to =>
        ColourClips(clips, _ => to is { } written && NameColourWindow.Read(written) is { } colour ? new ColourChoice(written, colour, written) : null));

    private void ColourEach(IReadOnlyList<TrackClip> clips) =>
        ColourClips(clips, i => NameColourWindow.BlockColours[i * ColourStep % NameColourWindow.BlockColours.Count]);
}
