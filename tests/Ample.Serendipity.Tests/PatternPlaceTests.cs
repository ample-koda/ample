using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The line that goes with the sound over the steps, and the Patterns window that shows a click at once.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class PatternPlaceTests
{
    private const string Song = """
        ample 4
        composition "t" tempo 120 key C meter 4/4

        drums beat at 5 for 16 {
          kit ample-circuit
          pattern kick:x...x...x...x...
          patterns long=kick:x...x...x...x...x.......x....... / rest=kick:x...............
          song rest long*3
        }

        master out {
          from beat.audio -> in
        }
        """;

    [Theory]
    [InlineData("rest", 1, 5.5, 0.5)]
    [InlineData("rest", 1, 4.5, null)]    // before the block
    [InlineData("rest", 1, 6.0, null)]    // the long one plays
    [InlineData("long", 2, 6.25, 0.25)]
    [InlineData("long", 2, 7.25, 1.25)]
    [InlineData("long", 2, 8.0, 0.0)]
    [InlineData("rest", 1, 9.0, 0.0)]     // the song of patterns begins again
    [InlineData("long", 2, 10.0, 1.0)]    // and the long one goes on where it was
    [InlineData("pattern", 1, 7.0, null)] // the main pattern is not in the song
    [InlineData("rest", 1, 21.0, null)]   // behind the block
    public Task A_pattern_is_where_the_engine_plays_it(string pattern, int bars, double bar, double? expected) => Run(doc =>
    {
        double? at = PatternPlace.In(doc.Parsed!.Blocks.First(b => b.Name == "beat"), null, pattern, bars, bar);
        Assert.Equal(expected is null, at is null);
        if (expected is { } place) Assert.Equal(place, at!.Value, 6);
    });

    [Fact]
    public Task The_line_goes_over_the_rows_of_the_pattern_that_is_heard() => Run(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow kick = rack.View.Rows.First(r => r is { Block: "beat", Name: "kick" });
        Assert.Equal("rest", kick.Pattern);
        rack.View.ShowPlaces(row => row.Block == "beat" ? 0.25 : null);
        Assert.Equal(rack.View.StepLeft(kick, 4), Assert.Single(rack.View.Heads).X, 6);
        doc.SetPlayBar(5.25);
        Assert.Equal(0.25, doc.PlaceIn("beat", "rest", 1)!.Value, 6);
        Assert.Null(doc.PlaceIn("beat", "long", 2));
        doc.SetStartBar(5);   // a place where Play starts is no sound
        Assert.Null(doc.PlaceIn("beat", "rest", 1));
        rack.View.ShowPlaces(null);
        Assert.Empty(rack.View.Heads);
    });

    [Fact]
    public Task A_sound_of_the_kit_comes_into_the_pattern_from_the_menu_of_the_rack() => Run(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        string Text() => doc.Text.Split('\n').First(l => l.Contains("patterns ", StringComparison.Ordinal));
        List<MenuItem> Sounds(string row)
        {
            ContextMenu menu = new();
            rack.FillMenu(rack.View.Rows.First(r => r.Block == "beat" && r.Name == row), menu);
            return [.. menu.Items.OfType<MenuItem>().First(i => (string)i.Header == "Add a sound").Items.OfType<MenuItem>()];
        }

        Assert.DoesNotContain(Sounds("kick"), i => (string)i.Header == "kick");   // it is there already
        Sounds("beat").First(i => (string)i.Header == "clap").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Contains("rest=kick:x............... clap:................", Text(), StringComparison.Ordinal);
        Assert.DoesNotContain("clap", Text().Split('/')[0], StringComparison.Ordinal);   // the other pattern stays as it is
        WpfThread.PumpUntilChecked(doc);
        rack.Draw();
        Assert.Contains(rack.View.Rows, r => r is { Block: "beat", Name: "clap", Kind: RackRowKind.Voice });
        Assert.DoesNotContain(Sounds("clap"), i => (string)i.Header == "clap");
        Assert.Contains(SongRackView.HeadParts(rack.View.Rows.First(r => r is { Block: "beat", Kind: RackRowKind.Block })), h => h.Part == RackHead.Sound);
        doc.Undo();
        Assert.DoesNotContain("clap", Text(), StringComparison.Ordinal);
    });

    [Fact]
    public void The_status_line_says_a_value_and_not_the_text_of_a_pattern()
    {
        Assert.Equal("bass gain -3 dB", SongDocument.Changed("bass", [("gain", "-3 dB")]));
        Assert.Equal("bass gain -3 dB, mix 20%", SongDocument.Changed("bass", [("gain", "-3 dB"), ("mix", "20%")]));
        Assert.Equal("beat: patterns changed", SongDocument.Changed("beat", [("patterns", "rest=kick:x...x...x...x... snare:................ / min=kick:x...............")]));
    }

    [Fact]
    public Task A_pattern_alone_begins_at_its_own_start_and_no_other_one_moves() => Run(doc =>
    {
        doc.ShowSoloHeard("beat", 32, 0.5, "long");   // a quarter of a bar at 120 BPM
        Assert.Equal(0.25, doc.PlaceIn("beat", "long", 2)!.Value, 6);
        doc.ShowSoloHeard("beat", 32, 5, "long");
        Assert.Equal(0.5, doc.PlaceIn("beat", "long", 2)!.Value, 6);
        Assert.Null(doc.PlaceIn("beat", "rest", 1));
        Assert.Null(doc.PlaceIn("other", "long", 2));
        doc.ShowHeard(null);
        Assert.Null(doc.PlaceIn("beat", "long", 2));
    });

    [Fact]
    public Task The_patterns_window_shows_a_step_before_the_song_is_read_again_and_plays_what_it_shows() => Run(doc =>
    {
        doc.ChoosePattern("beat", DrumPatternSet.Main);
        PatternsViewWindow window = new(doc, "beat") { ShowActivated = false };
        try
        {
            window.Draw();
            ChannelRackView rack = Find<ChannelRackView>(window)!;
            IReadOnlyList<DrumVoice> next = [rack.Voices[0] with { Steps = "xx..x...x...x..." }];
            rack.Write!(next);
            Assert.NotEqual(doc.Revision, doc.ParsedRevision);   // the song is not read again yet
            Assert.Same(rack, Find<ChannelRackView>(window));
            Assert.Equal("xx..x...x...x...", rack.Voices[0].Steps);
            WpfThread.PumpUntilChecked(doc);
            Assert.StartsWith("xx..x", Find<ChannelRackView>(window)!.Voices[0].Steps, StringComparison.Ordinal);

            Assert.Equal(DrumPatternSet.Main, doc.PatternInWindow("beat")!.Pattern);
            List<string> asked = [];
            doc.PatternLoopRequested += asked.Add;
            Find<Button>(window, b => System.Windows.Automation.AutomationProperties.GetName(b) == "Loop")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(["beat"], asked);

            doc.ShowSoloHeard("beat", 32, 0.5, DrumPatternSet.Main);
            ChannelRackView shown = Find<ChannelRackView>(window)!;
            Assert.Equal(shown.StepLeft(4), shown.HeadX!.Value, 6);
            doc.ShowHeard(null);
            Assert.Null(shown.HeadX);
        }
        finally
        {
            window.Close();
        }
    });

    private const string Tunes = """
        ample 4
        composition "t" tempo 120 key C meter 4/4

        midi-clip riff at 5 for 2, 9 for 4 {
          notes 1:0:1:60:90 2:0:1:62:90
        WORD
        }

        synth lead at 5 for 2, 9 for 4 {
          from riff.notes -> notes
        }

        master out {
          from lead.audio -> in
        }
        """;

    [Theory]
    [InlineData("  placements restart", 9.5, 0.5)]
    [InlineData("  placements restart", 6.25, 1.25)]
    [InlineData("  placements restart", 11.0, null)]   // the notes have two bars and no loop
    [InlineData("  loop on", 9.5, 0.5)]                // the fifth bar of the block
    [InlineData("  loop on", 12.5, 1.5)]
    [InlineData("  loop off", 9.5, null)]              // the notes are over
    [InlineData("  loop off", 5.5, 0.5)]
    [InlineData("  loop off", 7.5, null)]              // between the clips
    [InlineData("  loop off", 4.5, null)]
    public void The_notes_of_an_instrument_are_where_the_engine_plays_them(string word, double bar, double? expected)
    {
        AmpleDocument doc = Parser.Parse(Tunes.Replace("WORD", word, StringComparison.Ordinal), SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        NoteArt art = SongDocument.MakeNoteArt(doc, () => new Dictionary<string, string>(), null, "lead").Art!;
        double? at = art.PlaceAt(bar, [.. doc.Blocks.First(b => b.Name == "lead").Parts.Select(p => ((double)p.At, (double)p.Length))]);
        Assert.Equal(expected is null, at is null);
        if (expected is { } place) Assert.Equal(place, at!.Value, 6);
    }

    [Theory]
    [InlineData("loop off", 1, "0 7")]   // bar 3 of the notes, and the second beat of bar 4
    [InlineData("loop on", 3, "3 4")]    // the notes go round after bar 4: from bar 3 of the clip they begin again
    [InlineData("loop on\n  bars 4\n  placements restart", 1, "0 7")]
    [InlineData("loop on\n  placements restart", 9, "0 7")]      // the second clip begins again at the third bar of the notes
    [InlineData("loop on\n  placements restart", 11, "3 4")]     // and goes round in it
    [InlineData("loop off\n  placements restart", 9, "0 7")]
    public void The_drawing_of_a_clip_begins_behind_the_bars_that_it_hides(string loop, double bar, string expected)
    {
        string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4, 9 for 4 {\n  offset -2bars\n  " + loop
            + "\n  notes 1:3:1:60:96 2:0:1:61:96 3:0:1:62:96 4:3:1:63:96\n}\n";
        AmpleDocument doc = Parser.Parse(song, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        NoteArt art = SongDocument.MakeNoteArt(doc, () => new Dictionary<string, string>(), null, "riff").Art!;
        double skip = bar - (art.First ?? doc.Blocks[0].Parts.Where(p => p.At <= bar).Max(p => p.At));
        Assert.Equal(expected, string.Join(' ', art.Over(2, skip: skip).Select(m => (int)m.At)));
    }

    [Theory]
    [InlineData(StudioTheme.Metal)]
    [InlineData(StudioTheme.Dark)]
    public Task The_line_goes_over_the_notes_of_an_instrument(string theme) => Run(doc =>
    {
        using InTheme _ = new(theme);
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        doc.NoteArtOf("lead");
        WpfThread.PumpUntil(() => doc.NoteArtKnown("lead"), 0, what: "the notes of lead");
        rack.View.Measure(new Size(900, 400));
        rack.View.Arrange(new Rect(0, 0, 900, 400));
        rack.View.UpdateLayout();
        NoteArt art = doc.NoteArtOf("lead")!;
        double X(double bar)
        {
            doc.SetPlayBar(bar);
            rack.View.ShowPlaces(row => row.Block == "lead" ? doc.PlaceIn("lead", art) : null);
            return Assert.Single(rack.View.Heads).X;
        }

        double start = X(5), half = X(5.5), later = X(6);
        Assert.InRange(start, SongRackView.StepsX - 0.01, SongRackView.StepsX + 0.01);
        Assert.True(half > start + 5);
        Assert.Equal(half - start, later - half, 3);
        Assert.Equal(half, X(9.5), 3);   // the second clip begins again
        doc.SetPlayBar(8);
        Assert.Null(doc.PlaceIn("lead", art));
    }, Tunes.Replace("WORD", "  placements restart", StringComparison.Ordinal));

    private static T? Find<T>(DependencyObject root, Func<T, bool>? which = null) where T : class
    {
        if (root is T found && which?.Invoke(found) != false) return found;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject d && Find(d, which) is { } inner) return inner;
        }

        return null;
    }

    private static async Task Run(Action<SongDocument> check, string song = Song)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-place-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), song);
                try
                {
                    WpfThread.PumpUntilChecked(doc);
                    check(doc);
                }
                finally
                {
                    doc.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }
}
