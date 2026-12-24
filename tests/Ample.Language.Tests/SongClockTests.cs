using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>
/// The clock of a song with later tempos and meters (T-01 to T-08), against spec-tests/song-clock/cases.json: its frames were worked out with exact fractions in
/// another language (make_cases.py), and web/lib/test/song-clock.test.mjs reads the same file.
/// </summary>
public class SongClockTests
{
    private static JsonElement Cases { get; } =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "song-clock", "cases.json"))).RootElement;

    public static TheoryData<string> Clocks => Names("clocks");

    public static TheoryData<string> Readings => Names("readings");

    private static TheoryData<string> Names(string kind)
    {
        TheoryData<string> names = [];
        foreach (JsonElement c in Cases.GetProperty(kind).EnumerateArray()) names.Add(c.GetProperty("name").GetString()!);
        return names;
    }

    private static JsonElement Case(string kind, string name) => Cases.GetProperty(kind).EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    private static AmpleDocument Song(string settings, string rest = "") =>
        Parser.Parse($"composition \"x\" {{ ample 4  {settings}  master-seed 1 }}\n{rest}", Corpus.Spec);

    private static SongClock Clock(string settings, int rate = 44100) => SongClock.Of(Song(settings).Project, rate);

    [Theory]
    [MemberData(nameof(Clocks))]
    [Trait("Tracker", "T-02")]
    [Trait("Tracker", "T-03")]
    [Trait("Tracker", "T-04")]
    [Trait("Tracker", "T-05")]
    [Trait("Tracker", "T-06")]
    [Trait("Tracker", "T-07")]
    public void Bars_and_beats_fall_where_exact_fractions_put_them(string name)
    {
        JsonElement c = Case("clocks", name);
        AmpleDocument doc = Parser.Parse(c.GetProperty("song").GetString()! + "\n", Corpus.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        SongClock clock = SongClock.Of(doc.Project, c.GetProperty("rate").GetInt32());
        Assert.False(clock.IsConstant);
        foreach (JsonElement bar in c.GetProperty("bars").EnumerateArray()) Assert.Equal(bar[1].GetInt64(), clock.BarStart(bar[0].GetInt32()));
        foreach (JsonElement place in c.GetProperty("places").EnumerateArray())
        {
            Assert.Equal(place[2].GetInt64(), clock.FrameOf(place[0].GetInt32(), place[1].GetInt64()));
        }
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [Trait("Tracker", "T-08")]
    public void A_text_gives_its_entries_and_says_what_is_wrong(string name)
    {
        JsonElement c = Case("readings", name);
        AmpleDocument doc = Parser.Parse(c.GetProperty("song").GetString()! + "\n", Corpus.Spec);
        Assert.Equal(c.GetProperty("entries").EnumerateArray().Select(e => e.GetString()), (doc.Project!.Timeline?.Entries ?? []).Select(e => e.ToString()));
        Assert.Equal(c.GetProperty("codes").EnumerateArray().Select(e => e.GetString()), doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code));
    }

    [Theory]
    [Trait("Tracker", "T-01")]
    [InlineData("tempo 125", 84672)]
    [InlineData("tempo 133.7", 79162)]
    [InlineData("tempo 120  meter 7/8", 77175)]
    public void A_song_without_later_entries_keeps_the_formula_of_before(string settings, int bar)
    {
        SongClock clock = Clock(settings);
        Assert.True(clock.IsConstant);
        Assert.Equal(string.Empty, clock.Identity);
        Assert.Equal(bar, clock.BarFrames(1));
        Assert.Equal(999L * bar, clock.BarStart(1000));
        Assert.Equal((999L * bar) + (bar / 2), clock.FrameOf(1000, (long)(clock.BeatsInBar(1) * 500_000)));
        Assert.Same(clock, clock.From(17));
        Assert.Equal((3, 0L), clock.PlaceOf(2L * bar));
    }

    [Fact]
    [Trait("Tracker", "T-05")]
    [Trait("Speed", "Slow")]
    public void A_place_and_its_frame_lead_to_each_other_in_a_thousand_random_songs()
    {
        Random random = new(5);
        for (int n = 0; n < 1000; n++)
        {
            int bar = 1;
            string settings = $"tempo {random.Next(20, 301)}";
            for (int e = 0; e < random.Next(1, 5); e++)
            {
                bar += random.Next(1, 9);
                int over = random.Next(3) == 0 ? random.Next(1, 4) : 0;
                settings += random.Next(3) == 0
                    ? $"  meter {random.Next(2, 12)}/8 at {bar}"
                    : $"  tempo {random.Next(20, 300)}.{random.Next(0, 100):00} at {bar}" + (over > 0 ? $" over {over}" : string.Empty);
                bar += over;
            }

            SongClock clock = Clock(settings, n % 2 == 0 ? 44100 : 48000);
            for (int b = 1; b < bar + 3; b++) Assert.True(clock.BarStart(b + 1) > clock.BarStart(b), settings);
            for (int k = 0; k < 8; k++)
            {
                long frame = random.NextInt64(0, clock.BarStart(bar + 2));
                (int at, long micro) = clock.PlaceOf(frame);
                Assert.InRange(clock.FrameOf(at, micro) - frame, 0, 1);
                int within = clock.BarAt(frame);
                Assert.InRange(frame, clock.BarStart(within), clock.BarStart(within + 1) - 1);
                Assert.InRange(clock.FrameAt(clock.BarsAt(frame)) - frame, -0.01, 0.01);
            }
        }
    }

    [Fact]
    [Trait("Tracker", "T-13")]
    public void The_quarter_notes_of_a_frame_run_on_over_a_change()
    {
        SongClock clock = Clock("tempo 120  tempo 240 at 3  tempo 60 at 5 over 2  meter 3/4 at 4");
        Assert.Equal(8, clock.QuartersAt(clock.BarStart(3)), 3);
        Assert.Equal(12, clock.QuartersAt(clock.BarStart(4)), 3);
        Assert.Equal(15, clock.QuartersAt(clock.BarStart(5)), 3);
        Assert.Equal(21, clock.QuartersAt(clock.BarStart(7)), 3);
        double before = 0;
        for (long frame = 0; frame < clock.BarStart(8); frame += 101)
        {
            double now = clock.QuartersAt(frame);
            Assert.InRange(now - before, 0, 101 / clock.FramesPerQuarterAt(frame) * 1.2);
            before = now;
        }
    }

    [Fact]
    [Trait("Tracker", "T-11")]
    public void A_clock_from_a_later_bar_is_the_same_clock_moved()
    {
        SongClock song = Clock("tempo 120  tempo 140 at 9  meter 7/8 at 9  tempo 90 at 12 over 2"), part = song.From(8);
        for (int bar = 1; bar < 9; bar++)
        {
            Assert.Equal(song.BarStart(bar + 7) - song.BarStart(8), part.BarStart(bar));
            Assert.Equal(song.BeatsInBar(bar + 7), part.BeatsInBar(bar));
            Assert.Equal(song.MeterAt(bar + 7), part.MeterAt(bar));
        }

        Assert.Equal(song.TempoAt(song.BarStart(13)), part.TempoAt(part.BarStart(6)));
        Assert.NotEqual(song.Identity, part.Identity);
        Assert.Equal((2, 0L), part.PlaceOf(part.BarStart(2)));
    }

    [Theory]
    [Trait("Tracker", "T-08")]
    [InlineData("composition \"x\" { ample 3  takes 16  tempo 120  tempo 90 at 9  master-seed 1 }")]
    [InlineData("composition \"x\" { ample 1  tempo 120  meter 7/8 at 9  master-seed 1 }")]
    public void An_older_song_is_offered_the_migration(string line)
    {
        AmpleDocument doc = Parser.Parse(line + "\n", Corpus.Spec);
        Diagnostic found = Assert.Single(doc.Diagnostics, d => d.Code == "AMP7132");
        Assert.NotNull(found.Fix);
        Assert.StartsWith("Migrate", found.Fix.Label, StringComparison.Ordinal);
        string migrated = AmpleMigration.Plan(line + "\n", Corpus.Spec).Text;
        AmpleDocument after = Parser.Parse(migrated, Corpus.Spec);
        Assert.DoesNotContain(after.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(doc.Project!.Timeline, after.Project!.Timeline);
    }

    [Fact]
    public void The_formatter_keeps_every_entry_and_is_done_after_one_pass()
    {
        const string text = "composition \"x\" { master-seed 1  meter 7/8  at 9  tempo 120 tempo 140   at 17 ample 4 }\n\ntimeline  {\n}\n";
        string once = Formatter.Format(text, Corpus.Spec);
        Assert.Contains("{ ample 4  tempo 120  tempo 140 at 17  meter 7/8 at 9  master-seed 1 }", once, StringComparison.Ordinal);
        Assert.Contains("timeline {\n}", once, StringComparison.Ordinal);
        Assert.Equal(once, Formatter.Format(once, Corpus.Spec));

        const string block = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\ntimeline {\ntempo  140  at 17  # faster\n   meter 3/4 at 5\n}\n";
        Assert.Contains("timeline {\n  tempo 140 at 17  # faster\n  meter 3/4 at 5\n}\n", Formatter.Format(block, Corpus.Spec), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "T-21")]
    public void An_entry_is_added_changed_and_taken_away_where_the_song_keeps_them()
    {
        AmpleDocument doc = Song("tempo 120");
        AmpleDocument Then(EditResult result)
        {
            Assert.Null(result.Error);
            return Parser.Parse(Edits.Apply(doc.Text, result.Edits), Corpus.Spec);
        }

        doc = Then(TimelineEdits.Add(doc, Corpus.Spec, TimelineEntry.OfTempo(17, Ample.Tracker.Rational.One, 140)));
        Assert.Contains("tempo 120  tempo 140 at 17  master-seed", doc.Text, StringComparison.Ordinal);
        doc = Then(TimelineEdits.Add(doc, Corpus.Spec, TimelineEntry.OfMeter(9, 7, 8)));
        doc = Then(TimelineEdits.Change(doc, Corpus.Spec, doc.Project!.Timeline!.Entries[1], TimelineEntry.OfTempo(33, Ample.Tracker.Rational.One, 90, 4)));
        Assert.Contains("tempo 120  tempo 90 at 33 over 4  meter 7/8 at 9  master-seed", doc.Text, StringComparison.Ordinal);
        doc = Then(TimelineEdits.Remove(doc, Corpus.Spec, doc.Project!.Timeline!.Entries[0]));
        doc = Then(TimelineEdits.Remove(doc, Corpus.Spec, doc.Project!.Timeline!.Entries[0]));
        Assert.Equal(Song("tempo 120").Text, doc.Text);
        Assert.NotNull(TimelineEdits.Add(doc, Corpus.Spec, TimelineEntry.OfTempo(1, Ample.Tracker.Rational.One, 140)).Error);
        Assert.NotNull(TimelineEdits.Add(doc, Corpus.Spec, TimelineEntry.OfTempo(5, Ample.Tracker.Rational.One, 999)).Error);
    }

    [Fact]
    [Trait("Tracker", "T-21")]
    public void The_block_form_keeps_its_comments_and_many_entries_get_a_block()
    {
        AmpleDocument doc = Song("tempo 120", "timeline {\n  tempo 140 at 17  # the chorus\n  tempo 100 at 33\n}\n\nmaster out {\n}\n");
        TimelineEntry chorus = doc.Project!.Timeline!.Entries[0];
        string moved = Edits.Apply(doc.Text, TimelineEdits.Change(doc, Corpus.Spec, chorus, chorus with { Bar = 41 }).Edits);
        Assert.Contains("timeline {\n  tempo 100 at 33\n  tempo 140 at 41  # the chorus\n}\n", moved, StringComparison.Ordinal);
        string faster = Edits.Apply(doc.Text, TimelineEdits.Change(doc, Corpus.Spec, chorus, chorus with { TempoTenThousandths = 1_500_000 }).Edits);
        Assert.Contains("  tempo 150 at 17  # the chorus\n", faster, StringComparison.Ordinal);

        AmpleDocument plain = Song("tempo 120", "master out {\n}\n");
        List<TimelineEntry> many = [.. Enumerable.Range(2, 9).Select(b => TimelineEntry.OfTempo(b, Ample.Tracker.Rational.One, 100 + b))];
        string blocked = Edits.Apply(plain.Text, TimelineEdits.All(plain, Corpus.Spec, many, 99, (3, 4)).Edits);
        Assert.StartsWith("composition \"x\" { ample 4  tempo 99  meter 3/4  master-seed 1 }\ntimeline {\n  tempo 102 at 2\n", blocked, StringComparison.Ordinal);
        AmpleDocument read = Parser.Parse(blocked, Corpus.Spec);
        Assert.Equal(9, read.Project!.Timeline!.Entries.Count);
        Assert.Equal(1, Assert.IsType<(int Open, int Close)>(read.Project.Timeline.Block).Open);
        string none = Edits.Apply(read.Text, TimelineEdits.All(read, Corpus.Spec, [], null, null).Edits);
        Assert.DoesNotContain("timeline", none, StringComparison.Ordinal);
    }
}
