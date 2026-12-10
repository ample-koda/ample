using System.IO;
using Ample.Docs;

namespace Ample.Serendipity.Tests;

/// <summary>The play lights model: the same cases as web/lib/test/block-activity.test.mjs, so both Studios light the same blocks.</summary>
public sealed class BlockActivityTests
{
    private static ActivityNode Node(string id, string type, params (int At, int Length)[] parts) => new(id, type, parts);

    private static ActivityLink Link(string from, string to, string type = "audio", bool disabled = false) => new(from, "out", to, "in", type, disabled);

    private static readonly ActivityGraph Song = new(
        [
            Node("beat", "midi-clip", (1, 8)), Node("kit", "drums", (1, 8)), Node("verb", "reverb"), Node("keys", "piano", (5, 4)),
            Node("mix", "mixer"), Node("master", "master"), Node("lonely", "synth"),
        ],
        [Link("beat", "kit", "midi"), Link("kit", "verb"), Link("verb", "mix"), Link("keys", "mix"), Link("mix", "master")]);

    private static string[] Lit(ActivityGraph g, double bar) => [.. BlockActivity.Activity(g, bar).Nodes.Order(StringComparer.Ordinal)];

    [Fact]
    public void Bar_maths_120_bpm_is_two_seconds_a_bar()
    {
        Assert.Equal(2, BlockActivity.SecondsPerBar(120));
        Assert.Equal(2, BlockActivity.SecondsPerBar(0));
        Assert.Equal(1, BlockActivity.SongBar(0, 120));
        Assert.Equal(3, BlockActivity.SongBar(4, 120));
        Assert.Equal(11, BlockActivity.SongBar(4, 120, 9));
        Assert.Equal(1, BlockActivity.SongBar(-3, 120));
        Assert.Equal(1.5, BlockActivity.SecondsPerBar(120, 3));   // a bar of three beats
    }

    [Fact]
    public void Parts_cover_from_their_start_up_to_not_including_their_end()
    {
        (int, int)[] parts = [(5, 4)];
        Assert.False(BlockActivity.InParts(parts, 4.99));
        Assert.True(BlockActivity.InParts(parts, 5));
        Assert.True(BlockActivity.InParts(parts, 8.99));
        Assert.False(BlockActivity.InParts(parts, 9));
        Assert.True(BlockActivity.InParts([], 100));
    }

    [Fact]
    public void A_source_lights_inside_its_parts_and_the_chain_to_the_master_with_it()
    {
        ActivityState a = BlockActivity.Activity(Song, 2);
        Assert.Equal(["beat", "kit", "master", "mix", "verb"], a.Nodes.Order(StringComparer.Ordinal));
        Assert.Contains(Link("beat", "kit").Key, a.Links);
        Assert.Contains(Link("mix", "master").Key, a.Links);
        Assert.DoesNotContain(Link("keys", "mix").Key, a.Links);
    }

    [Fact]
    public void A_second_source_joins_at_its_own_bar_and_everything_goes_dark_after_the_last_part()
    {
        Assert.Contains("keys", BlockActivity.Activity(Song, 6).Nodes);
        Assert.Contains(Link("keys", "mix").Key, BlockActivity.Activity(Song, 6).Links);
        ActivityGraph after = Song with { Nodes = [.. Song.Nodes.Select(n => n.Id == "verb" ? n with { Parts = [(1, 8)] } : n)] };
        Assert.Empty(BlockActivity.Activity(after, 20).Nodes);
    }

    [Fact]
    public void A_clip_without_parts_is_there_only_while_the_instrument_it_feeds_is_there()
    {
        ActivityGraph g = new([Node("clip", "midi-clip"), Node("lead", "synth", (3, 2)), Node("master", "master")], [Link("clip", "lead", "midi"), Link("lead", "master")]);
        Assert.Empty(Lit(g, 1));
        Assert.Equal(["clip", "lead", "master"], Lit(g, 3.5));
        Assert.Empty(Lit(g, 5));
    }

    [Fact]
    public void A_block_whose_sound_goes_nowhere_is_not_lit() => Assert.DoesNotContain("lonely", BlockActivity.Activity(Song, 2).Nodes);

    [Fact]
    public void Disabled_links_disabled_blocks_and_text_links_never_light()
    {
        ActivityGraph cut = Song with { Links = [.. Song.Links.Select(l => l.From == "kit" ? l with { Disabled = true } : l)] };
        Assert.DoesNotContain("verb", BlockActivity.Activity(cut, 2).Nodes);
        ActivityGraph off = Song with { Nodes = [.. Song.Nodes.Select(n => n.Id == "verb" ? n with { Disabled = true } : n)] };
        Assert.DoesNotContain("verb", BlockActivity.Activity(off, 2).Nodes);
        ActivityGraph text = new([Node("words", "lyrics"), Node("voice", "ai-voice"), Node("master", "master")], [Link("words", "voice", "text"), Link("voice", "master")]);
        ActivityState a = BlockActivity.Activity(text, 1);
        Assert.Contains("voice", a.Nodes);
        Assert.DoesNotContain(Link("words", "voice", "text").Key, a.Links);
    }

    [Fact]
    public void A_song_without_a_master_still_lights_and_a_cycle_does_not_hang()
    {
        ActivityGraph noMaster = new([Node("a", "synth"), Node("b", "filter")], [Link("a", "b")]);
        Assert.Equal(["a", "b"], Lit(noMaster, 1));
        ActivityGraph loop = new([Node("a", "delay"), Node("b", "filter")], [Link("a", "b"), Link("b", "a")]);
        Assert.Empty(Lit(loop, 1));
    }

    [Fact]
    public void A_mixer_is_lit_as_soon_as_any_one_of_its_inputs_is_lit()
    {
        ActivityGraph g = new([Node("x", "synth", (1, 1)), Node("y", "bass", (3, 1)), Node("mix", "mixer"), Node("master", "master")], [Link("x", "mix"), Link("y", "mix"), Link("mix", "master")]);
        Assert.Equal(["master", "mix", "x"], Lit(g, 1.5));
        Assert.Equal(["master", "mix", "y"], Lit(g, 3.5));
        Assert.Empty(Lit(g, 2.5));
    }

    [Fact]
    public void A_clip_used_in_the_notes_of_another_lights_with_it_in_the_bars_where_it_is_used()
    {
        ActivityGraph g = new(
            [
                new ActivityNode("a", "midi-clip", [], Bars: 4),
                new ActivityNode("b", "midi-clip", [(1, 16)], Notes: "a.notes |> shift(8bars)"),
                Node("lead", "synth"), Node("master", "master"),
            ],
            [Link("b", "lead", "midi"), Link("lead", "master")]);
        Assert.DoesNotContain("a", BlockActivity.Activity(g, 2).Nodes);    // local bar 1: before the shift
        ActivityState at10 = BlockActivity.Activity(g, 10);                // local bar 9: inside 8..12
        Assert.Contains("a", at10.Nodes);
        Assert.Contains(BlockActivity.RefKey("a", "b"), at10.Links);
        Assert.DoesNotContain("a", BlockActivity.Activity(g, 14).Nodes);   // local bar 13: past it
        Assert.Empty(BlockActivity.NoteReferences([new ActivityNode("c", "midi-clip", [], Notes: "1:0:1:60:96")]));
    }

    [Fact]
    public void The_level_of_a_take_reads_the_peaks_and_is_0_outside_the_take()
    {
        WavePeaks entry = new([0f, -0.5f, 0f, 0f], [0f, 0.25f, 0f, 0f], 8);   // 4 points of 2 seconds = 1 bar each at 120 bpm
        Assert.Equal(0.5, BlockActivity.LevelAt(entry, 1, 120));
        Assert.Equal(0.5, BlockActivity.LevelAt(entry, 2.5, 120));
        Assert.Equal(0, BlockActivity.LevelAt(entry, 4.9, 120));
        Assert.Equal(0, BlockActivity.LevelAt(entry, 5, 120));
        Assert.Equal(0, BlockActivity.LevelAt(entry, 2, 120, 3));
        Assert.Null(BlockActivity.LevelAt(null, 1, 120));
        Assert.Null(BlockActivity.LevelAt(new WavePeaks([1f], [1f], 0), 1, 120));
    }

    [Fact]
    public void A_block_take_holds_only_the_bars_of_its_own_parts()
    {
        (int, int)[] parts = [(3, 2)];
        Assert.Equal(1, BlockActivity.TakeTime(4, 3.5, 120, 1, parts));
        Assert.Equal(2, BlockActivity.TakeTime(4, 4, 120, 1, parts));
        Assert.Equal(-1, BlockActivity.TakeTime(4, 5, 120, 1, parts));
        WavePeaks local = new([0f, 0f, 0.9f, 0.9f], [0f, 0f, 0.9f, 0.9f], 4);
        Assert.Equal(0, BlockActivity.LevelAt(local, 3.2, 120, 1, 0.1, parts));
        Assert.Equal(0.9, BlockActivity.LevelAt(local, 4.2, 120, 1, 0.1, parts)!.Value, 5);
        Assert.Equal(3, BlockActivity.TakeTime(4, 9.5, 120, 1, [(5, 1), (9, 1)]));
        Assert.Equal(4, BlockActivity.TakeTime(8, 5, 120, 3, parts));
    }

    [Fact]
    public void The_bar_of_a_block_counts_from_its_own_first_bar()
    {
        Assert.Equal(4, BlockActivity.LocalBar([], 5.5));
        Assert.Equal(0, BlockActivity.LocalBar([(3, 2)], 3.2));
        Assert.Equal(1, BlockActivity.LocalBar([(3, 2)], 4.9));
        Assert.Equal(-1, BlockActivity.LocalBar([(3, 2)], 5));
        Assert.Equal(2, BlockActivity.LocalBar([(9, 2), (3, 2)], 9.5));
    }

    [Fact]
    public void Every_block_type_of_the_templates_has_a_visual_character()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        // a template the release rules keep private (release-paths.txt) is not named in this public file
        SpecRoot at = SpecRoot.At(dir!);
        string[] names = [.. Directory.GetFiles(Path.Combine(dir!, "spec", "templates"), "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            .Where(n => ShippedFiles.IsShipped(at, "spec/templates/" + n + ".json"))];
        Assert.True(names.Length > 50);
        Assert.DoesNotContain(names, n => !BlockActivity.KnownTypes.Contains(n));
        foreach (string type in BlockActivity.KnownTypes) Assert.Contains(BlockActivity.FxKind(type), BlockActivity.FxKinds);
        Assert.Equal("pulse", BlockActivity.FxKind("drums"));
        Assert.Equal("echo", BlockActivity.FxKind("reverb"));
        Assert.Equal("wave", BlockActivity.FxKind("something-new"));
    }
}

/// <summary>A block played on its own: where in the song its take is, and what lights up with it.</summary>
public sealed class SoloLightsTests
{
    [Theory]
    [InlineData(0, 3)]       // the take starts at the first part (bar 3)
    [InlineData(2.4, 4)]     // one bar in (2.4 s at 100 bpm, 4/4): bar 4
    [InlineData(4.8, 7)]     // the second part starts at bar 7
    [InlineData(6.0, 7.5)]
    public void A_take_as_long_as_the_parts_walks_through_them(double position, double bar) =>
        Assert.Equal(bar, BlockActivity.SoloBar(9.6, position, 100, [(3, 2), (7, 2)]), 3);

    [Fact]
    public void A_take_of_another_length_runs_from_bar_1() =>
        Assert.Equal(2, BlockActivity.SoloBar(60, 2.4, 100, [(3, 2)]), 3);

    [Fact]
    public void The_chain_of_a_block_is_it_and_what_feeds_it_over_sound_or_notes()
    {
        ActivityGraph graph = new(
            [new("clip", "midi-clip", []), new("synth", "gm", []), new("fx", "reverb", []), new("other", "gm", []), new("mix", "mixer", []), new("lyrics", "lyrics", [])],
            [
                new("clip", "notes", "synth", "notes", "midi"),
                new("synth", "audio", "fx", "in", "audio"),
                new("other", "audio", "mix", "in2", "audio"),
                new("fx", "audio", "mix", "in1", "audio"),
                new("lyrics", "text", "fx", "words", "text"),
            ]);
        Assert.Equal(["clip", "fx", "synth"], BlockActivity.ChainOf(graph, "fx").Order(StringComparer.Ordinal));
        Assert.Equal(["clip", "fx", "mix", "other", "synth"], BlockActivity.ChainOf(graph, "mix").Order(StringComparer.Ordinal));
        Assert.Equal(["clip"], BlockActivity.ChainOf(graph, "clip"));
    }
}
