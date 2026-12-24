using System.IO;
using System.Text.Json;
using Ample.Engine.Tracker;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>What the import and the export of a module say. The corpus spec-tests/tracker-ui/import.json is shared with web/lib/test/tracker-exchange.test.mjs.</summary>
public sealed class TrackerExchangeCorpusTests
{
    private static readonly JsonElement Corpus = Read();

    public static TheoryData<string> Files() => Names("describe");

    public static TheoryData<string> Losses() => Names("losses");

    [Theory]
    [MemberData(nameof(Files))]
    [Trait("Tracker", "S-UI-01")]
    public void The_dialog_says_what_a_module_is(string name)
    {
        JsonElement c = Case("describe", name);
        JsonElement f = c.GetProperty("facts");
        TrackerSummary summary = new(Int(f, "channels"), Int(f, "patterns"), f.GetProperty("subsongs").GetArrayLength(), 1, Int(f, "samples"), 0, 0, 0, 0, 0, 0, 0);
        TrackerFacts facts = new(
            f.GetProperty("title").GetString()!, f.GetProperty("format").GetString()!, f.GetProperty("madeWith").GetString()!, f.GetProperty("certain").GetBoolean(), "it214", summary,
            [.. f.GetProperty("subsongs").EnumerateArray().Select(s => new TrackerSubsong(
                Int(s, "number"), s.GetProperty("name").GetString()!, 1, s.GetProperty("seconds").GetDouble(), s.GetProperty("bpm").GetDouble(), 4, 0))],
            Texts(f, "externalSamples"), Texts(f, "plugins"), Texts(f, "warnings"));
        Assert.Equal(Texts(c, "lines"), TrackerImportWindow.Describe(c.GetProperty("file").GetString()!, facts));
        Assert.Equal(Texts(c, "subsongs"), facts.Subsongs.Select(TrackerImportWindow.Describe));
    }

    [Theory]
    [MemberData(nameof(Losses))]
    [Trait("Tracker", "S-UI-52")]
    public void A_loss_says_what_how_often_and_where(string name)
    {
        JsonElement c = Case("losses", name);
        JsonElement l = c.GetProperty("loss"), p = l.GetProperty("first");
        TrackerPlace first = new(Pattern: Int(p, "pattern"), Row: Int(p, "row"), Channel: Int(p, "channel"), Field: p.GetProperty("field").GetString());
        TrackerLoss loss = new("AMP7070", l.GetProperty("what").GetString()!, Int(l, "count"), first, l.GetProperty("changesSound").GetBoolean());
        Assert.Equal(c.GetProperty("line").GetString(), TrackerExporter.Line(loss));
    }

    [Fact]
    [Trait("Tracker", "S-UI-52")]
    public void The_line_above_the_losses_counts_what_is_heard()
    {
        foreach (JsonElement c in Corpus.GetProperty("counts").EnumerateArray())
        {
            TrackerLoss[] losses = [.. c.GetProperty("losses").EnumerateArray().Select(heard => new TrackerLoss("AMP7070", "x", 1, TrackerPlace.None, heard.GetBoolean()))];
            Assert.Equal(c.GetProperty("text").GetString(), TrackerExporter.Count(new TrackerExportPlan("mod", "x.mod", losses, [], 0, "id")));
        }
    }

    [Fact]
    [Trait("Tracker", "S-UI-04")]
    public void The_facts_of_a_module_are_the_same_on_the_page()
    {
        foreach (JsonElement c in Corpus.GetProperty("facts").EnumerateArray())
        {
            TrackerFacts facts = TrackerFacts.Of(TrackerSongs.Load(c.GetProperty("module").GetString()!).Module, null, [], CancellationToken.None);
            Assert.Equal((Int(c, "channels"), Int(c, "patterns"), Int(c, "samples")), (facts.Summary.Channels, facts.Summary.Patterns, facts.Summary.Samples));
            JsonElement[] wanted = [.. c.GetProperty("subsongs").EnumerateArray()];
            Assert.Equal(wanted.Length, facts.Subsongs.Count);
            foreach ((JsonElement one, TrackerSubsong made) in wanted.Zip(facts.Subsongs))
            {
                Assert.Equal((Int(one, "number"), one.GetProperty("name").GetString(), Int(one, "orders")), (made.Number, made.Name, made.Orders));
                Assert.Equal((Int(one, "beats"), Int(one, "tempoChanges")), (made.Beats, made.TempoChanges));
                Assert.Equal(one.GetProperty("seconds").GetDouble(), made.Seconds, 6);
                Assert.Equal(one.GetProperty("bpm").GetDouble(), made.Bpm, 6);
            }
        }
    }

    private static TheoryData<string> Names(string group) => [.. Corpus.GetProperty(group).EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    private static JsonElement Case(string group, string name) => Corpus.GetProperty(group).EnumerateArray().First(c => c.GetProperty("name").GetString() == name);

    private static int Int(JsonElement from, string name) => from.GetProperty(name).GetInt32();

    private static string[] Texts(JsonElement from, string name) => [.. from.GetProperty(name).EnumerateArray().Select(t => t.GetString()!)];

    private static JsonElement Read()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-ui", "import.json")));
        return document.RootElement.Clone();
    }
}
