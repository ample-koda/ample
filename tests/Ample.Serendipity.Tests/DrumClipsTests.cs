using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The song line of a drums block as clips on the tracks, and what a change of a clip writes.</summary>
public sealed class DrumClipsTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static SongEditContext Context => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    [Theory]
    [InlineData("a*4", 8, "a*4 a*4")]
    [InlineData("a*4 b", 7, "a*4 b a*2")]
    [InlineData("a*4 b*4", 2, "a*2")]
    public void The_line_is_repeated_or_cut_to_the_bars_of_the_block(string line, int bars, string all) =>
        Assert.Equal(all, Said(DrumClips.Fill(Read(line), bars)));

    [Theory]
    [InlineData("a*8", 3, 2, "a*2 b*2 a*4")]            // in the middle of a clip: both ends stay
    [InlineData("a*4 c*4", 4, 2, "a*3 b*2 c*3")]         // over two clips
    [InlineData("a*4", 7, 2, "a*4 rest*2 b*2")]          // after the end: rest in between
    [InlineData("a*4", 1, 9, "b*9")]
    [InlineData("a*2 rest*2 a*2", 3, 2, "a*2 b*2 a*2")]
    public void A_pattern_takes_the_bars_it_is_put_on(string line, int at, int bars, string made) =>
        Assert.Equal(made, Said(DrumClips.Paint(Read(line), "b", at, bars)));

    [Fact]
    public void A_clip_that_goes_leaves_rest_and_two_rests_are_one() =>
        Assert.Equal("a*2 rest*5 c", Said(DrumClips.Clear(Read("a*2 rest*2 b*3 c"), 2)));

    [Theory]
    [InlineData("a*4 b a*4 b a*2", "a*4 b")]
    [InlineData("a*4 b*4", "a*4 b*4")]
    [InlineData("a*4 a*4", "a*4")]
    public void The_line_that_is_written_is_the_part_that_repeats(string all, string line) => Assert.Equal(line, Said(DrumClips.Short(Read(all))));

    [Fact]
    public void Every_change_plays_the_same_on_the_bars_it_is_not_about()
    {
        // each bar by its pattern: what the build reads
        IReadOnlyList<PatternSection> line = Read("a*3 b*2 rest c*4");
        for (int at = 1; at <= 12; at++)
        {
            for (int bars = 1; bars <= 5; bars++)
            {
                IReadOnlyList<PatternSection> made = DrumClips.Paint(line, "x", at, bars), written = DrumClips.Short(made);
                for (int bar = 1; bar <= Math.Max(10, at + bars - 1); bar++)
                {
                    string expected = bar >= at && bar < at + bars ? "x" : bar <= 10 ? DrumPatternSet.NameAtBar(line, bar - 1) : "rest";
                    Assert.Equal(expected, DrumPatternSet.NameAtBar(written, bar - 1));
                }
            }
        }
    }

    [Fact]
    public void A_drums_block_with_a_song_line_is_a_clip_for_each_section_on_its_own_track()
    {
        string song = Song("song pattern*4 fill rest*2 pattern");
        Assert.Equal(["1 beat 3+4", "1 fill 7+1", "1 beat 10+1"], Clips(song).Where(c => c.Block == "beat").Select(c => $"{c.Track} {c.Name} {c.At}+{c.Span}"));
        IReadOnlyList<TrackClip> placed = Clips(song + "view {\n  on 1 beat 3\n  on 5 beat 7\n}\n");
        Assert.Equal([1, 5, 5], placed.Where(c => c.Block == "beat").Select(c => c.Track));
        Assert.Equal(["1 beat 3+8"], Clips(Song("swing 0")).Where(c => c.Block == "beat").Select(c => $"{c.Track} {c.Name} {c.At}+{c.Span}"));
    }

    [Fact]
    public void A_change_writes_the_song_line_and_makes_the_block_longer_when_it_has_to()
    {
        string song = Song("swing 0");
        SongEditResult made = DrumClips.Edit(song, Context, "beat", 8, now => DrumClips.Paint(now, "fill", 8, 1));
        Assert.True(made.Ok, made.Error);
        Assert.Contains("song pattern*7 fill", made.Text, StringComparison.Ordinal);
        Assert.Contains("beat at 3 for 8", made.Text, StringComparison.Ordinal);
        made = DrumClips.Edit(made.Text!, Context, "beat", 8, now => DrumClips.Paint(now, "fill", 10, 1));
        Assert.Contains("song pattern*7 fill rest fill", made.Text, StringComparison.Ordinal);
        Assert.Contains("beat at 3 for 10", made.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(made.Text!, Spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_block_with_a_pattern_called_rest_is_not_given_a_rest()
    {
        string song = Song("song pattern*2 rest").Replace("fill=", "rest=", StringComparison.Ordinal);
        Assert.Contains(Clips(song), c => c.Name == "rest");
        SongEditResult made = DrumClips.Edit(song, Context, "beat", 8, now => DrumClips.Clear(now, 0));
        Assert.False(made.Ok);
    }

    private static string Song(string line) =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\ndrums beat at 3 for 8 {\n  pattern kick:x...x...x...x...\n  patterns fill=snare:xxxxxxxxxxxxxxxx\n  " + line
        + "\n}\nmixer mix {\n  inputs 1\n  from beat.audio -> audio1\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static IReadOnlyList<TrackClip> Clips(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Spec);
        return TrackModel.Of(doc, PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines)), ViewLines.Parse(text), _ => null);
    }

    private static IReadOnlyList<PatternSection> Read(string line) => DrumPatternSet.ParseSong(line).Sections;

    private static string Said(IReadOnlyList<PatternSection> sections) => DrumPatternSet.FormatSong(sections);
}
