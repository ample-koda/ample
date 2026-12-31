using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What a mute or solo preview of the Playlist plays: one block on its own, or the mix of a text that is never written to the song.</summary>
/// <param name="Block">The block that is built and played.</param>
/// <param name="Text">The text it is built from (the song's own text for a single solo; for a mix the song with the routes of the silent lines switched off).</param>
/// <param name="Description">What the status bar says.</param>
public sealed record PlaylistPlay(string Block, string Text, string Description);

/// <summary>
/// Mute and solo of the Playlist are a preview only (plan/playlist-view section 11.2): they never change the song text, a plan, a take or the build of the song. One soloed line
/// plays the sound of its last chain block on its own (the block player); any other mute or solo builds the mix block of a copy of the text in which the route of every line
/// that is not heard into its bus is switched off (<c>from ... -&gt; audioN disabled</c>, the connection switch of the language), so the bus and master processing is exact.
/// This is what Hear plays. While the song itself plays live, the same marks are heard in it at once and nothing is built (<see cref="Playback.SilentLines"/>).
/// </summary>
public static class PlaylistPreview
{
    /// <summary>Gives the lines that are heard: the soloed ones when any line is soloed, else every line that is not muted.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="muted">The ids of the muted lines.</param>
    /// <param name="solo">The ids of the soloed lines.</param>
    /// <returns>The lines that are heard.</returns>
    public static IReadOnlyList<PlaylistLine> Heard(IReadOnlyList<PlaylistLine> lines, IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(muted);
        ArgumentNullException.ThrowIfNull(solo);
        return solo.Count > 0 ? [.. lines.Where(l => solo.Contains(l.Id))] : [.. lines.Where(l => !muted.Contains(l.Id))];
    }

    /// <summary>Gives what to play for the preview, or why nothing can be played.</summary>
    /// <param name="doc">The song as parsed from <paramref name="text"/>.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="text">The song text.</param>
    /// <param name="layout">Its lines.</param>
    /// <param name="muted">The ids of the muted lines.</param>
    /// <param name="solo">The ids of the soloed lines.</param>
    /// <returns>The play, or the reason.</returns>
    public static (PlaylistPlay? Play, string? Error) Plan(
        AmpleDocument doc, SpecData spec, string text, PlaylistLayout layout, IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(layout);
        // it is only played, so it need not go back; with the block types, so that a line the song refuses (AMP1100) is not played as a guess
        if (doc.Again is { } read && SpreadText.Of(text, spec) is { } spread) (doc, text) = (read(spread.Text), spread.Text);
        IReadOnlyList<PlaylistLine> heard = Heard(layout.Lines, muted, solo);
        if (heard.Count == 0) return (null, "Every line is muted: nothing to hear.");
        if (heard.Count == 1 && (solo.Count > 0 || layout.MixBlock is null) && heard[0].TakeBlock is { } alone)
        {
            return (new PlaylistPlay(alone, text, $"Preview: {heard[0].Name} on its own (the song is not changed)."), null);
        }

        if (layout.MixBlock is not { } mix) return (null, "This song has no bus, so its lines cannot be mixed in a preview: solo one line instead.");
        HashSet<string> heardIds = [.. heard.Select(l => l.Id)];
        List<TextEdit> edits = [];
        foreach (PlaylistLine line in layout.Lines.Where(l => !heardIds.Contains(l.Id)))
        {
            if (line.Terminal is not { } terminal || line.Input is not { } input) continue;
            EditResult off = Edits.SetConnectionDisabled(doc, terminal, input, true);
            if (!off.Ok) return (null, $"The line {line.Name} could not be left out of the preview: {off.Error}");
            edits.AddRange(off.Edits);
        }

        string preview = edits.Count == 0 ? text : Edits.Apply(text, edits);
        int silent = layout.Lines.Count - heard.Count;
        return (new PlaylistPlay(mix, preview, $"Preview of the mix without {silent} line(s) (the song is not changed)."), null);
    }

    /// <summary>Gives the song bar (1-based, with a fraction) at a time of the preview, which starts at bar 1.</summary>
    /// <param name="seconds">The time.</param>
    /// <param name="tempo">Beats a minute.</param>
    /// <param name="beatsPerBar">Beats a bar.</param>
    /// <returns>The bar.</returns>
    public static double BarAt(double seconds, double tempo, double beatsPerBar) => 1 + (seconds * tempo / 60 / Math.Max(1, beatsPerBar));
}
