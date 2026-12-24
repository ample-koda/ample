using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests.Twins;

/// <summary>The named patterns and sections of a drums block, twin of web/lib/pattern-model.mjs.</summary>
public sealed class PatternsTwin : TwinAdapter
{
    /// <inheritdoc/>
    public override string Topic => "patterns";

    /// <inheritdoc/>
    public override IReadOnlyDictionary<string, Func<JsonObject, JsonNode?>> Functions { get; } = new Dictionary<string, Func<JsonObject, JsonNode?>>
    {
        ["constants"] = _ => new JsonObject { ["main"] = DrumPatternSet.Main, ["builtIn"] = TwinVectors.List(DrumPatternSet.BuiltIn, n => n) },
        ["patterns"] = a => DrumPatternSet.ParsePatterns(a.Text("text")) is var (patterns, problems)
            ? new JsonObject { ["patterns"] = Shown(patterns), ["problems"] = TwinVectors.List(problems, p => p), ["written"] = DrumPatternSet.FormatPatterns(patterns) }
            : null,
        ["song"] = a => DrumPatternSet.ParseSong(a.Text("text")) is var (sections, problems)
            ? new JsonObject { ["entries"] = Shown(sections), ["problems"] = TwinVectors.List(problems, p => p), ["written"] = DrumPatternSet.FormatSong(sections) }
            : null,
        ["ranges"] = a => TwinVectors.List(
            DrumPatternSet.Ranges(Song(a)), r => new JsonObject { ["index"] = r.Index, ["name"] = r.Section.Name, ["bars"] = r.Section.Bars, ["start"] = r.Start }),
        ["nameAtBar"] = a => DrumPatternSet.NameAtBar(Song(a), (long)a.Num("bar")),
        ["uniqueName"] = a => DrumPatternSet.UniqueName(a.Text("base"), a.Words("taken")),
        ["names"] = a => TwinVectors.List(DrumPatternSet.SectionNames(Patterns(a)), n => n),
        ["check"] = a => TwinVectors.List(DrumPatternSet.Check(Patterns(a), Song(a)), p => p),
        ["add"] = a => Made(DrumPatternSet.Add(Patterns(a), a.Word("name"), a.Word("grid"))),
        ["duplicate"] = a => Made(DrumPatternSet.Duplicate(Patterns(a), a.Word("from"), a.Word("grid"))),
        ["rename"] = a => DrumPatternSet.Rename(Patterns(a), Song(a), a.Word("from"), a.Word("to")) is { } made ? Both(made) : null,
        ["delete"] = a => Both(DrumPatternSet.Delete(Patterns(a), Song(a), a.Word("name"))),
        ["setGrid"] = a => Shown(DrumPatternSet.SetGrid(Patterns(a), a.Word("name"), a.Word("grid"))),
        ["addSection"] = a => Shown(a["at"] is null
            ? DrumPatternSet.AddSection(Song(a), a.Word("name"), a.Whole("bars"))
            : DrumPatternSet.AddSection(Song(a), a.Word("name"), a.Whole("bars"), Math.Max(0, a.Whole("at")))),   // -1 is the end in the Studio
        ["removeSection"] = a => Shown(DrumPatternSet.RemoveSection(Song(a), a.Whole("index"))),
        ["moveSection"] = a => Shown(DrumPatternSet.MoveSection(Song(a), a.Whole("from"), a.Whole("to"))),
        ["setBars"] = a => Shown(DrumPatternSet.SetBars(Song(a), a.Whole("index"), a.Whole("bars"))),
    };

    private static List<NamedPattern> Patterns(JsonObject a) => a.Items("patterns", p => new NamedPattern(p.Word("name"), p.Word("grid")));

    private static List<PatternSection> Song(JsonObject a) => a.Items("song", s => new PatternSection(s.Word("name"), s.Whole("bars")));

    private static JsonArray Shown(IReadOnlyList<NamedPattern> patterns) => TwinVectors.List(patterns, p => new JsonObject { ["name"] = p.Name, ["grid"] = p.Grid });

    private static JsonArray Shown(IReadOnlyList<PatternSection> song) => TwinVectors.List(song, s => new JsonObject { ["name"] = s.Name, ["bars"] = s.Bars });

    private static JsonObject Made((IReadOnlyList<NamedPattern> Patterns, string Name) made) => new() { ["patterns"] = Shown(made.Patterns), ["name"] = made.Name };

    private static JsonObject Both((IReadOnlyList<NamedPattern> Patterns, IReadOnlyList<PatternSection> Sections) both) =>
        new() { ["patterns"] = Shown(both.Patterns), ["entries"] = Shown(both.Sections) };
}
