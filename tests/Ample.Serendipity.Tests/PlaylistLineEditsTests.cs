using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The line and clip edits of the Playlist (L1, PV10): a new line, a line removed, the order, a clip moved to another line, a clip made.</summary>
public sealed class PlaylistLineEditsTests
{
    private static readonly SpecData Spec = SpecRoot.At(FindRoot()).LoadSpecData();

    private const string Song = """
        composition "t" { ample 1  tempo 120  master-seed 7 }

        midi-clip padNotes at 1 for 4, 9 for 4 {
          notes 1:0:4:60:80
        }

        piano pad {
          from padNotes.notes -> notes
        }

        reverb pad-hall {
          from pad.audio -> audio
        }

        midi-clip leadNotes at 5 for 4 {
          notes 1:0:1:72:90
        }

        synth lead {
          from leadNotes.notes -> notes
        }

        bus mix {
          from pad-hall.audio -> audio1
          from lead.audio -> audio2
        }
        """;

    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static PlaylistLayout Lines(string text) => PlaylistModel.Derive(Parse(text), Spec, null, PlaylistViewLines.Read(Parse(text).Lines));

    [Fact]
    public void A_new_line_is_a_source_with_its_notes_in_a_free_input_of_the_bus()
    {
        Assert.Contains("synth", PlaylistLineEdits.SourceTypes(Spec));
        (string? added, string? source, string? error) = PlaylistLineEdits.AddLine(Song, Spec, Parse, "synth", "mix");
        Assert.Null(error);
        Assert.Equal("synth", source);
        PlaylistLine line = Lines(added!).Lines.Single(l => l.Sources.Any(s => s.Block == "synth"));
        Assert.Equal(("mix", 3), (line.Terminal, line.Port));
        Assert.Equal("synth-notes", line.Clips.Single().Block);
        Assert.DoesNotContain(Parse(added!).Blocks, b => b.Name == "synth" && b.Froms.Count != 1);
    }

    [Fact]
    public void Removing_a_line_takes_its_blocks_and_its_link_and_leaves_the_rest()
    {
        PlaylistLine pad = Lines(Song).Lines.Single(l => l.Name == "pad-hall");
        (string? removed, string? error) = PlaylistLineEdits.RemoveLine(Song, Parse, pad, new HashSet<string>());
        Assert.Null(error);
        AmpleDocument doc = Parse(removed!);
        Assert.Equal(["leadNotes", "lead", "mix"], doc.Blocks.Select(b => b.Name));
        Assert.Single(doc.Blocks.Single(b => b.Name == "mix").Froms);
    }

    [Fact]
    public void The_order_of_the_lines_is_kept_in_the_view_block()
    {
        PlaylistLayout layout = Lines(Song);
        Assert.Equal(["pad-hall", "lead"], layout.Lines.Select(l => l.Name));
        (string? moved, string? error) = PlaylistLineEdits.MoveLine(Song, layout.Lines, layout.Lines[1].Id, up: true);
        Assert.Null(error);
        Assert.Contains("  order lead pad-hall", moved);
        Assert.Equal(["lead", "pad-hall"], Lines(moved!).Lines.Select(l => l.Name));
        Assert.NotNull(PlaylistLineEdits.MoveLine(Song, layout.Lines, layout.Lines[0].Id, up: true).Error);
    }

    [Fact]
    public void A_line_goes_into_a_new_group_another_group_and_out_again()
    {
        List<BoardGroup> start = [new("group-1", "Keys", ["a", "b"])];
        IReadOnlyList<BoardGroup> made = PlaylistLineEdits.Regroup(start, ["pad", "pad-hall"], null, "Pads");
        Assert.Equal(["Keys", "Pads"], made.Select(g => g.Title));
        IReadOnlyList<BoardGroup> moved = PlaylistLineEdits.Regroup(made, ["pad", "pad-hall"], "group-1", null);
        Assert.Equal(["a", "b", "pad", "pad-hall"], moved.Single().Members);   // the Pads group lost its blocks and went
        Assert.Equal(["a", "b"], PlaylistLineEdits.Regroup(moved, ["pad", "pad-hall"], null, null).Single().Members);
        Assert.Equal("Pads", PlaylistModel.Derive(Parse(Song), Spec, made).Lines.Single(l => l.Name == "pad-hall").Group);
    }

    [Fact]
    public void A_clip_moves_to_another_line_and_a_new_clip_does_not_overlap()
    {
        (string? moved, string? error) = PlaylistLineEdits.MoveClip(Parse(Song), Song, "padNotes", 1, "leadNotes");
        Assert.Null(error);
        Assert.Contains("midi-clip padNotes at 1 for 4 {", moved);
        Assert.Contains("midi-clip leadNotes at 5 for 4, 9 for 4 {", moved);
        Assert.NotNull(PlaylistLineEdits.MoveClip(Parse(moved!), moved!, "padNotes", 0, "leadNotes").Error);   // its last part stays

        (string? added, string? why) = PlaylistLineEdits.AddClip(Parse(Song), Song, "leadNotes", 1, 2);
        Assert.Null(why);
        Assert.Contains("midi-clip leadNotes at 1 for 2, 5 for 4 {", added);
        Assert.NotNull(PlaylistLineEdits.AddClip(Parse(Song), Song, "leadNotes", 6, 2).Error);
    }
}
