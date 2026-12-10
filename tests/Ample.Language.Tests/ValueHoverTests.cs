using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The hover of a value (owner request 2026-12-08): the shared table that web/lib/test/value-hover.test.mjs reads too, and the hover through a whole song.</summary>
public sealed class ValueHoverTests
{
    private static JsonDocument Read()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Ample.sln"))) dir = Path.GetDirectoryName(dir);
        return JsonDocument.Parse(File.ReadAllText(Path.Combine(dir ?? throw new InvalidOperationException("no Ample.sln"), "spec-tests", "value-hover", "cases.json")));
    }

    [Fact]
    public void Every_case_of_the_shared_table_gives_its_text()
    {
        using JsonDocument doc = Read();
        List<string> wrong = [];
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string line = c.GetProperty("line").GetString()!;
            int index = line.IndexOf(c.GetProperty("on").GetString()!, StringComparison.Ordinal);
            Assert.True(index >= 0, c.GetProperty("name").GetString());
            string? block = c.GetProperty("block").GetString();
            int version = c.TryGetProperty("version", out JsonElement v) ? v.GetInt32() : AmpleVersions.Current;
            Func<string, ValueUnit?>? unitOf = block is null ? null : name =>
                Corpus.Spec.Templates[block].ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p) ? ValueUnit.Of(p) : null;
            string name = c.GetProperty("name").GetString()!;
            string? expected = c.GetProperty("expect").GetString();
            bool hasContext = c.TryGetProperty("context", out JsonElement ctx);
            ValueContext context = hasContext ? ContextOf(ctx, block, unitOf, version) : new ValueContext(block, unitOf, version);
            ValueDetail? d = ValueHover.Details(line, index, context);
            if (d?.Text != expected) wrong.Add($"{name}: expected {expected ?? "null"}, got {d?.Text ?? "null"}");
            if (!hasContext && ValueHover.At(line, index, block, unitOf, version) != expected) wrong.Add($"{name} (one line): differs");
            if (c.TryGetProperty("detail", out JsonElement want) && DetailText(d) != DetailText(want)) wrong.Add($"{name}: details {DetailText(d)}");
        }

        Assert.Empty(wrong);
    }

    // the details as one comparable text: the title, Play and the rows
    private static string DetailText(ValueDetail? d) => d is null ? "null"
        : $"{d.Title} | {(d.Play is { } p ? FormattableString.Invariant($"{p.Kind} {p.Pitch} {p.Velocity} {p.Beats} {p.Lanes}") : "no play")} | "
          + string.Join(" / ", d.Rows.Select(r => r.Label + ": " + r.Value));

    private static string DetailText(JsonElement e)
    {
        JsonElement p = e.GetProperty("play");
        string play = p.ValueKind == JsonValueKind.Null ? "no play"
            : FormattableString.Invariant($"{p.GetProperty("kind").GetString()} {p.GetProperty("pitch").GetInt32()} {p.GetProperty("velocity").GetInt32()} ")
              + FormattableString.Invariant($"{p.GetProperty("beats").GetDouble()} {p.GetProperty("lanes").GetString()}");
        IEnumerable<string> rows = e.GetProperty("rows").EnumerateArray().Select(r => r[0].GetString() + ": " + r[1].GetString());
        return $"{e.GetProperty("title").GetString()} | {play} | " + string.Join(" / ", rows);
    }

    private static ValueContext ContextOf(JsonElement c, string? block, Func<string, ValueUnit?>? unitOf, int version)
    {
        string? Text(string name) => c.TryGetProperty(name, out JsonElement v) ? v.GetString() : null;
        ValueContext context = new(block, unitOf, version)
        {
            BlockName = Text("blockName"),
            Tempo = c.TryGetProperty("tempo", out JsonElement tempo) ? tempo.GetDouble() : null,
            Kit = Text("kit"),
            Pattern = Text("pattern"),
            Instrument = c.TryGetProperty("instrument", out JsonElement i) ? (i.GetProperty("name").GetString()!, i.GetProperty("type").GetString()!) : null,
        };
        if (c.TryGetProperty("beatsPerBar", out JsonElement beats)) context = context with { BeatsPerBar = beats.GetDouble() };
        if (c.TryGetProperty("stepsPerBar", out JsonElement steps)) context = context with { StepsPerBar = steps.GetInt32() };
        return context;
    }

    [Fact]
    public void The_hover_of_a_song_explains_a_bare_number_an_auto_point_and_a_note()
    {
        string song = "project \"p\" {\n  tempo 120\n}\n\nmidi-clip lead {\n  notes 1:0:1:45:100\n}\n\nfade f {\n  start 5\n}\n\nreverb r {\n  mix auto(1:100, 2:0)\n}\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        string[] lines = song.Split('\n');
        string At(int line, string needle) => Queries.HoverAt(doc, Corpus.Spec, line, lines[line - 1].IndexOf(needle, StringComparison.Ordinal) + 2) ?? "(nothing)";
        Assert.Equal("`1:0:1:45:100`: A2 (45) · vel 100 · 1 beat at bar 1, beat 0", At(6, "45"));
        Assert.Equal("`5`: 5 bars (bars or s)", At(10, "5"));
        Assert.Equal("`1:100`: bar 1 → 100 %", At(14, "1:100"));
    }

    [Fact]
    public void The_details_of_a_song_know_the_tempo_the_instrument_the_kit_and_the_voice_lines()
    {
        string song = """
            composition "p" { ample 2  tempo 120  master-seed 3 }

            midi-clip lead at 1 for 4 {
              notes 1:0:1:45:100
            }

            transpose up {
              from lead.notes -> notes
              semitones 12
            }

            piano keys {
              from up.notes -> notes
            }

            drums beat at 1 for 4 {
              kit 808
              pattern kick:x.......x....... hat:x.......
              hat = grid("x.x.x.x.")
            }

            """;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        string[] lines = song.Split('\n');
        ValueDetail At(int line, string needle) =>
            Queries.ValueDetailAt(doc, Corpus.Spec, line, lines[line - 1].IndexOf(needle, StringComparison.Ordinal) + 2) ?? throw new InvalidOperationException(needle);
        ValueDetail note = At(4, "45");
        Assert.Contains(new ValueRow("Plays on", "lead → keys (piano)"), note.Rows);
        Assert.Contains(new ValueRow("Length", "1 beat · 500 ms at 120 bpm"), note.Rows);
        ValueDetail pattern = At(18, "pattern");
        Assert.Contains(new ValueRow("hat", "beats 1, 1.5, 2, 2.5"), pattern.Rows);   // the voice line replaces the written hat
        Assert.Contains(new ValueRow("Kit", "808"), pattern.Rows);
        ValueDetail hat = At(19, "hat");
        Assert.Equal("hat", hat.Title);
        Assert.Equal("lane", hat.Play?.Kind);
        Assert.Contains(new ValueRow("Sound", "808 · hat"), hat.Rows);
    }

    [Theory]
    [InlineData("kit 808 classic", "808 classic")]
    [InlineData("kit 808 modern { version 2 }", "808 modern { version 2 }")]
    public void The_kit_row_shows_the_kit_name_as_written(string kitLine, string expected)
    {
        string song = $$"""
            project "p" {
              tempo 120
            }

            drums beat at 1 for 4 {
              {{kitLine}}
              pattern kick:x.......x.......
            }

            """;
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        string[] lines = song.Split('\n');
        ValueDetail pattern = Queries.ValueDetailAt(doc, Corpus.Spec, 7, lines[6].IndexOf("pattern", StringComparison.Ordinal) + 2)
            ?? throw new InvalidOperationException("pattern");
        Assert.Contains(new ValueRow("Kit", expected), pattern.Rows);
    }

    [Fact]
    public void Signature_help_still_finds_a_named_argument_of_an_operator()
    {
        AmpleDocument doc = Parser.Parse("project \"p\" {\n  tempo 120\n}\n", Corpus.Spec);
        var sig = Queries.SignatureAt(doc, "notes a.notes |> echo(0.75beat, 3, transpose=");
        Assert.NotNull(sig);
        Assert.Contains("transpose", sig.Value.Parameters[sig.Value.Active], StringComparison.Ordinal);
    }
}
