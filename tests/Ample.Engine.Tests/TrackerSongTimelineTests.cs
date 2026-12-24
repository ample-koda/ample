using System.Globalization;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>The tempo and the meter of a module as those of the song: every pattern begins on a bar line of the song, wherever the module changes its tempo.</summary>
public sealed class TrackerSongTimelineTests
{
    private const string Host = "composition \"host\" { ample 4  tempo 90  master-seed 1 }\n\nmixer mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static TrackerImporter Importer => new(EngineRig.Parse, EngineRig.Spec);

    // the fixture with its order list played as asked
    private static TrackerModule Module(string name, params int[] orders)
    {
        TrackerModule module = TrackerSongs.Load(name).Module;
        return orders.Length == 0 ? module : module with { Sequences = module.Sequences.SetItem(0, module.Sequences[0] with { Orders = [.. orders.Select(o => (ushort)o)] }) };
    }

    private static TrackerSongTimeline Of(TrackerModule module) =>
        TrackerSongTimeline.Of(module, 1, EngineRig.Spec.MinTempo, EngineRig.Spec.MaxTempo, CancellationToken.None)!;

    private static IReadOnlyList<TrackerRowTime> Rows(TrackerModule module) =>
        TrackerTimeline.Rows(TrackerPlayer.Prepare(module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None), CancellationToken.None);

    [Fact, Trait("Tracker", "T-18")]
    public void Row_0_of_every_pattern_lies_within_a_frame_of_its_bar()
    {
        // half the pattern at 125 and half at 150 bpm: 8 x 5292 frames and 8 x 4410 frames; the second time the module is at 150 from the first row on
        TrackerModule module = Module("turns", 0, 0, 0);
        List<string> lost = [];
        (string song, string? problem) = Importer.WithTempo(Host, module, 1, lost, CancellationToken.None);
        Assert.Null(problem);
        Assert.Empty(lost);
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(125, doc.Project!.Tempo);
        Assert.Equal("tempo 150 at 1:3", Assert.Single(doc.Project.Timeline!.Entries).ToString());
        SongClock clock = SongClock.Of(doc.Project, 44_100);
        TrackerRowTime[] starts = [.. Rows(module).Where(r => r.Row == 0)];
        Assert.Equal(3, starts.Length);
        Assert.All(starts.Select((row, i) => (row, i)), one => Assert.InRange(clock.BarStart(one.i + 1) - one.row.Frame, -1, 1));
        Assert.Equal((8 * 5292) + (8 * 4410), starts[1].Frame);
    }

    [Fact, Trait("Tracker", "T-18")]
    public void A_pattern_that_is_no_whole_bar_gets_a_bar_of_its_own_meter()
    {
        TrackerModule module = Module("two", 0, 1, 0);
        module = module with { Patterns = module.Patterns.SetItem(1, Shorter(module.Patterns[1], 6)) };
        TrackerSongTimeline made = Of(module);
        Assert.Equal((125.0, (4, 4), 3), (made.Tempo, made.Meter, made.Bars));
        // six rows of a quarter beat
        Assert.Equal<string>(["meter 3/8 at 2", "meter 4/4 at 3"], made.Entries.Select(e => e.ToString()));
        SongClock clock = SongClock.Of(made.Line(null), 44_100);
        Assert.Equal<long>([0, 16 * TrackerSongs.Row, 22 * TrackerSongs.Row], Enumerable.Range(1, 3).Select(clock.BarStart));
    }

    [Fact, Trait("Tracker", "T-18")]
    public void Short_patterns_that_make_a_bar_together_share_it()
    {
        TrackerModule module = Module("two", 1, 1, 0);
        module = module with { Patterns = module.Patterns.SetItem(1, Shorter(module.Patterns[1], 8)) };
        TrackerSongTimeline made = Of(module);
        Assert.Equal(2, made.Bars);
        Assert.Empty(made.Entries);
    }

    [Fact, Trait("Tracker", "T-18")]
    public void A_module_in_seven_eight_gives_a_song_in_seven_eight()
    {
        // 14 rows of a quarter beat: 7/8
        TrackerSongTimeline made = Of(Module("seven"));
        Assert.Equal((7, 8), made.Meter);
        Assert.Empty(made.Entries);
        Assert.Equal(2, made.Bars);
    }

    [Fact, Trait("Tracker", "T-18")]
    public void A_last_pattern_that_ends_early_keeps_the_meter()
    {
        // 17 rows: a bar, and one row of the next
        TrackerSongTimeline made = Of(Module("odd"));
        Assert.Equal(((4, 4), 2), (made.Meter, made.Bars));
        Assert.Empty(made.Entries);
        Assert.InRange(made.WorstMilliseconds, 0, 0.05);
    }

    [Fact, Trait("Tracker", "T-18")]
    public void A_song_under_ample_4_keeps_the_first_tempo_and_says_so()
    {
        List<string> lost = [];
        (string song, string? problem) = Importer.WithTempo(Host.Replace("ample 4", "ample 3", StringComparison.Ordinal), Module("turns"), 1, lost, CancellationToken.None);
        Assert.Null(problem);
        Assert.Contains("tempo 125", song.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain(" at ", song.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains("ample 4", Assert.Single(lost), StringComparison.Ordinal);
    }

    [Fact, Trait("Tracker", "T-18")]
    [Trait("Speed", "Slow")]
    public void A_module_with_more_changes_than_a_song_can_hold_is_followed_at_bar_lines()
    {
        // every pass goes from 125 to 150 and back, since the first row sets the tempo of the list again: two changes a bar over 600 bars
        TrackerModule module = Module("turns", [.. Enumerable.Repeat(0, 600)]);
        module = module with { Patterns = module.Patterns.SetItem(0, WithTempo(module.Patterns[0], 0, 125)) };
        TrackerSongTimeline made = Of(module);
        Assert.True(made.Thinned);
        Assert.InRange(made.Entries.Count, 0, TrackerSongTimeline.MostEntries);
        SongClock clock = SongClock.Of(made.Line(null), 44_100);
        TrackerRowTime[] starts = [.. Rows(module).Where(r => r.Row == 0)];
        Assert.All(starts.Select((row, i) => (row, i)), one => Assert.InRange(clock.BarStart(one.i + 1) - one.row.Frame, -1, 1));
        // the row in the middle of a bar is off: half of the 77,616 frames of a bar is 38,808, and the module has it at 42,336
        Assert.InRange(made.WorstMilliseconds, 79, 81);
    }

    [Fact, Trait("Tracker", "T-18")]
    public async Task The_notes_of_the_tracks_fall_where_the_module_has_them()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("turns");
        TrackerModule module = Module("turns", 0, 0);
        TrackerImportResult made = Importer.Import(
            new TrackerImportSource("turns.it", null, [], module), new TrackerImportOptions(TrackerImportMode.Tracks, TakeTempo: true), Host,
            wanted => TrackerNewFiles.Free(rig.Root, wanted), CancellationToken.None);
        Assert.Null(made.Problem);
        AmpleDocument doc = EngineRig.Parse(made.Song!);
        SongClock clock = SongClock.Of(doc.Project, 44_100);
        string notes = doc.Blocks.First(b => b.Type == "midi-clip").Parameters.Single(p => p.Name == "notes").Value.Trim('"');
        long[] places = [.. notes.Split(' ').Where(e => !e.StartsWith("2:", StringComparison.Ordinal)).Select(e => e.Split(':'))
            .Select(p => clock.FrameOf(int.Parse(p[0], CultureInfo.InvariantCulture), (long)(long.Parse(p[1], CultureInfo.InvariantCulture) * 1_000_000.0 / 960)))];
        long[] rows = [.. Rows(module).Take(16).Where(r => r.Row % 4 == 0).Select(r => r.Frame)];
        // half a tick of 960 a beat at 125 bpm is 11 frames
        Assert.All(rows, row => Assert.Contains(places, place => Math.Abs(place - row) <= 12));
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        await rig.BuildAsync(made.Song!);
    }

    [Fact, Trait("Tracker", "T-18")]
    public void A_note_over_a_bar_line_and_its_bend_get_the_places_of_the_song()
    {
        // 60 bpm in 4/4, from bar 2 on at 120: a note from second 3 to second 5, with a bend at second 4.5
        ProjectInfo project = new("t", 60, 1, 0, 4) { Timeline = new SongTimeline([TimelineEntry.OfTempo(2, Rational.One, 120)]) };
        SongClock clock = SongClock.Of(project, TrackerSongNotes.Rate);
        const int second = TrackerSongNotes.Rate;
        string ruler = $"1:{3 * second}:{second}:60:100;pan=5;tie=7;pitchcurve=auto(0:0,1.5:200) 2:0:{second}:60:100;pan=5;tie=7";
        Assert.Equal(
            "1:2880:960:60:100;pan=5;tie=7;pitchcurve=auto(0:0,2:200) 2:0:1920:60:100;pan=5;tie=7",
            TrackerSongNotes.Place(ruler, clock, () => throw new InvalidOperationException("the note has a number")));
        // four beats of 60 bpm in 7/8: the note is cut at 3.5 beats, which the ruler did not do
        SongClock seven = SongClock.Of(new ProjectInfo("t", 60, 1, 0, 4, 7, 8), TrackerSongNotes.Rate);
        Assert.Equal("1:2880:480:62:90;tie=9 2:0:480:62:90;tie=9", TrackerSongNotes.Place($"1:{3 * second}:{second}:62:90", seven, () => 9));
    }

    private static TrackerPattern Shorter(TrackerPattern pattern, int rows) =>
        pattern with { Rows = rows, Cells = [.. pattern.Cells.Take(rows * pattern.Channels)] };

    // a tempo in the last channel of a row
    private static TrackerPattern WithTempo(TrackerPattern pattern, int row, int tempo) => pattern with
    {
        Cells = pattern.Cells.SetItem((row * pattern.Channels) + pattern.Channels - 1, new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.Tempo, (byte)tempo)),
    };
}
