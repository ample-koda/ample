using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The note edits of the assistant keep notes one to a line one to a line, and refuse a body of note { } blocks instead of breaking it.</summary>
public sealed class AiEditNoteLinesTests
{
    private const string Block = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes {\n"
        + "    note A2   at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90\n  }\n  bars 2\n}\n";

    private static SpecData Spec()
    {
        string? dir = global::Ample.Testing.RepoRoot.Folder;

        string spec = Path.Combine(dir ?? throw new InvalidOperationException("AMPLE root not found."), "spec");
        return SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }

    private static JsonArray Edits(string json) => JsonNode.Parse(json)!.AsArray();

    [Fact]
    public void A_note_added_to_notes_one_to_a_line_gets_its_own_line_and_the_others_stay()
    {
        string text = AiEdit.Apply(Block, Edits("""[{"op":"note_add","block":"lead","note":"2:0:1:48:70"}]"""), Spec()).Text;
        Assert.Equal(Block.Replace("vel 90\n  }", "vel 90\n    note C3  at 2:0  len 1  vel 70\n  }", StringComparison.Ordinal), text);
    }

    [Fact]
    public void A_transpose_rewrites_the_note_lines_and_the_block_stays_valid()
    {
        SpecData spec = Spec();
        string text = AiEdit.Apply(Block, Edits("""[{"op":"note_transform","block":"lead","action":"transpose","amount":"12"}]"""), spec).Text;
        Assert.Contains("  notes {\n    note A3  at 1:0  len 1  vel 100\n    note C#5  at 1:2  len 1  vel 90\n  }\n  bars 2", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(text, spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData("""{"op":"note_add","block":"lead","note":"3:0:1:48:70"}""")]
    [InlineData("""{"op":"note_remove","block":"lead","bar":1,"pitch":60}""")]
    [InlineData("""{"op":"note_transform","block":"lead","action":"transpose","amount":"12"}""")]
    public void The_assistant_hears_that_a_clip_hides_bars(string edit)
    {
        const string plain = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes 1:0:1:60:96 2:0:1:62:96\n  bars 1\n}\n";
        (string text, IReadOnlyList<string> said) = Told(plain.Replace("  bars 1", "  offset -1bars\n  bars 1", StringComparison.Ordinal), edit);
        Assert.Contains("  offset -1bars\n", text, StringComparison.Ordinal);
        Assert.Contains(said, s => s.Contains("lead hides the first 1 bar(s)", StringComparison.Ordinal));
        Assert.DoesNotContain(Told(plain, edit).Said, s => s.Contains("hides", StringComparison.Ordinal));
    }

    private static (string Text, IReadOnlyList<string> Said) Told(string song, string edit)
    {
        var made = AiEdit.Apply(song, Edits("[" + edit + "]"), Spec());
        return (made.Text, made.Summary);
    }

    [Fact]
    public void Notes_as_note_blocks_are_refused_not_broken()
    {
        string text = Block.Replace("    note A2   at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90\n",
            "    note {\n      bar 1\n      start 0\n      length 1\n      pitch 45\n      velocity 100\n    }\n", StringComparison.Ordinal);
        AmpleException refused = Assert.Throws<AmpleException>(() => AiEdit.Apply(text, Edits("""[{"op":"note_add","block":"lead","note":"2:0:1:48:70"}]"""), Spec()));
        Assert.Contains("note { } blocks", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A note that goes on over a bar line is one note for the edits of the assistant, and the marks of a note stay.</summary>
    [Theory]
    [InlineData("", "1:3:2:60:100", "\"op\":\"note_transform\",\"action\":\"transpose\",\"amount\":\"2\"", "1:3:2:62:100")]
    [InlineData("", "1:3:1:60:100;tie=5 2:0:1:60:100;tie=5 2:2:1:60:100", "\"op\":\"note_transform\",\"action\":\"transpose\",\"amount\":\"2\",\"bar\":\"1\"",
        "1:3:1:62:100;tie=5 2:0:1:62:100;tie=5 2:2:1:60:100")]
    [InlineData("", "1:0:1:60:100;pan=20;bend=50 1:1:1:60:90;x=3", "\"op\":\"note_transform\",\"action\":\"velocity\",\"amount\":\"-10\"",
        "1:0:1:60:90;pan=20;bend=50 1:1:1:60:80;x=3")]
    [InlineData("", "1:3.1:2:60:100;pan=5", "\"op\":\"note_transform\",\"action\":\"quantize\",\"grid\":\"0.5\"", "1:3:2:60:100;pan=5")]
    [InlineData("", "1:3.1:0.9:60:100;tie=3 2:0:1:60:100;tie=3", "\"op\":\"note_transform\",\"action\":\"quantize\",\"grid\":\"0.5\"", "1:3:1:60:100;tie=3 2:0:0.9:60:100;tie=3")]
    [InlineData("", "1:3.9:2:60:100", "\"op\":\"note_transform\",\"action\":\"quantize\",\"grid\":\"0.5\"", "1:3.5:2:60:100")]
    [InlineData("  meter 3/4", "1:2.2:1:60:100", "\"op\":\"note_transform\",\"action\":\"quantize\",\"grid\":\"1\"", "1:2:1:60:100")]
    [InlineData("  meter 5/4", "1:4.1:0.5:60:100", "\"op\":\"note_transform\",\"action\":\"quantize\",\"grid\":\"1\"", "1:4:0.5:60:100")]
    [InlineData("", "1:3:2:60:100 2:2:1:64:100", "\"op\":\"note_remove\",\"bar\":\"1\"", "2:2:1:64:100")]
    [InlineData("", "1:0:1:60:100;tie=0", "\"op\":\"note_add\",\"note\":\"1:3:2:64:90\"", "1:0:1:60:100;tie=0 1:3:2:64:90")]
    [InlineData("", "1:3:4:60:100;pan=3", "\"op\":\"note_add\",\"note\":\"4:0:1:64:90\"", "1:3:4:60:100;pan=3 4:0:1:64:90")]
    [InlineData("  meter 3/4", "1:0:1:60:100", "\"op\":\"note_add\",\"note\":\"1:2:2:64:90\"", "1:0:1:60:100 1:2:2:64:90")]
    [InlineData("  meter 5/4", "1:0:1:60:100", "\"op\":\"note_add\",\"note\":\"1:4:1:64:90\"", "1:0:1:60:100 1:4:1:64:90")]
    public void A_note_over_a_bar_line_is_one_note_and_keeps_its_marks(string meter, string notes, string edit, string expected)
    {
        SpecData spec = Spec();
        string text = AiEdit.Apply(Song(4, meter, notes), Edits("[{" + edit + ",\"block\":\"lead\"}]"), spec).Text;
        Assert.Equal(Song(4, meter, expected), text);
        Assert.DoesNotContain(Parser.Parse(text, spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    /// <summary>An edit of one clip does not change what a chain makes of the notes it did not touch.</summary>
    [Fact]
    public void A_note_added_behind_the_last_one_leaves_the_notes_of_a_chain_as_they_were()
    {
        SpecData spec = Spec();
        const string chain = "\nmidi-clip other at 1 for 4 {\n  notes lead.notes |> humanize(velocity=20, seed=7)\n}\n";
        string before = Song(4, string.Empty, "1:0:1:60:100 1:3:4:62:100 3:0:1:64:100") + chain;
        string after = AiEdit.Apply(before, Edits("""[{"op":"note_add","block":"lead","note":"4:0:1:67:90"}]"""), spec).Text;
        Assert.Contains("notes 1:0:1:60:100 1:3:4:62:100 3:0:1:64:100 4:0:1:67:90\n", after, StringComparison.Ordinal);
        Assert.StartsWith(Made(before), Made(after), StringComparison.Ordinal);

        string Made(string song) => NoteBake.Made(song, spec, "other", new ParseOptions())!.Value.Text;
    }

    [Fact]
    public void A_long_note_one_to_a_line_keeps_its_line()
    {
        string song = Block.Replace("ample 2", "ample 4", StringComparison.Ordinal).Replace("at 1:2  len 1", "at 1:2  len 5", StringComparison.Ordinal);
        string text = AiEdit.Apply(song, Edits("""[{"op":"note_add","block":"lead","note":"3:0:1:48:70"}]"""), Spec()).Text;
        Assert.Equal(song.Replace("vel 90\n  }", "vel 90\n    note C3  at 3:0  len 1  vel 70\n  }", StringComparison.Ordinal), text);
    }

    [Theory]
    [InlineData("1:3:1:60:100;tie=0 2:0:1:60:100;tie=0", "note_remove", "The note 1:3:1:60:100;tie=0 sounds in bar 2, but it begins in bar 1: use that bar.")]
    [InlineData("1:3:2:60:100", "note_transform\",\"action\":\"transpose\",\"amount\":\"2", "The note 1:3:2:60:100 sounds in bar 2, but it begins in bar 1: use that bar.")]
    [InlineData("1:3:1:60:100", "note_remove", "no note matched those selectors.")]
    public void A_filter_on_the_bar_of_a_tail_says_where_the_note_begins(string notes, string op, string message)
    {
        AmpleException refused = Assert.Throws<AmpleException>(() =>
            AiEdit.Apply(Song(4, string.Empty, notes), Edits("[{\"op\":\"" + op + "\",\"block\":\"lead\",\"bar\":\"2\"}]"), Spec()));
        Assert.EndsWith(message, refused.Message, StringComparison.Ordinal);
    }

    private const string Add = "\"op\":\"note_add\",\"note\":\"2:0:1:64:90\"", Remove = "\"op\":\"note_remove\",\"all\":true,\"pitch\":\"60\"";

    /// <summary>Only the notes change on their line: what stands before and behind them, a header, a brace, a comment or another setting, stays.</summary>
    [Theory]
    [InlineData("midi-clip lead { notes 1:0:1:60:100 }", Add, "midi-clip lead { notes 1:0:1:60:100 2:0:1:64:90 }")]
    [InlineData("midi-clip lead at 1 for 4 { notes 1:0:1:60:100; bars 4 }  # one line", Add, "midi-clip lead at 1 for 4 { notes 1:0:1:60:100 2:0:1:64:90; bars 4 }  # one line")]
    [InlineData("midi-clip lead at 1 for 4 { bars 4; notes 1:3:2:60:100;pan=5 }", Add, "midi-clip lead at 1 for 4 { bars 4; notes 1:3:2:60:100;pan=5 2:0:1:64:90 }")]
    [InlineData("midi-clip lead {\n  notes 1:0:1:60:100   # the first\n}", Add, "midi-clip lead {\n  notes 1:0:1:60:100 2:0:1:64:90   # the first\n}")]
    [InlineData("midi-clip lead {\n  notes \"1:0:1:60:100\"  # the first\n}", Add, "midi-clip lead {\n  notes \"1:0:1:60:100 2:0:1:64:90\"  # the first\n}")]
    [InlineData("midi-clip lead {\n  notes   1:0:1:60:100;  bars 4\n}", Add, "midi-clip lead {\n  notes   1:0:1:60:100 2:0:1:64:90;  bars 4\n}")]
    [InlineData("midi-clip lead {\n  bars 4;\tnotes 1:0:1:60:100\n}", Add, "midi-clip lead {\n  bars 4;\tnotes 1:0:1:60:100 2:0:1:64:90\n}")]
    [InlineData("midi-clip lead {\n  notes 1:0:1:60:100 1:2:1:64:90  # two\n}", Remove, "midi-clip lead {\n  notes 1:2:1:64:90  # two\n}")]
    [InlineData("midi-clip lead { notes 1:0:1:60:100; bars 4 }", Remove, "midi-clip lead { notes \"\"; bars 4 }")]
    [InlineData("midi-clip lead {\n  notes 1:0:1:60:100  # none left\n}", Remove, "midi-clip lead {\n  notes \"\"  # none left\n}")]
    [InlineData("midi-clip lead {\n  notes \"1:0:1:60:100\"\n}", Remove, "midi-clip lead {\n  notes \"\"\n}")]
    [InlineData("midi-clip other { notes 1:0:1:50:100 }\nmidi-clip lead { notes 1:0:1:60:100 }", Add, "midi-clip other { notes 1:0:1:50:100 }\nmidi-clip lead { notes 1:0:1:60:100 2:0:1:64:90 }")]
    public void An_edit_of_notes_changes_nothing_else_on_their_line(string block, string edit, string expected)
    {
        SpecData spec = Spec();
        const string head = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\n", tail = "\nvolume v { gain 1 dB }\n";
        foreach (string end in new[] { "\n", "\r\n" })
        {
            string before = (head + block + tail).Replace("\n", end, StringComparison.Ordinal);
            Assert.DoesNotContain(Parser.Parse(before, spec).Diagnostics, d => d.Severity == Severity.Error);
            string after = AiEdit.Apply(before, Edits("[{\"block\":\"lead\"," + edit + "}]"), spec).Text;
            Assert.Equal((head + expected + tail).Replace("\n", end, StringComparison.Ordinal), after);
            Assert.DoesNotContain(Parser.Parse(after, spec).Diagnostics, d => d.Severity == Severity.Error);
        }
    }

    [Theory]
    [InlineData("    # the second", "a comment stands between these notes: edit them as text.")]
    [InlineData("    /* the second */", "a comment stands between these notes: edit them as text.")]
    [InlineData("    note {\n      bar 1\n      start 3\n      length 1\n      pitch 64\n      velocity 90\n    }", "These notes are written as note { } blocks: edit them as text.")]
    public void Notes_that_cannot_be_edited_say_why(string between, string message)
    {
        string song = Block.Replace("    note C#4", between + "\n    note C#4", StringComparison.Ordinal);
        AmpleException refused = Assert.Throws<AmpleException>(() => AiEdit.Apply(song, Edits("""[{"op":"note_add","block":"lead","note":"2:0:1:48:70"}]"""), Spec()));
        Assert.EndsWith(message, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  notes {\n    note C4  at 1:0  len 1  vel 100\n    note C4  at 1:2  len 1  vel 90\n  }\n  bars 2", "  notes \"\"\n  bars 2")]
    [InlineData("  /* the first */ notes 1:0:1:60:100", "  /* the first */ notes \"\"")]
    [InlineData("  notes 1:0:1:60:100 /* the first */", "  notes \"\" /* the first */")]
    [InlineData("  /* one\n two */ notes 1:0:1:60:100", "  /* one\n two */ notes \"\"")]
    public void The_last_note_that_goes_leaves_empty_notes_in_its_place(string body, string expected)
    {
        SpecData spec = Spec();
        string before = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip lead at 1 for 4 {\n" + body + "\n}\n";
        string after = AiEdit.Apply(before, Edits("[{\"block\":\"lead\"," + Remove + "}]"), spec).Text;
        Assert.Equal(before.Replace(body, expected, StringComparison.Ordinal), after);
        Assert.DoesNotContain(Parser.Parse(after, spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Two_edits_in_one_call_keep_the_setting_behind_the_notes()
    {
        string song = Song(4, string.Empty, "1:0:1:60:100; bars 4  # one line");
        string text = AiEdit.Apply(song, Edits("[{\"block\":\"lead\"," + Add + "},{\"block\":\"lead\"," + Remove + "}]"), Spec()).Text;
        Assert.Equal(Song(4, string.Empty, "2:0:1:64:90; bars 4  # one line"), text);
    }

    [Fact]
    public void A_block_comment_between_notes_on_a_line_is_not_lost()
    {
        AmpleException refused = Assert.Throws<AmpleException>(() =>
            AiEdit.Apply(Song(4, string.Empty, "1:0:1:60:100 /* x */ 1:1:1:62:100"), Edits("[{\"block\":\"lead\"," + Add + "}]"), Spec()));
        Assert.EndsWith("a comment stands between these notes: edit them as text.", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_older_song_refuses_a_note_over_the_bar_line_as_before() =>
        Assert.Contains("one valid note entry", Assert.Throws<AmpleException>(() =>
            AiEdit.Apply(Song(3, string.Empty, "1:0:1:60:100"), Edits("""[{"op":"note_add","block":"lead","note":"1:3:2:64:90"}]"""), Spec())).Message, StringComparison.Ordinal);

    private static string Song(int version, string meter, string notes) =>
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1{meter} }}\n\nmidi-clip lead at 1 for 4 {{\n  notes {notes}\n}}\n";
}
