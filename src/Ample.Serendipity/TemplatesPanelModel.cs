using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One beat of the built-in catalogue as the card of the Templates panel shows it (the web's <c>beatCard</c> in <c>web/app/templates.js</c>).</summary>
/// <param name="Id">The id.</param>
/// <param name="Name">The name.</param>
/// <param name="Form">The kind ("loop", or "fill 1 bars").</param>
/// <param name="Say">The one-line pattern ("BOOM . . . | . . . .").</param>
/// <param name="Bpm">The range with the centre value ("80-100 (90)").</param>
/// <param name="Energy">The energy, 1 to 5.</param>
/// <param name="Genres">The genres (at most three).</param>
/// <param name="TempoMatch">How it fits the tempo when that is not "in range" (half or double time), else empty.</param>
/// <summary>A suggestion of the Templates panel: what the song lacks, and the kind of beat that brings it (the web's <c>web/lib/template-suggest.mjs</c>).</summary>
/// <param name="Id">The id.</param>
/// <param name="Title">The title of its button.</param>
/// <param name="Why">Why it is suggested.</param>
/// <param name="Kind">The kind of beat to ask the catalogue for.</param>
public sealed record TemplateSuggestion(string Id, string Title, string Why, string Kind);

public sealed record BeatCard(string Id, string Name, string Form, string Say, string Bpm, int Energy, IReadOnlyList<string> Genres, string TempoMatch);

/// <summary>
/// The pure part of the Templates panel (the twin of <c>web/app/templates.js</c>): the cards of a page of <c>BeatsCatalog.Search</c> (the same data and the same search
/// the server's <c>/api/beats</c> gives the web), the genres of the filter, the count line, the project templates that match the search and the blocks a template can be
/// heard from. No WPF here.
/// </summary>
public static class TemplatesPanelModel
{
    /// <summary>The beats of one page (the web's PAGE).</summary>
    public const int Page = 40;

    /// <summary>What the song lacks, read from its blocks (no model): a groove when there are no drums, a bass under chords, harmony over drums alone.</summary>
    /// <param name="doc">The song, or null.</param>
    /// <returns>The suggestions, in the web's order.</returns>
    public static IReadOnlyList<TemplateSuggestion> Suggestions(AmpleDocument? doc)
    {
        if (doc is null) return [];
        HashSet<string> types = new(doc.Blocks.Select(b => b.Type), StringComparer.Ordinal);
        bool chords = doc.Blocks.Any(b => b.Type == "midi-clip" && b.Parameters.LastOrDefault(p => p.Name == "chords")?.Value.Trim().Trim('"').Length > 0);
        List<TemplateSuggestion> found = [];
        if (!types.Contains("drums")) found.Add(new("drums", "Start with a groove", "The song has no drums yet.", "drum-groove"));
        if (chords && !types.Contains("bass")) found.Add(new("bass", "Put a bass under the chords", "There are chords but no bass. These beats come with a bass line.", "groove-set"));
        if (!chords && types.Contains("drums") && types.Count <= 3)
        {
            found.Add(new("harmony", "Add harmony", "There are drums but no chords. These beats come with chords and bass.", "groove-set"));
        }

        return found;
    }

    /// <summary>The cards of a search result.</summary>
    /// <param name="result">The result of <c>BeatsCatalog.Search</c>.</param>
    /// <returns>The cards, in the order of the result.</returns>
    public static IReadOnlyList<BeatCard> Cards(JsonObject? result) =>
        [.. (result?["beats"] as JsonArray ?? []).OfType<JsonObject>().Select(Card).Where(c => c.Id.Length > 0)];

    /// <summary>How many beats match in all (not only the page).</summary>
    /// <param name="result">The result.</param>
    /// <returns>The count.</returns>
    public static int Count(JsonObject? result) => (int)Num(result, "count");

    /// <summary>The genres of the filter, the most used first (the web takes 24 of the overview).</summary>
    /// <param name="overview">The result of <c>BeatsCatalog.Overview</c>.</param>
    /// <param name="max">How many.</param>
    /// <returns>The genres.</returns>
    public static IReadOnlyList<string> Genres(JsonObject? overview, int max = 24) =>
        overview?["genres"] is JsonObject genres ? [.. genres.Select(g => g.Key).Take(Math.Max(0, max))] : [];

    /// <summary>The count line: "160 beats", "1 template".</summary>
    /// <param name="project">Whether the project templates are shown.</param>
    /// <param name="count">The count.</param>
    /// <returns>The text.</returns>
    public static string CountText(bool project, int count) =>
        project ? $"{count} template{(count == 1 ? string.Empty : "s")}" : $"{count} beat{(count == 1 ? string.Empty : "s")}";

    /// <summary>The text of the button that loads the next page, or null when everything is shown.</summary>
    /// <param name="count">The count in all.</param>
    /// <param name="shown">How many are shown.</param>
    /// <returns>The text, or null.</returns>
    public static string? MoreText(int count, int shown) => shown < count ? $"Show more ({count - shown})" : null;

    /// <summary>The project templates whose name, note or tags hold every word of the search (case does not matter).</summary>
    /// <param name="templates">The templates.</param>
    /// <param name="text">The search.</param>
    /// <returns>The ones that match, in their order.</returns>
    public static IReadOnlyList<ProjectTemplate> Matching(IEnumerable<ProjectTemplate> templates, string? text)
    {
        string[] words = (text ?? string.Empty).Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return [.. (templates ?? []).Where(t => words.All(w => $"{t.Name} {t.Say} {string.Join(' ', t.Tags ?? [])}".Contains(w, StringComparison.OrdinalIgnoreCase)))];
    }

    /// <summary>How many blocks the source of a template has.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The count.</returns>
    public static int BlockCount(string? source) => TemplateInsert.BlockRanges(source).Count;

    /// <summary>The blocks a template can be heard from: its master when it has one, else every block (the web's <c>templateEndpoints</c>).</summary>
    /// <param name="source">The source.</param>
    /// <returns>The block names.</returns>
    public static IReadOnlyList<string> Endpoints(string? source)
    {
        IReadOnlyList<(string Type, string Name, int Start, int End)> blocks = TemplateInsert.BlockRanges(source);
        List<string> master = [.. blocks.Where(b => b.Type == "master").Select(b => b.Name)];
        return master.Count > 0 ? master : [.. blocks.Select(b => b.Name)];
    }

    private static BeatCard Card(JsonObject b) => new(
        Str(b, "id"),
        Str(b, "name"),
        Str(b, "form"),
        Str(b, "say"),
        Str(b, "bpm"),
        Math.Clamp((int)Num(b, "energy"), 0, 5),
        [.. (b["genres"] as JsonArray ?? []).OfType<JsonValue>().Select(v => v.TryGetValue(out string? s) ? s : null).OfType<string>()],
        Str(b, "tempoMatch"));

    private static string Str(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue(out string? s) ? s : string.Empty;

    // a value made in code (an int) only reads as its own type, a parsed one as any number type
    private static double Num(JsonObject? o, string key) =>
        o?[key] is not JsonValue v ? 0 : v.TryGetValue(out int i) ? i : v.TryGetValue(out long l) ? l : v.TryGetValue(out double d) ? d : 0;
}
