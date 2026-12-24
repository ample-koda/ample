namespace Ample.Language;

/// <summary>
/// The edits of the view block of a song (<c>view { pin ... size ... line ... order ... section ... }</c>, read by <see cref="ViewLines"/>): what the editors remember, never what
/// the song sounds like. The edits of the groups are in ViewEdits.Groups.cs. An edit changes only its own lines: every other line, its place and its comment stay.
/// </summary>
public static partial class ViewEdits
{
    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("view.pin", (text, op, _) => Pin(text, op.Texts("blocks"), op.Flag("on"))),
        new("view.size", (text, op, _) => Size(text, op.Text("key"), op.NumberOrNull("scale"))),
        new("view.line-name", (text, op, _) => LineName(text, op.Text("block"), op.TextOrNull("name"))),
        new("view.line-order", (text, op, _) => LineOrder(text, op.Texts("blocks"))),
        new("view.section-add", (text, op, _) => SectionAdd(text, SectionOf(op))),
        new("view.section-change", (text, op, _) => SectionChange(text, op.Whole("index"), op.TextOrNull("name"), op.WholeOrNull("at"), op.WholeOrNull("length"))),
        new("view.section-remove", (text, op, _) => SectionRemove(text, op.Whole("index"))),
        .. GroupRules,
    ];

    /// <summary>Pins blocks (their place is fixed) or lets them move again.</summary>
    /// <param name="text">The song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="on">True to pin.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Pin(string text, IReadOnlyList<string> blocks, bool on) => ViewBlockLines.Edit(text, lines => SongPins.Set(lines, blocks, on));

    /// <summary>Sets the size of a block or of a llama (<c>llama:block</c>), in steps of 0.05; null or 1 is the usual size, which is not written.</summary>
    /// <param name="text">The song.</param>
    /// <param name="key">The key of the size.</param>
    /// <param name="scale">The size, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Size(string text, string key, double? scale) => scale is { } s && !(double.IsFinite(s) && ViewSizes.Snap(s) > 0)
        ? SongEditResult.Refuse("A size is at least 0.05.")
        : ViewBlockLines.Edit(text, lines => ViewSizes.Set(lines, key, scale));

    /// <summary>Names the line of the Playlist that holds a block (null or empty: its computed name again); a name is one line of at most 60 characters.</summary>
    /// <param name="text">The song.</param>
    /// <param name="block">The block the name is kept on.</param>
    /// <param name="name">The name, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult LineName(string text, string block, string? name) => string.IsNullOrEmpty(block)
        ? SongEditResult.Refuse("A line name needs its block.")
        : ViewBlockLines.Edit(text, lines => PlaylistViewLines.SetName(lines, block, name));

    /// <summary>Sets the order of the lines of the Playlist (a block of each line); an empty list takes it out.</summary>
    /// <param name="text">The song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The result.</returns>
    public static SongEditResult LineOrder(string text, IReadOnlyList<string> blocks) => ViewBlockLines.Edit(text, lines => PlaylistViewLines.SetOrder(lines, blocks));

    /// <summary>Adds a section (a named stretch of bars above the ruler).</summary>
    /// <param name="text">The song.</param>
    /// <param name="section">The section.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SectionAdd(string text, SongSection section) => ViewBlockLines.Edit(text, lines => SongSections.Add(lines, section));

    /// <summary>Changes a section at the place its line has: what is null stays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="index">Its place in the list of sections, as the song writes them.</param>
    /// <param name="name">The name, or null.</param>
    /// <param name="at">The first bar, or null.</param>
    /// <param name="length">The number of bars, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SectionChange(string text, int index, string? name, int? at, int? length) => ViewBlockLines.Edit(
        text,
        lines => SongSections.Change(lines, index, s => new SongSection(name ?? s.Name, at ?? s.At, length ?? s.Length)));

    /// <summary>Removes a section.</summary>
    /// <param name="text">The song.</param>
    /// <param name="index">Its place in the list of sections, as the song writes them.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SectionRemove(string text, int index) => ViewBlockLines.Edit(text, lines => SongSections.Change(lines, index, _ => null));

    private static SongSection SectionOf(SongEditOp op) => new(op.Text("name"), op.Whole("at"), op.Whole("length"));
}
