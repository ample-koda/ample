using System.IO;
using Ample.Audio.Engine;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The clipboard of the board: what is kept beside the text, when it counts, and what a copy and a paste say. The rules of the paste itself are in BlockPasteTests.</summary>
public sealed class BlockClipboardTests
{
    private const string Project = @"C:\none\one", SongPath = @"C:\none\one\a.amplet";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, Parse, () => new ParseOptions());

    private static readonly string Song = File.ReadAllText(
        Path.Combine(global::Ample.Testing.RepoRoot.Folder, "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet")).Replace("\r\n", "\n", StringComparison.Ordinal)
        + "\nlayout sq 40 40\nlayout space 300 40\nlayout mix 560 40\nlayout master 820 40\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static BlockClip Copy(string song, params string[] blocks)
    {
        AmpleDocument doc = Parse(song);
        return BlockClipboard.Copy(doc, blocks, b => doc.Layout.TryGetValue(b, out (int X, int Y) at) ? (at.X, at.Y) : null, SongPath, Project);
    }

    private static BlockPastePlan Paste(string text, BlockClip clip, string song) =>
        BlockClipboard.Start(text, Context, clip, song, Project).Work is { } work ? work.Plan(work.Usual).Plan : throw new InvalidOperationException("no paste");

    private static BlockPastePlan Paste(BlockClipboard board, string text, string copied, string song)
    {
        (BlockPasteWork? work, string? error) = board.Start(text, Context, copied, song, Project);
        return work is null ? new(null, error, [], []) : work.Plan(work.Usual).Plan;
    }

    [Fact]
    public void An_effect_that_is_pasted_alone_in_its_song_keeps_its_input_and_waits_for_a_place_to_sound()
    {
        BlockClip clip = Copy(Song, "space");
        Assert.Contains("reverb space {", clip.Text, StringComparison.Ordinal);
        BlockPastePlan plan = Paste(Song, clip, SongPath);
        Assert.Null(plan.Error);
        Assert.Equal([("space", "space-2")], plan.Names);
        AmpleDocument after = Parse(plan.Text!);
        FromLine heard = Assert.Single(after.Blocks.Single(b => b.Name == "space-2").Froms);
        Assert.Equal(("sq", "lane2"), (heard.Block, heard.Output));
        Assert.DoesNotContain(after.Blocks, b => b.Froms.Any(f => f.Block == "space-2"));
        Assert.Equal("Pasted space-2. space-2 is not connected: drag it to where it should sound.", BlockClipboard.Pasted("Pasted", plan));
        Assert.Equal((330, 70), after.Layout["space-2"]);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal([("space", "space-3")], Paste(plan.Text!, clip, SongPath).Names);
    }

    [Fact]
    public void In_another_song_the_copy_brings_what_it_needs_also_after_its_own_song_changed()
    {
        const string From = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n"
            + "synth lead {\n  from riff.notes -> notes\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        const string To = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n";
        BlockClipboard board = new();
        BlockClip clip = Copy(From, "lead");
        board.Keep(clip);
        BlockPastePlan plan = Paste(board, To, clip.Text.Replace("\n", "\r\n", StringComparison.Ordinal), @"C:\none\one\b.amplet");
        Assert.Equal([("riff", "riff"), ("lead", "lead")], plan.Names);

        // the same text from another program has no song beside it: the link goes, and that is said
        BlockPastePlan outside = Paste(new BlockClipboard(), To, clip.Text, @"C:\none\one\b.amplet");
        Assert.Equal([("lead", "lead")], outside.Names);
        Assert.Contains(outside.Notes, n => n is { Kind: "link", Text: "lead: the link from riff is left out." });
        Assert.Null(board.For(clip.Text + "x"));
    }

    [Fact]
    public void Text_without_blocks_is_refused_and_a_project_that_is_gone_is_said()
    {
        Assert.Equal("There are no blocks to paste.", Paste(new BlockClipboard(), Song, "just words", SongPath).Error);
        Assert.Equal("The project of the copy is not there any more.", BlockClipboard.Start(Song, Context, Copy(Song, "space"), SongPath, @"C:\none\two").Error);
    }

    [Fact]
    public void A_copy_says_how_much_belongs_to_it()
    {
        AmpleDocument doc = Parse(Song);
        Assert.Equal("Copied space.", BlockClipboard.Copied(doc, Spec, ["space"]));
        Assert.Equal("Copied sq: 1 effect belongs to it.", BlockClipboard.Copied(doc, Spec, ["sq"]));
        Assert.Equal("Copied 2 blocks.", BlockClipboard.Copied(doc, Spec, ["sq", "space"]));
    }
}
