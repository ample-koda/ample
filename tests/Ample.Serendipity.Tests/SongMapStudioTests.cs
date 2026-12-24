using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The bars and the times of a song with later tempos and meters in the Studio: the axis of the arrangement and the playlist, the player and the display (T-23, T-24, T-25).</summary>
[Trait("Tracker", "T-24")]
public sealed class SongMapStudioTests
{
    /// <summary>120 BPM in 4/4, 90 from bar 5, 3/4 from bar 9: bars of 2 s, then of 8/3 s, then of 2 s that are three quarters as wide.</summary>
    internal const string Song =
        "composition \"n\" { ample 4  tempo 120  tempo 90 at 5  meter 3/4 at 9  master-seed 1 }\n\n"
        + "midi-clip line at 13 for 2 {\n  notes \"1:0:1:60:100\"\n}\n\nsynth lead at 13 for 2 {\n  from line.notes -> notes\n}\n\n"
        + "master out {\n  from lead.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static ProjectInfo Project => Parser.Parse(Song, Spec).Project!;

    [Fact]
    public void A_bar_is_as_wide_as_its_quarter_notes_and_a_tempo_changes_no_width()
    {
        BarAxis axis = new(Project);
        Assert.True(axis.Changes);
        Assert.False(axis.Even);
        Assert.Equal(8, axis.Measures(8), 9);
        Assert.Equal(11, axis.Measures(12), 9);
        Assert.Equal(12, axis.BarAt(11), 6);
        Assert.Equal((4.0, 3.0), (axis.BeatsIn(7), axis.BeatsIn(8)));
        Assert.Equal(8, axis.SecondsAt(4), 4);
        Assert.Equal(8 + (8 / 3.0), axis.SecondsAt(5), 4);
        Assert.Equal([(0, null), (8, "3/4"), (12, null)], axis.Labels(0, 12, 4).Where(l => l.Bar is 0 or 8 or 12));
    }

    [Fact]
    public void A_song_in_one_meter_keeps_its_plain_bars()
    {
        BarAxis axis = new(Parser.Parse("composition \"n\" { ample 4  tempo 97  master-seed 1 }\n", Spec).Project);
        Assert.True(axis.Even);
        Assert.False(axis.Changes);
        Assert.Equal(17.25, axis.Measures(17.25));
        Assert.Equal(17.25, axis.BarAt(17.25));
        Assert.Null(axis.MapOf(new Ruler(axis), 1, 0));
    }

    [Fact]
    public void The_sound_of_a_clip_lies_at_its_time_over_a_change()
    {
        BarAxis axis = new(Project);
        (double from, double to) = axis.TakeSpan(5, 1, 3);
        Assert.Equal(4, from, 3);
        Assert.Equal(4 + (8 / 3.0), to, 3);
        WaveMap map = axis.MapOf(new Ruler(axis), 3, 0)!;
        Assert.Equal(400, map.XOf(4), 1);      // the take starts at bar 3: 4 seconds later bar 5 starts, four bars of 100 from the left
        Assert.Equal(4, map.TimeAt(400), 3);
        Assert.Equal(500, map.XOf(4 + (8 / 3.0)), 1);
        Assert.Equal(600, axis.MapOf(new Ruler(axis), 3, 2)!.XOf(4), 1);   // dragged two bars on, the sound goes along
    }

    [Fact]
    public void The_arrangement_draws_a_clip_where_its_bars_lie()
    {
        Rect box = default;
        WpfThread.Run(() =>
        {
            TimelineView view = new() { Width = 1200, Height = 300 };
            view.Show(Parser.Parse(Song, Spec));
            Grid host = new() { Width = 1200, Height = 300, Children = { view } };
            host.Measure(new Size(1200, 300));
            host.Arrange(new Rect(0, 0, 1200, 300));
            box = view.ClipBox(0, 0);
            Assert.Equal(12, view.BarOfX(view.XOfBar(12)), 6);
        });
        Assert.Equal(180 + (11 * 28) + 1, box.Left, 3);
        Assert.Equal((2 * 0.75 * 28) - 2, box.Width, 3);
    }

    [Fact]
    [Trait("Tracker", "T-25")]
    public void The_player_and_the_display_count_by_the_clock_of_the_song()
    {
        ProjectInfo project = Project;
        PlayRegion region = SongTime.Region(new LoopRange(5, 6), project);
        Assert.Equal(8, region.From, 3);
        Assert.Equal(8 + (16 / 3.0), region.To, 3);
        Assert.Equal(new LoopRange(5, 6), SongTime.Bars(region, project));
        Assert.Null(SongTime.Bars(new PlayRegion(8.4, 12), project));
        Assert.Equal(8 + (8 / 3.0), SongTime.NextBar(project, 9), 3);
        Assert.Equal(8 + (2 / 3.0), SongTime.NearestBeat(project, 8.5), 3);
        Assert.Equal(2, SongTime.BarsOf(project, 5, 5));
        Assert.Equal(3, SongTime.BarsOf(project, 5, 1));
        double bar6 = 8 + (8 / 3.0), bar9 = 8 + (32 / 3.0);
        Assert.Equal("6:2", TransportLcd.FormatIn(PositionFormats.Bars, bar6 + 0.67, project));
        Assert.Equal("9:3:1", TransportLcd.FormatIn(PositionFormats.Steps, bar9 + 1.34, project));
        Assert.Equal("0:12.345", TransportLcd.FormatIn(PositionFormats.Time, 12.345, project));
    }

    [Fact]
    [Trait("Tracker", "T-25")]
    public void The_display_says_the_tempo_and_the_meter_of_the_bar_that_sounds()
    {
        string first = string.Empty, later = string.Empty, last = string.Empty;
        WpfThread.Run(() =>
        {
            TransportLcd lcd = new() { Format = PositionFormats.Bars };
            lcd.SetSong(Project);
            lcd.ShowPosition(1);
            first = lcd.SubText;
            lcd.ShowPosition(9);
            later = lcd.SubText;
            lcd.ShowPosition(20);
            last = lcd.SubText;
        });
        Assert.EndsWith("120 BPM · 4/4", first, StringComparison.Ordinal);
        Assert.EndsWith("90 BPM · 4/4", later, StringComparison.Ordinal);
        Assert.EndsWith("90 BPM · 3/4", last, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "T-25")]
    public void The_lights_read_a_take_at_the_time_of_the_bar()
    {
        float[] low = new float[400], high = new float[400];
        for (int i = 320; i < 400; i++) high[i] = 1;   // the last of five parts of 4 s sounds: 16 s to 20 s
        WavePeaks peaks = new(low, high, 20);
        ProjectInfo project = Project;
        Assert.Equal(1, BlockActivity.LevelAt(peaks, 8.5, project, 0.1, null));          // bar 8 starts at 16 s
        Assert.Equal(0, BlockActivity.LevelAt(peaks, 7.5, project, 0.1, null));
        Assert.Equal(6, BlockActivity.SoloBar(16 / 3.0, 8 / 3.0, project, [(5, 2)]), 3);   // the take of bars 5 and 6 alone
        Assert.Equal(8 / 3.0, BlockActivity.TakeTime(16 / 3.0, 6, project, [(5, 2)]), 3);
    }

    // a view of 100 pixels a measure
    private sealed class Ruler(BarAxis axis) : IBarView
    {
        public event Action? BarsMoved
        {
            add { }
            remove { }
        }

        public BarAxis Axis => axis;

        public double BarsLeft => 0;

        public double XOfBar(double bar0) => axis.Measures(bar0) * 100;

        public double BarOfX(double x) => axis.BarAt(x / 100);
    }
}
