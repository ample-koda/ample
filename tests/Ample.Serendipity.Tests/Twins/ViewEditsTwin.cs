using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>What a song's view says and the small rules around it (its edits: spec-tests/song-edits/view.json), twin of web/lib/view-lines.mjs and view-sections.mjs.</summary>
public sealed class ViewEditsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "view-edits";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["read"] = a => View(a.Word("text")),
        ["snapLlama"] = a => ViewSizes.SnapLlama(a.Num("scale")),
        ["freshName"] = a => SongSections.FreshName(Sections(a, "list")),
        ["sectionAt"] = a => SongSections.At(Sections(a, "list"), a.Whole("bar")),
    };

    private static List<SongSection> Sections(JsonObject a, string name) => a.Items(name, s => new SongSection(s.Word("name"), s.Whole("at"), s.Whole("length")));

    // the four readers of the Studio must say what the one reader of the view says; the vectors hold its answer
    private static JsonObject View(string text)
    {
        ViewData view = ViewLines.Parse(text);
        string[] lines = text.Split('\n');
        JsonObject json = view.ToJson();
        json.Remove("found");
        json["pins"] = TwinVectors.List(SongPins.Read(text).Order(StringComparer.Ordinal), p => p);
        json["unread"] = TwinVectors.List(view.Unread.Order(StringComparer.Ordinal), u => u);
        json["sizes"] = TwinVectors.Map(view.Sizes.Keys.ToDictionary(k => k, k => ViewSizes.Read(text, k) ?? double.NaN), s => TwinVectors.Of(s));
        PlaylistViewLines list = PlaylistViewLines.Read(lines);
        json["lineNames"] = TwinVectors.Map(list.Names, n => n);
        json["order"] = TwinVectors.List(list.Order, o => o);
        json["sections"] = TwinVectors.List(SongSections.Read(lines).OrderBy(s => s.At), s => new JsonObject { ["name"] = s.Name, ["at"] = s.At, ["length"] = s.Length });
        return json;
    }
}
