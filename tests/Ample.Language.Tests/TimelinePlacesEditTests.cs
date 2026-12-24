namespace Ample.Language.Tests;

/// <summary>The tempo box and the meter flag change what is in force at a place: the later entry, or the composition line when there is none before it.</summary>
public sealed class TimelinePlacesEditTests
{
    private const string Song = "composition \"x\" { ample 4  tempo 120  tempo 140 at 17 over 4  meter 7/8 at 9  master-seed 1 }\n\nmaster out {\n}\n";

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Corpus.Spec);

    private static string Applied(AmpleDocument doc, EditResult result)
    {
        Assert.Null(result.Error);
        return Edits.Apply(doc.Text, result.Edits);
    }

    [Theory]
    [Trait("Tracker", "T-22")]
    [InlineData(1, "tempo 100  tempo 140 at 17 over 4")]
    [InlineData(16.9, "tempo 100  tempo 140 at 17 over 4")]
    [InlineData(17, "tempo 120  tempo 100 at 17 over 4")]
    [InlineData(20, "tempo 120  tempo 100 at 17 over 4")]
    public void The_tempo_box_changes_the_tempo_in_force_at_the_cursor(double bar, string expected)
    {
        AmpleDocument doc = Parse(Song);
        Assert.Contains(expected, Applied(doc, TimelineEdits.TempoAt(doc, Corpus.Spec, bar, 100)), StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tracker", "T-23")]
    [InlineData(8, "meter 3/4  meter 7/8 at 9")]
    [InlineData(9, "meter 3/4 at 9")]
    [InlineData(30, "meter 3/4 at 9")]
    public void The_meter_of_a_bar_is_the_one_in_force(int bar, string expected)
    {
        AmpleDocument doc = Parse(Song);
        string text = Applied(doc, TimelineEdits.MeterAt(doc, Corpus.Spec, bar, 3, 4));
        AmpleDocument after = Parse(text);
        Assert.DoesNotContain(after.Diagnostics, d => d.Code.StartsWith("AMP713", StringComparison.Ordinal));
        Assert.Equal((3, 4), (SongPlaces.MeterAt(after.Project, bar).Top, SongPlaces.MeterAt(after.Project, bar).Bottom));
        foreach (string part in expected.Split("  ")) Assert.Contains(part, text, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "T-22")]
    public void What_is_refused_changes_nothing()
    {
        AmpleDocument doc = Parse(Song);
        Assert.NotNull(TimelineEdits.TempoAt(doc, Corpus.Spec, 20, 999).Error);
        Assert.NotNull(TimelineEdits.TempoAt(doc, Corpus.Spec, 20, double.NaN).Error);
        Assert.NotNull(TimelineEdits.MeterAt(doc, Corpus.Spec, 20, 17, 8).Error);
        Assert.NotNull(TimelineEdits.MeterAt(doc, Corpus.Spec, 1, 4, 3).Error);
        Assert.Empty(TimelineEdits.TempoAt(doc, Corpus.Spec, 20, 140).Edits);
        Assert.Empty(TimelineEdits.MeterAt(doc, Corpus.Spec, 20, 7, 8).Edits);
    }

    [Fact]
    [Trait("Tracker", "T-22")]
    public void The_song_tempo_leaves_the_comments_of_the_block_alone()
    {
        AmpleDocument doc = Parse("composition \"x\" { ample 4  tempo 120  master-seed 1 }\ntimeline {\n  tempo 140 at 17  # the chorus\n}\n\nmaster out {\n}\n");
        string text = Applied(doc, TimelineEdits.TempoAt(doc, Corpus.Spec, 3, 96));
        Assert.Contains("tempo 96", text, StringComparison.Ordinal);
        Assert.Contains("  tempo 140 at 17  # the chorus\n", text, StringComparison.Ordinal);
    }

    [Theory]
    [Trait("Tracker", "T-21")]
    [InlineData("tempo 140 at 17", "tempo 140 at 17")]
    [InlineData("  tempo  90 at 33 over 4 ", "tempo 90 at 33 over 4")]
    [InlineData("tempo 100 at 5:3.5", "tempo 100 at 5:3.5")]
    [InlineData("meter 7/8 at 9", "meter 7/8 at 9")]
    public void An_entry_is_read_as_an_editor_sends_it(string text, string expected)
    {
        TimelineEntry? entry = SongTimeline.Entry(text, Corpus.Spec, out string? problem);
        Assert.Null(problem);
        Assert.Equal(expected, entry?.ToString());
        Assert.Equal(-1, entry?.Line);
    }

    [Theory]
    [Trait("Tracker", "T-21")]
    [InlineData("")]
    [InlineData("tempo 140")]
    [InlineData("tempo 1400 at 3")]
    [InlineData("meter 7/8 at 9:2")]
    [InlineData("gain 3 at 9")]
    [InlineData("tempo 140 at 99999999999999999999")]
    public void An_entry_that_cannot_be_read_says_why(string text)
    {
        Assert.Null(SongTimeline.Entry(text, Corpus.Spec, out string? problem));
        Assert.False(string.IsNullOrEmpty(problem));
    }
}
