using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>W-9: an edit of notes alone goes to the live instruments; an edit that changes anything else as well must not be taken as notes only.</summary>
public sealed class FuseClipsOnlyTests
{
    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false, Experimental = ["sections"] });

    private static string Song(int tempo = 120, string notes = "1:0:1:57:100", string placement = "at 1 for 8", string lead = "  wave saw\n") =>
        $"composition \"t\" {{ ample 1  tempo {tempo}  master-seed 7 }}\n\n"
        + $"midi-clip melody at 1 for 8 {{\n  notes {notes}\n}}\n\n"
        + $"synth lead {placement} {{\n{lead}  from melody.notes -> notes\n}}\n\n"
        + "master final {\n  from lead.audio -> audio\n}\n";

    [Fact]
    public void New_notes_alone_are_notes_only()
    {
        Assert.Equal(["melody"], FuseChainHost.ClipsOnly(Parse(Song()), Parse(Song(notes: "1:0:1:57:100 2:0:1:60:100"))));
    }

    [Theory]
    [InlineData("tempo")]
    [InlineData("placement")]
    [InlineData("section")]
    public void New_notes_with_another_change_are_not_notes_only(string other)
    {
        string notes = "1:0:1:57:100 2:0:1:60:100";
        string after = other switch
        {
            "tempo" => Song(tempo: 90, notes: notes),
            "placement" => Song(notes: notes, placement: "at 3 for 6"),
            _ => Song(notes: notes, lead: "  amp { attack 600 ms }\n"),   // a 1.x option next to sections is an error (AMP2106)
        };
        AmpleDocument parsed = Parse(after);
        Assert.True(!parsed.Diagnostics.Any(d => d.Severity == Severity.Error), string.Join(" | ", parsed.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)));
        Assert.Null(FuseChainHost.ClipsOnly(Parse(Song()), parsed));
    }

    // review 5, finding 18: the end of a clip is the parser's, not the next line that is a lone brace
    [Fact]
    public void A_clip_on_one_line_does_not_hide_a_change_in_the_block_after_it()
    {
        string One(string lead, string notes) => "composition \"t\" { ample 1  tempo 120  master-seed 7 }\n\n"
            + $"midi-clip melody at 1 for 8 {{ notes {notes} }}\n\n"
            + $"synth lead at 1 for 8 {{\n{lead}  from melody.notes -> notes\n}}\n\n" + "master final {\n  from lead.audio -> audio\n}\n";
        AmpleDocument before = Parse(One("  wave saw\n", "1:0:1:57:100")), now = Parse(One("  wave saw\n  amp { attack 600 ms }\n", "1:0:1:57:100 2:0:1:60:100"));
        Assert.Null(FuseChainHost.ClipsOnly(before, now));
    }

    [Fact]
    public void A_change_of_the_length_of_a_clip_is_not_notes_only()
    {
        string Clip(string length) => Song().Replace("midi-clip melody at 1 for 8", "midi-clip melody at 1 for " + length, StringComparison.Ordinal);
        Assert.Null(FuseChainHost.ClipsOnly(Parse(Clip("8")), Parse(Clip("4").Replace("1:0:1:57:100", "1:0:1:57:100 2:0:1:60:100", StringComparison.Ordinal))));
    }

    // #3570: before, an edit of the notes of such a clip made the whole tree again
    [Theory]
    [InlineData("{ notes 1:0:1:57:100 2:0:1:60:100 }", true)]
    [InlineData("{\n  notes 1:0:1:57:100 2:0:1:60:100\n}", true)]   // the Studio writes it over several lines at the first edit
    [InlineData("{ notes 1:0:1:57:100 2:0:1:60:100 }   # the tune", true)]
    [InlineData("{ notes 1:0:1:57:100 }", null)]
    [InlineData("{\n  notes 1:0:1:57:100\n}", null)]
    public void New_notes_in_a_clip_on_one_line_are_notes_only(string body, bool? notesOnly)
    {
        string One(string clip) => Song().Replace("{\n  notes 1:0:1:57:100\n}", clip, StringComparison.Ordinal);
        AmpleDocument before = Parse(One("{ notes 1:0:1:57:100 }")), now = Parse(One(body));
        Assert.Equal(before.Blocks.Count, now.Blocks.Count);
        Assert.Equal(notesOnly is null ? null : ["melody"], FuseChainHost.ClipsOnly(before, now));
    }

    [Fact]
    public void A_change_beside_the_notes_of_a_clip_on_one_line_is_not_notes_only()
    {
        string One(string clip, string lead = "  wave saw\n") => Song(lead: lead).Replace("at 1 for 8 {\n  notes 1:0:1:57:100\n}", clip, StringComparison.Ordinal);
        AmpleDocument before = Parse(One("at 1 for 8 { notes 1:0:1:57:100 }"));
        Assert.Null(FuseChainHost.ClipsOnly(before, Parse(One("at 1 for 4 { notes 1:0:1:60:100 }"))));
        Assert.Null(FuseChainHost.ClipsOnly(before, Parse(One("at 1 for 8 { notes 1:0:1:60:100 }", "  amp { attack 600 ms }\n"))));
        Assert.Equal(["melody"], FuseChainHost.ClipsOnly(before, Parse(One("at 1 for 8 { notes 1:0:1:60:100 }"))));
    }
}
