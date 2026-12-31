using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>The edits of project templates (<see cref="TemplateEdits"/>) that their shared cases do not show: what they leave, the way there and back, and the limits.</summary>
public sealed class TemplateEditsTests
{
    private const string Song = "composition \"t\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 5 for 4 {\n  pattern kick:x...x...x...x...\n  swing 10\n}\n\n"
        + "volume swell at 5 for 4 disabled {\n  gain auto(5:-8, 8.5:-3)\n  from beat.audio -> audio\n}\n\n"
        + "mixer mix {\n  from swell.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly SongEditContext Context = new(Corpus.Spec, Parse, () => new ParseOptions());

    [Fact]
    public void No_shared_case_leaves_an_error_that_the_song_did_not_have()
    {
        List<string> wrong = [];
        foreach (SongEditVector v in SongEditVector.All().Where(v => v is { File: "template.json", Expected: not null } && v.Op.GetProperty("type").GetString() == "template.insert"))
        {
            // two masters are what the person asked for with "add"
            if (v.Op.TryGetProperty("master", out var master) && master.GetString() == "add") continue;
            wrong.AddRange(Errors(v.Expected!).Except(Errors(v.Text)).Select(e => $"{v.Name}: {e}"));
        }

        Assert.Empty(wrong);
    }

    [Fact]
    public void What_the_editors_read_from_a_source_is_the_shared_reading()
    {
        using JsonDocument file = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "template-sources", "cases.json")));
        int read = 0;
        foreach (JsonElement c in file.RootElement.GetProperty("cases").EnumerateArray())
        {
            foreach (string end in new[] { "\n", "\r\n" })
            {
                string text = string.Join(end, c.GetProperty("text").EnumerateArray().Select(l => l.GetString()));
                Assert.Equal(
                    [.. c.GetProperty("blocks").EnumerateArray().Select(b => (Str(b, "type"), Str(b, "name"), b.GetProperty("start").GetInt32(), b.GetProperty("end").GetInt32()))],
                    TemplateEdits.Blocks(text));
                Assert.Equal([.. c.GetProperty("values").EnumerateArray().Select(v => (Str(v, "block"), Str(v, "param"), Str(v, "value")))], TemplateEdits.Values(text));
                Assert.Equal([.. c.GetProperty("switches").EnumerateArray().Select(s => (Str(s, "block"), s.GetProperty("on").GetBoolean()))], TemplateEdits.Switches(text));
                Assert.Equal(c.GetProperty("firstBar").GetInt32(), TemplateEdits.FirstBar(text));
                read++;
            }
        }

        Assert.True(read >= 10);
        static string Str(JsonElement of, string name) => of.GetProperty(name).GetString()!;
    }

    [Fact]
    public void The_question_about_the_master_is_asked_when_both_have_one()
    {
        Assert.True(TemplateEdits.HasTwoMasters(Song, "master mine {\n}"));
        Assert.False(TemplateEdits.HasTwoMasters(Song, "volume v {\n}"));
        Assert.False(TemplateEdits.HasTwoMasters("composition \"t\" { ample 3 }\n", "master mine {\n}"));
    }

    [Fact]
    public void Blocks_that_are_saved_and_put_back_at_their_place_are_the_blocks_of_the_song()
    {
        string source = Made(TemplateEdits.Extract(Song, Context, ["swell", "beat"]));
        string made = Made(TemplateEdits.MakeSettings(source, [("beat", "swing", "level")], [("swell", "use")]));
        Assert.Equal(["level", "use"], TemplateEdits.SettingsIn(made));
        TemplateSetting[] settings = [new("level", "Swing", "10"), new("use", "Swell", " disabled", TemplateSetting.OffText)];
        Assert.Equal(source, TemplateEdits.Fill(made, settings));
        const string Empty = "composition \"t\" { ample 3  tempo 120  master-seed 1 }\n";
        string back = Made(TemplateEdits.Insert(Empty, Context, made, settings, null, 5));
        Assert.Equal(Song[..Song.IndexOf("\nmixer mix", StringComparison.Ordinal)], back);
    }

    [Fact]
    public void The_links_that_are_left_out_are_named()
    {
        AmpleDocument doc = Parse(Song);
        Assert.Equal([("swell", "beat"), ("out", "mix")], TemplateEdits.LeftOut(doc, ["out", "swell"]));
        Assert.Empty(TemplateEdits.LeftOut(doc, ["beat", "swell"]));
    }

    [Fact]
    public void A_source_that_would_grow_without_end_is_refused_before_it_is_made()
    {
        string source = string.Concat(Enumerable.Repeat("{{a}}", 50_000));
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["a"] = new string('x', 100_000) };
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Null(TemplateEdits.Fill(source, [], values));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 200_000_000);   // the text itself would be 10 GB
        Assert.False(TemplateEdits.Insert(Song, Context, source, [], values, 1).Ok);
    }

    private static string Made(SongEditResult result)
    {
        Assert.Null(result.Error);
        return result.Text!;
    }

    private static List<string> Errors(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)];

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);
}
