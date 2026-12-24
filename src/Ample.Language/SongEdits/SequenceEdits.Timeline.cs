namespace Ample.Language;

/// <summary>The playlist of a sequence: its clips, sections, markers and loop. A bar counts from 1; a number that the file cannot hold is refused.</summary>
public static partial class SequenceEdits
{
    private const string NoClip = "There is no such clip.";
    private const string NoSection = "There is no such section.";
    private const string NoMarker = "There is no such marker.";

    private static IEnumerable<KeyValuePair<string, SongEditRule>> TimelineRules =>
    [
        new("seq.clip-add", (text, op, _) => AddClip(text, op.Text("pattern"), op.Whole("at"), op.WholeOrNull("track") ?? 1, op.WholeOrNull("bars"))),
        new("seq.clip-set", (text, op, _) => UpdateClip(
            text, op.Whole("index"), op.WholeOrNull("at"), op.WholeOrNull("track"), op.WholeOrNull("bars"), op.TextOrNull("pattern"))),
        new("seq.clip-remove", (text, op, _) => RemoveClip(text, op.Whole("index"))),
        new("seq.section-add", (text, op, _) => AddSection(text, op.TextOrNull("name"), op.Whole("at"), op.Whole("bars"), op.TextOrNull("color") ?? string.Empty)),
        new("seq.section-set", (text, op, _) => UpdateSection(
            text, op.Whole("index"), op.TextOrNull("name"), op.WholeOrNull("at"), op.WholeOrNull("bars"), op.TextOrNull("color"))),
        new("seq.section-remove", (text, op, _) => RemoveSection(text, op.Whole("index"))),
        new("seq.marker-add", (text, op, _) => AddMarker(text, op.TextOrNull("name"), op.Whole("at"))),
        new("seq.marker-set", (text, op, _) => UpdateMarker(text, op.Whole("index"), op.TextOrNull("name"), op.WholeOrNull("at"))),
        new("seq.marker-remove", (text, op, _) => RemoveMarker(text, op.Whole("index"))),
        new("seq.loop", (text, op, _) => SetLoop(text, op.Flag("on") ? (op.Whole("at"), op.Whole("bars")) : null)),
    ];

    /// <summary>Places a pattern on the playlist (its own length when no length is given).</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="pattern">The pattern.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="track">The track.</param>
    /// <param name="bars">The length, or null for the pattern's.</param>
    /// <returns>The result; the clip is chosen.</returns>
    public static SongEditResult AddClip(string text, string pattern, int at, int track = 1, int? bars = null) => Change(text, seq =>
        Find(seq, pattern) is not { } p ? NoPattern
            : PlaceProblem(at, bars, track) is { } problem ? problem
            : new Changed(seq with { Clips = [.. seq.Clips, new SeqClip(pattern, track, at, bars ?? p.Bars)] }, SongSelection.At("clip", seq.Clips.Count)));

    /// <summary>Moves or resizes a clip of the playlist, or gives it another pattern; what is null stays.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <param name="at">The first bar, or null.</param>
    /// <param name="track">The track, or null.</param>
    /// <param name="bars">The length, or null.</param>
    /// <param name="pattern">The pattern, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult UpdateClip(
        string text, int index, int? at = null, int? track = null, int? bars = null, string? pattern = null) => Change(text, seq =>
    {
        if (pattern is not null && Find(seq, pattern) is null) return NoPattern;
        if (PlaceProblem(at, bars, track) is { } problem) return problem;
        return At(seq.Clips, index, NoClip, clips => seq with { Clips = clips }, c => c with
        {
            Pattern = pattern ?? c.Pattern,
            At = at ?? c.At,
            Track = track ?? c.Track,
            Bars = bars ?? c.Bars,
        });
    });

    /// <summary>Removes a clip of the playlist.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The clip.</param>
    /// <returns>The result; no clip is chosen.</returns>
    public static SongEditResult RemoveClip(string text, int index) =>
        Change(text, seq => At(seq.Clips, index, NoClip, clips => seq with { Clips = clips }, null) with { Selection = SongSelection.None("clip") });

    /// <summary>Adds a section.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="name">The name (white space becomes -, an empty one is Section).</param>
    /// <param name="at">The first bar.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="color">The colour (#rrggbb) or empty.</param>
    /// <returns>The result.</returns>
    public static SongEditResult AddSection(string text, string? name, int at, int bars, string color = "") =>
        Change(text, seq => PlaceProblem(at, bars) is { } problem ? problem
            : !IsColor(color) ? BadColor
            : seq with { Sections = [.. seq.Sections, new SeqSection(TimelineName(name, "Section"), at, bars, color)] });

    /// <summary>Changes a section; what is null stays, an empty colour goes.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The section.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="at">The new first bar, or null.</param>
    /// <param name="bars">The new bars, or null.</param>
    /// <param name="color">The new colour, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult UpdateSection(string text, int index, string? name = null, int? at = null, int? bars = null, string? color = null) => Change(text, seq =>
        PlaceProblem(at, bars) is { } problem ? problem : !IsColor(color) ? BadColor : At(seq.Sections, index, NoSection, sections => seq with { Sections = sections }, s => s with
        {
            Name = name is null ? s.Name : TimelineName(name, s.Name),
            At = at ?? s.At,
            Bars = bars ?? s.Bars,
            Color = color ?? s.Color,
        }));

    /// <summary>Removes a section.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The section.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RemoveSection(string text, int index) =>
        Change(text, seq => At(seq.Sections, index, NoSection, sections => seq with { Sections = sections }, null));

    /// <summary>Adds a marker at a bar.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="name">The name (white space becomes -, an empty one is marker).</param>
    /// <param name="at">The bar.</param>
    /// <returns>The result.</returns>
    public static SongEditResult AddMarker(string text, string? name, int at) =>
        Change(text, seq => PlaceProblem(at) is { } problem ? problem : seq with { Markers = [.. seq.Markers, new SeqMarker(TimelineName(name, "marker"), at)] });

    /// <summary>Changes a marker; what is null stays.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The marker.</param>
    /// <param name="name">The new name, or null.</param>
    /// <param name="at">The new bar, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult UpdateMarker(string text, int index, string? name = null, int? at = null) => Change(text, seq =>
        PlaceProblem(at) is { } problem ? problem : At(seq.Markers, index, NoMarker, markers => seq with { Markers = markers }, m => m with
        {
            Name = name is null ? m.Name : TimelineName(name, m.Name),
            At = at ?? m.At,
        }));

    /// <summary>Removes a marker.</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="index">The marker.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RemoveMarker(string text, int index) =>
        Change(text, seq => At(seq.Markers, index, NoMarker, markers => seq with { Markers = markers }, null));

    /// <summary>Sets the loop of the sequence (the comment above it stays), or takes it away (null).</summary>
    /// <param name="text">The sequence.</param>
    /// <param name="loop">The first bar and the bars, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult SetLoop(string text, (int At, int Bars)? loop) => Change(text, seq => loop is not { } l
        ? seq with { Loop = null }
        : PlaceProblem(l.At, l.Bars) is { } problem ? problem : seq with { Loop = new SeqLoop(l.At, l.Bars) { Notes = seq.Loop?.Notes } });

    /// <summary>A name of a section or marker as the file keeps it: quotes go, white space becomes -, an empty one is the fallback.</summary>
    /// <param name="name">The name as typed.</param>
    /// <param name="fallback">The name when nothing is left.</param>
    /// <returns>The name.</returns>
    public static string TimelineName(string? name, string fallback)
    {
        string joined = string.Join('-', (name ?? string.Empty).Replace("\"", string.Empty, StringComparison.Ordinal).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return joined.Length == 0 ? fallback : joined;
    }

    // a list with one item changed, or taken out (change is null)
    private static Changed At<T>(IReadOnlyList<T> list, int index, string none, Func<IReadOnlyList<T>, SequenceFile> with, Func<T, T>? change) => index < 0 || index >= list.Count
        ? none
        : with(change is null ? [.. list.Where((_, i) => i != index)] : [.. list.Select((x, i) => i == index ? change(x) : x)]);

    // why a clip, a section, a marker or a loop cannot be there; what is null is not asked for. A drag stops at these limits in the editor, a typed number is refused
    internal static string? PlaceProblem(int? at, int? bars = null, int? track = null) =>
        at is < 1 or > MaxBar ? $"The first bar is 1 to {MaxBar}."
        : bars is < 1 or > MaxBar ? $"The length is 1 to {MaxBar} bars."
        : track is < 1 or > MaxTrack ? $"The track is 1 to {MaxTrack}."
        : null;
}
