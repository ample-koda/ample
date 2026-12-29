namespace Ample.Language;

/// <summary>
/// The edits of the view block of a song (<c>view { pin ... size ... line ... order ... section ... marker ... }</c>, read by <see cref="ViewLines"/>): what the editors remember, never what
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
        new("view.voice-color", (text, op, _) => VoiceColour(text, op.Text("block"), op.Text("voice"), op.TextOrNull("color"))),
        new("view.track-name", (text, op, _) => TrackName(text, op.Whole("track"), op.TextOrNull("name"))),
        new("view.clip-track", (text, op, _) => ClipTrack(text, op.WholeOrNull("track"), op.Text("block"), op.NumberOrNull("at"))),
        new("view.section-add", (text, op, _) => SectionAdd(text, SectionOf(op))),
        new("view.section-change", (text, op, _) => SectionChange(text, op.Whole("index"), op.TextOrNull("name"), op.WholeOrNull("at"), op.WholeOrNull("length"))),
        new("view.section-remove", (text, op, _) => SectionRemove(text, op.Whole("index"))),
        new("view.marker-add", (text, op, _) => MarkerAdd(text, new SongMarker(op.Text("name"), op.Whole("at")))),
        new("view.marker-change", (text, op, _) => MarkerChange(text, op.Whole("index"), op.TextOrNull("name"), op.WholeOrNull("at"))),
        new("view.marker-remove", (text, op, _) => MarkerRemove(text, op.Whole("index"))),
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

    /// <summary>Gives a voice of a drums block a colour of its own (null: that of its block).</summary>
    /// <param name="text">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="voice">The voice.</param>
    /// <param name="colour">The name of the colour, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult VoiceColour(string text, string block, string voice, string? colour) => string.IsNullOrEmpty(block) || string.IsNullOrEmpty(voice)
        ? SongEditResult.Refuse("A colour needs a block and a voice.")
        : ViewBlockLines.Edit(text, lines => ViewTracks.SetVoiceColour(lines, block, voice, colour));

    /// <summary>Names a free track of the Playlist (null or empty: only its number).</summary>
    /// <param name="text">The song.</param>
    /// <param name="track">The track, from 1.</param>
    /// <param name="name">The name, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult TrackName(string text, int track, string? name) => ViewBlockLines.Edit(text, lines => ViewTracks.SetTrackName(lines, track, name));

    /// <summary>Lays a clip on a free track, or, without a bar, every clip of a block that has no line of its own; it sounds the same on every track.</summary>
    /// <param name="text">The song.</param>
    /// <param name="track">The track, or null to take the line away.</param>
    /// <param name="block">The block.</param>
    /// <param name="at">The bar the clip starts at, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ClipTrack(string text, int? track, string block, double? at) => string.IsNullOrEmpty(block)
        ? SongEditResult.Refuse("A clip needs its block.")
        : ViewBlockLines.Edit(text, lines => ViewTracks.Put(lines, track, block, at));

    /// <summary>Lays every clip on its track at once; what is not named has no line any more.</summary>
    /// <param name="text">The song.</param>
    /// <param name="clips">The clips with their tracks.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ClipTracks(string text, IReadOnlyList<ViewPlace> clips)
    {
        ArgumentNullException.ThrowIfNull(clips);
        return ViewBlockLines.Edit(text, lines => ViewTracks.SetPlaces(lines, clips));
    }

    /// <summary>Names every free track at once; a track that is not named has only its number.</summary>
    /// <param name="text">The song.</param>
    /// <param name="names">The names, by track.</param>
    /// <returns>The result.</returns>
    public static SongEditResult TrackNames(string text, IReadOnlyDictionary<int, string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return ViewBlockLines.Edit(text, lines => ViewTracks.SetTrackNames(lines, names));
    }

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

    /// <summary>Adds a marker (a named bar on the ruler).</summary>
    /// <param name="text">The song.</param>
    /// <param name="marker">The marker.</param>
    /// <returns>The result.</returns>
    public static SongEditResult MarkerAdd(string text, SongMarker marker) => ViewBlockLines.Edit(text, lines => SongMarkers.Add(lines, marker));

    /// <summary>Changes a marker at the place its line has: what is null stays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="index">Its place in the list of markers, as the song writes them.</param>
    /// <param name="name">The name, or null.</param>
    /// <param name="at">The bar, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult MarkerChange(string text, int index, string? name, int? at) =>
        ViewBlockLines.Edit(text, lines => SongMarkers.Change(lines, index, m => new SongMarker(name ?? m.Name, at ?? m.At)));

    /// <summary>Removes a marker.</summary>
    /// <param name="text">The song.</param>
    /// <param name="index">Its place in the list of markers, as the song writes them.</param>
    /// <returns>The result.</returns>
    public static SongEditResult MarkerRemove(string text, int index) => ViewBlockLines.Edit(text, lines => SongMarkers.Change(lines, index, _ => null));

    private static SongSection SectionOf(SongEditOp op) => new(op.Text("name"), op.Whole("at"), op.Whole("length"));
}
