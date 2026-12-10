using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The master slice: the bars of the song that come out of the master (1-based, both included); <see cref="To"/> null means up to the end of the song.</summary>
/// <param name="From">The first bar.</param>
/// <param name="To">The last bar, or null for the end of the song.</param>
public sealed record SliceRange(int From, int? To);

/// <summary>
/// The master slice of plan task C2 (web arrangement, spec master-slice): read from the last master block of the song (<c>slice_from</c>, <c>slice_to</c>), set from the chosen
/// bars, changed by dragging an edge, cleared; every change is one text change through <see cref="Edits"/>. Pure, so it is tested without a window.
/// </summary>
public static class MasterSlice
{
    /// <summary>Gets the last master block of a song (the one whose slice counts), or null.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The block name, or null.</returns>
    public static string? MasterOf(AmpleDocument doc) => doc?.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped)?.Name;

    /// <summary>Reads the slice of a song, or null when it has none.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>The slice.</returns>
    public static SliceRange? Read(AmpleDocument doc)
    {
        BlockNode? master = doc?.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped);
        if (master is null) return null;
        int from = Number(master, "slice_from"), to = Number(master, "slice_to");
        return from > 0 || to > 0 ? new SliceRange(Math.Max(1, from), to > 0 ? to : null) : null;
    }

    /// <summary>The slice while an edge is dragged to a bar: the left edge never passes the right one, and both stay inside the song.</summary>
    /// <param name="slice">The slice when the drag started.</param>
    /// <param name="leftEdge">Whether the left (first bar) edge is dragged.</param>
    /// <param name="bar">The bar under the mouse (1-based).</param>
    /// <param name="songBars">The number of bars of the song.</param>
    /// <returns>The new first and last bar.</returns>
    public static (int From, int To) Drag(SliceRange slice, bool leftEdge, int bar, int songBars)
    {
        ArgumentNullException.ThrowIfNull(slice);
        int bars = Math.Max(1, songBars);
        int from = Math.Clamp(slice.From, 1, bars), to = Math.Clamp(slice.To ?? bars, from, bars);
        int at = Math.Clamp(bar, 1, bars);
        return leftEdge ? (Math.Min(at, to), to) : (from, Math.Max(at, from));
    }

    /// <summary>The last bar to write after a drag: a slice that ran to the end of the song and still reaches it keeps "to the end" (no <c>slice_to</c>).</summary>
    /// <param name="before">The slice before the drag.</param>
    /// <param name="to">The last bar now.</param>
    /// <param name="songBars">The number of bars of the song.</param>
    /// <returns>The last bar, or null for the end of the song.</returns>
    public static int? StoredTo(SliceRange before, int to, int songBars) => before?.To is null && to >= songBars ? null : to;

    /// <summary>Writes a slice (or clears it with null, null) on the last master block of the song.</summary>
    /// <param name="text">The song text.</param>
    /// <param name="from">The first bar, or null to remove <c>slice_from</c>.</param>
    /// <param name="to">The last bar, or null to remove <c>slice_to</c>.</param>
    /// <param name="parse">Parses a song text (the second parameter is written to the text the first one made).</param>
    /// <returns>The new text, or the reason it cannot be done.</returns>
    public static (string? Text, string? Error) Write(string text, int? from, int? to, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        if (from is < 1 || to is < 1 || (from is { } f && to is { } t && t < f)) return (null, "A slice runs from a bar to the same or a later bar.");
        string current = text ?? string.Empty;
        foreach ((string name, int? value) in new[] { ("slice_from", from), ("slice_to", to) })
        {
            AmpleDocument doc = parse(current);
            if (MasterOf(doc) is not { } master) return (null, "The song has no master block: add one first.");
            BlockNode block = doc.Blocks.Last(b => b.Name == master);
            bool written = block.Parameters.Any(p => p.Name == name);
            if (value is null && !written) continue;
            EditResult result = value is { } v
                ? Edits.SetParameter(doc, master, name, v.ToString(System.Globalization.CultureInfo.InvariantCulture))
                : Edits.RemoveParameter(doc, master, name);
            if (!result.Ok) return (null, result.Error ?? "The slice cannot be written.");
            current = Edits.Apply(current, result.Edits);
        }

        return (current, null);
    }

    private static int Number(BlockNode block, string name)
    {
        string? raw = block.Parameters.LastOrDefault(p => p.Name == name)?.Value?.Trim().Trim('"');
        return int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n > 0 ? n : 0;
    }
}
