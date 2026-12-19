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
        foreach (string id in new[] { "loop", "demo", "full", "advanced" })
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
