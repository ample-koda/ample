using Ample.Language;
using Ample.Storage.Projects;

namespace Ample.Server.Tests;

/// <summary>The starting points of a new song and the rules of the New song dialog: every template reads without an error, and the title and tempo are held to what the file takes.</summary>
public sealed class SongTemplatesTests
{
    private static SpecData Spec => Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    [Fact]
    public void Every_template_reads_without_an_error_and_states_the_title_and_the_tempo()
    {
        foreach (SongTemplate template in SongTemplates.All)
        {
            string text = SongTemplates.Text(template.Id, "My song", 93.5, 4);
            AmpleDocument doc = Parser.Parse(text, Spec);
            string errors = string.Join("; ", doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Code} line {d.Line}: {d.Message}"));
            Assert.True(errors.Length == 0, template.Id + ": " + errors);
            Assert.StartsWith("composition \"My song\" { ", text, StringComparison.Ordinal);
            Assert.Contains("tempo 93.5  master-seed 4 }", text, StringComparison.Ordinal);
            Assert.Equal(AmpleVersions.Current, doc.Project!.Ample);
        }
    }

    [Fact]
    public void The_blank_song_has_no_block_and_the_others_end_in_a_mixer_and_a_master()
    {
        Assert.Empty(Parser.Parse(SongTemplates.Text("blank", "x", 100, 1), Spec).Blocks);
        foreach (string id in new[] { "loop", "beat", "patterns", "demo", "full", "advanced" })
        {
            string text = SongTemplates.Text(id, "x", 100, 1);
            Assert.Contains("\nmixer console {", text, StringComparison.Ordinal);
            Assert.Contains("\nmaster out {", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_basic_loop_is_the_default_and_the_one_the_web_starts_with()
    {
        Assert.Equal("loop", SongTemplates.DefaultId);
        Assert.Equal("loop", SongTemplates.Find(null).Id);
        Assert.Equal("loop", SongTemplates.Find("nope").Id);
        Assert.Equal(StarterSong.Text("x", "100", "1"), SongTemplates.Text("loop", "x", 100, 1));
        Assert.Equal(StarterSong.Text("x", "100", "1"), SongTemplates.Text("nope", "x", 100, 1));
    }

    [Fact]
    public void The_beat_has_one_rack_of_four_channels_with_empty_steps_and_needs_no_file()
    {
        AmpleDocument doc = Parser.Parse(SongTemplates.Text(SongTemplates.BeatId, "x", 130, 1), Spec);
        BlockNode rack = Assert.Single(doc.Blocks, b => b.Type == "drums");
        string pattern = rack.Parameters.Single(p => p.Name == "pattern").Value;
        Assert.Equal(["kick", "clap", "hat", "snare"], pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Split(':')[0]).ToArray());
        Assert.All(pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries), v => Assert.Equal(new string('.', 16), v.Split(':')[1]));
        Assert.DoesNotContain(doc.Blocks, b => b.Type is "gm" or "sample" || b.Parameters.Any(p => p.Name == "file"));
    }

    [Fact]
    public void The_beat_reads_without_a_warning_and_after_four_clicks_the_kick_is_on_every_beat()
    {
        string text = SongTemplates.Text(SongTemplates.BeatId, "x", 130, 1), clicked = text.Replace("kick:................", "kick:x...x...x...x...", StringComparison.Ordinal);
        Assert.NotEqual(text, clicked);
        foreach (string song in new[] { text, clicked })
        {
            AmpleDocument doc = Parser.Parse(song, Spec);
            string said = string.Join("; ", doc.Diagnostics.Where(d => d.Severity is Severity.Error or Severity.Warning || d.Code == "L007").Select(d => $"{d.Code} line {d.Line}: {d.Message}"));
            Assert.True(said.Length == 0, said);
        }
    }

    [Fact]
    public void A_template_can_stand_in_front_and_the_others_keep_their_order()
    {
        Assert.Equal(SongTemplates.BeatId, SongTemplates.WithFirst(SongTemplates.BeatId)[0].Id);
        Assert.Equal(SongTemplates.All.Count, SongTemplates.WithFirst(SongTemplates.BeatId).Count);
        Assert.Equal(SongTemplates.All.Where(t => t.Id != SongTemplates.BeatId).Select(t => t.Id), SongTemplates.WithFirst(SongTemplates.BeatId).Skip(1).Select(t => t.Id));
    }

    [Fact]
    public void The_demo_songs_are_eight_and_sixteen_bars_long()
    {
        Assert.Contains("midi-clip chordsClip at 1 for 8 {", SongTemplates.Text("demo", "x", 100, 1), StringComparison.Ordinal);
        Assert.Contains("midi-clip chordsClip at 1 for 16 {", SongTemplates.Text("full", "x", 100, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Each_template_suggests_a_tempo_the_language_takes_and_the_demos_are_faster_than_the_loop()
    {
        foreach (SongTemplate template in SongTemplates.All) Assert.Null(SongTemplates.TempoError(template.Tempo.ToString(System.Globalization.CultureInfo.InvariantCulture), Spec, out _));
        Assert.Equal(SongTemplates.DefaultTempo, SongTemplates.Find("loop").Tempo);
        Assert.Equal(124, SongTemplates.Find("demo").Tempo);
        Assert.Equal(128, SongTemplates.Find("full").Tempo);
        Assert.Equal(140, SongTemplates.Find("advanced").Tempo);
    }

    [Fact]
    public void The_advanced_demo_keeps_the_chain_on_the_lead_and_the_pumping_of_the_pad()
    {
        string text = SongTemplates.Text("advanced", "x", 140, 1);
        Assert.Contains("\nreverb leadVerb {", text, StringComparison.Ordinal);
        Assert.Contains("\ndelay leadDelay {", text, StringComparison.Ordinal);
        Assert.Contains("\nlimiter safety {", text, StringComparison.Ordinal);
        Assert.Contains("\nduck padDuck {", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_full_demo_builds_up_the_beat_comes_in_at_bar_five()
    {
        string text = SongTemplates.Text("full", "x", 128, 1);
        string kick = text[text.IndexOf("midi-clip kickClip", StringComparison.Ordinal)..];
        kick = kick[..kick.IndexOf('}', StringComparison.Ordinal)];
        Assert.Contains(" 5:0:0.35:36:125", kick, StringComparison.Ordinal);
        Assert.DoesNotContain(" 4:0:", kick, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("new-song", "new song")]
    [InlineData("my_first-song.amplet", "my first song")]
    [InlineData("  Late  Night.AMPLET ", "Late Night")]
    [InlineData("a--b", "a b")]
    [InlineData(".amplet", "")]
    public void The_title_follows_the_file_name_without_the_extension_and_with_spaces(string fileName, string title) =>
        Assert.Equal(title, SongTemplates.TitleFromFile(fileName));

    [Theory]
    [InlineData("A title", true)]
    [InlineData("Dé zomer, 2026", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("say \"hi\"", false)]
    [InlineData("back\\slash", false)]
    [InlineData("two\nlines", false)]
    public void A_title_sits_inside_quotes_so_it_cannot_hold_a_quote_a_backslash_or_a_line_break(string title, bool fine) =>
        Assert.Equal(fine, SongTemplates.TitleError(title) is null);

    [Fact]
    public void A_title_of_a_hundred_characters_is_fine_and_one_more_is_not()
    {
        Assert.Null(SongTemplates.TitleError(new string('a', SongTemplates.MaxTitle)));
        Assert.NotNull(SongTemplates.TitleError(new string('a', SongTemplates.MaxTitle + 1)));
    }

    [Theory]
    [InlineData("100", true, 100)]
    [InlineData(" 93,5 ", true, 93.5)]
    [InlineData("120.25", true, 120.25)]
    [InlineData("", false, 0)]
    [InlineData("fast", false, 0)]
    [InlineData("NaN", false, 0)]
    [InlineData("1", false, 0)]
    [InlineData("100000", false, 0)]
    public void The_tempo_is_a_number_inside_the_range_of_the_language(string typed, bool fine, double value)
    {
        string? error = SongTemplates.TempoError(typed, Spec, out double tempo);
        Assert.Equal(fine, error is null);
        Assert.Equal(value, tempo);
    }
}
