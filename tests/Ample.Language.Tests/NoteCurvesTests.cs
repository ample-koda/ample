using System.Text.Json;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The curves inside a note (ID07): the shared table spec-tests/note-curves/cases.json, which web/lib/test/note-curves.test.mjs reads too.</summary>
public sealed class NoteCurvesTests
{
    private static JsonDocument Table()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "note-curves", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/note-curves/cases.json not found");
    }

    [Fact]
    public void The_texts_of_the_table_are_read_as_the_table_says()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("parse").EnumerateArray())
        {
            string text = c.GetProperty("text").GetString()!;
            bool ok = NoteCurves.TryParse(text, c.GetProperty("min").GetInt32(), c.GetProperty("max").GetInt32(), out List<(long Micro, int Value)> points);
            JsonElement expected = c.GetProperty("points");
            Assert.Equal(expected.ValueKind != JsonValueKind.Null, ok);
            if (!ok) continue;
            Assert.Equal([.. expected.EnumerateArray().Select(p => (p[0].GetInt64(), p[1].GetInt32()))], points);
        }
    }

    [Fact]
    public void A_curve_is_a_straight_line_between_points_held_before_the_first_and_after_the_last()
    {
        using JsonDocument doc = Table();
        foreach (JsonElement c in doc.RootElement.GetProperty("at").EnumerateArray())
        {
            Assert.True(NoteCurves.TryParse(c.GetProperty("text").GetString()!, c.GetProperty("min").GetInt32(), c.GetProperty("max").GetInt32(), out List<(long Micro, int Value)> points));
            Assert.Equal(c.GetProperty("value").GetDouble(), NoteCurves.At(points, c.GetProperty("micro").GetInt64()), 9);
        }
    }

    [Fact]
    public void A_compact_note_keeps_its_curves_in_the_order_of_the_lanes_and_refuses_a_bad_one()
    {
        Assert.True(StructuredMidiNotes.TryParse("1:0:1:60:96;ycurve=auto(0:5,1:90);pitchcurve=auto(0:0,0.5:100);gain=-5", 1_000_000, out IReadOnlyList<StructuredMidiNote> notes));
        Assert.Equal(";pitchcurve=auto(0:0,0.5:100);ycurve=auto(0:5,1:90)", notes[0].Curves);
        Assert.Equal(-5, notes[0].Gain);
        foreach (string bad in new[] { "xcurve=auto(0:101)", "xcurve=5", "xcurve=auto(0:1);xcurve=auto(0:2)", "pitchcurve=auto(0:2401)", "timbrecurve=lfo(0:5)" })
            Assert.False(StructuredMidiNotes.TryParse("1:0:1:60:96;" + bad, 1_000_000, out _), bad);
    }

    [Fact]
    public void A_curve_rides_along_through_a_pipeline_step_and_the_semantic_text_writes_it()
    {
        PipeResult result = NotePipeline.Evaluate("c.notes |> transpose(+2)", new NotePipeline.Context
        {
            Tempo = "120",
            Source = name => new NotePipeline.SourceInfo(new PipeValue { Events = NotePipeline.ReadNotes("1:0:1:60:100;xcurve=auto(0:0,1:100)", []), Span = 4_000_000 }, null, null),
        });
        Assert.Equal("1:0:1:62:100;xcurve=auto(0:0,1:100)", result.Notes);
        Assert.True(NoteSemantics.TryRead(result.Notes!, 1_000_000, 0, out List<SemNote> read));
        Assert.Equal(result.Notes, read[0].Text());
    }

    [Fact]
    public void The_point_splitter_is_shared_and_a_scaled_curve_is_written_back()
    {
        Assert.True(AutoPoints.TrySplit("auto(1:0, 2.5:-6dB)", true, out List<(string Position, string Value)> lenient));
        Assert.Equal([("1", "0"), ("2.5", "-6dB")], lenient);
        Assert.True(AutoPoints.TrySplit("auto(1:0, 2:1)", false, out List<(string Position, string Value)> strict));
        Assert.Equal(" 2", strict[1].Position);
        Assert.False(AutoPoints.TrySplit("auto(:1)", true, out _));
        Assert.False(AutoPoints.TrySplit("lfo(1:1)", true, out _));
        Assert.Equal("auto(0:0,1.5:100)", NoteCurves.Scale("auto(0:0,0.5:100)", m => m * 3));
        Assert.Equal(";pan=5;xcurve=auto(0:0,1:100)", NoteCurves.ScaleExt(";pan=5;xcurve=auto(0:0,0.5:100)", m => m * 2));
    }

    [Fact]
    public void Hovering_a_mark_inside_a_notes_string_says_what_it_is()
    {
        string song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nmidi-clip lead at 1 for auto {\n  notes \"1:0:1:60:100;x=20;xcurve=auto(0:20,1:60)\"\n}\n";
        AmpleDocument doc = Parser.Parse(song, Ample.Language.Tests.Corpus.Spec);
        string[] lines = song.Split((char)10);
        int line = Array.FindIndex(lines, l => l.Contains("notes", StringComparison.Ordinal)) + 1;
        int col = lines[line - 1].IndexOf("xcurve", StringComparison.Ordinal) + 3;
        Assert.Contains("`;xcurve`: X curve auto(beats:percent,...)", Queries.HoverAt(doc, Ample.Language.Tests.Corpus.Spec, line, col), StringComparison.Ordinal);
        col = lines[line - 1].IndexOf(";x=", StringComparison.Ordinal) + 2;
        Assert.Contains("`;x`: Expression X 0..100%", Queries.HoverAt(doc, Ample.Language.Tests.Corpus.Spec, line, col), StringComparison.Ordinal);
        col = lines[line - 1].IndexOf("1:0:1", StringComparison.Ordinal) + 2;
        Assert.DoesNotContain("`;", Queries.HoverAt(doc, Ample.Language.Tests.Corpus.Spec, line, col) ?? string.Empty, StringComparison.Ordinal);
    }
}
