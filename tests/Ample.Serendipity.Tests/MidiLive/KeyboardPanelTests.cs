using System.Diagnostics;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 UX, contract part 8: what the Keyboard panel says about a recording and a take. No sound, no window, no wait.</summary>
public sealed class KeyboardPanelTests
{
    [Fact]
    public void Every_state_of_a_recording_has_its_own_words()
    {
        TakeNow running = new(TakeState.Recording, 67.9, 3, 2, 0, 0);
        Assert.Equal(("Record", false), TakeWords.Button(default));
        Assert.Equal(("Cancel", false), TakeWords.Button(new TakeNow(TakeState.CountIn, 0, 0, 0, 0, 3)));
        Assert.Equal(("Stop", true), TakeWords.Button(running));
        Assert.Equal(string.Empty, TakeWords.Line(default, false));
        Assert.Equal("Count-in  3", TakeWords.Line(new TakeNow(TakeState.CountIn, 0, 0, 0, 0, 3), false));
        Assert.Equal("Waiting for your first note", TakeWords.Line(new TakeNow(TakeState.Waiting, 0, 0, 0, 0, 0), false));
        Assert.Equal("Waiting for the song", TakeWords.Line(new TakeNow(TakeState.Waiting, 0, 0, 0, 0, 0), true));
        Assert.Equal("Recording  1:07   bar 3.2", TakeWords.Line(running, false));
        Assert.Equal("Recording  1:07   bar 3.2   layer 2", TakeWords.Line(running with { Lap = 2 }, false));
    }

    [Theory]
    [InlineData("Keep as new clip", "-")]
    [InlineData("Keep in line", "line")]
    [InlineData("Keep as new clips", "-,-")]
    [InlineData("Keep in line and a new clip", "line,-")]
    [InlineData("Keep in line and beat", "line,beat")]
    public void Keep_says_where_the_take_goes(string words, string places) =>
        Assert.Equal(words, TakeWords.Keep([.. places.Split(',').Select(p => p == "-" ? null : p)]));   // - is a new clip

    // two rows from C3: Z is C3, and Q and the comma row an octave higher; an azerty keyboard has W where a qwerty one has Z
    [Fact]
    public void The_letters_stand_on_the_keys_they_play_in_the_panel_and_in_the_window()
    {
        IReadOnlyDictionary<int, KeyCap> two = KeyboardPanel.LettersOf(TypingLayout.TwoRows, 45, 72, (_, letter) => letter == 'Z' ? 'W' : letter);
        Assert.Equal(new KeyCap('W', false), two[48]);
        Assert.Equal(new KeyCap('S', false), two[49]);
        Assert.Equal((new KeyCap('Q', true), new KeyCap('I', true)), (two[60], two[72]));
        Assert.DoesNotContain(two.Keys, p => p is < 48 or > 72);   // the letters after I are beside the keys that are shown
        foreach (TypingLayout.TypingKey key in TypingLayout.Keys(TypingLayout.TwoRows).Where(k => two.ContainsKey(48 + k.Offset)))
            Assert.Equal(48 + key.Offset, TypingLayout.Pitch(key.Scan, TypingLayout.TwoRows, 45));   // what the window plays with the panel open
        Assert.Equal("AWSEDFTGYHUJK", string.Concat(KeyboardPanel.LettersOf(TypingLayout.OneRow, 48, 60, (_, letter) => letter).OrderBy(k => k.Key).Select(k => k.Value.Letter)));
    }

    [Fact]
    public void The_count_in_counts_down_and_the_place_follows_the_loop()
    {
        // 120 a minute: a beat is 500; one bar is counted, then a loop of one bar
        long now = 0;
        TakeSession session = new(() => now, 1000) { Meter = () => (120, 4) };
        (session.Settings.CountInBars, session.Settings.LoopBars) = (1, 1);
        session.Start();
        Assert.Equal((TakeState.CountIn, 4), (session.Progress.State, session.Progress.CountLeft));
        now = 1501;
        session.Pump();
        Assert.Equal(1, session.Progress.CountLeft);
        now = 2000;
        session.Pump();
        now = 2750;   // beat 1.5 of the first lap
        Assert.Equal((0.75, 1, 2, 1), (session.Progress.Seconds, session.Progress.Bar, session.Progress.Beat, session.Progress.Lap));
        now = 5500;   // beat 7: the fourth beat of the second lap
        Assert.Equal((1, 4, 2), (session.Progress.Bar, session.Progress.Beat, session.Progress.Lap));
    }

    [Fact]
    public void Hiding_the_panel_ends_no_take_of_the_Studio_but_one_of_its_own() => WpfThread.Run(() =>
    {
        TakeSession shared = new();
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Takes = shared, Router = _ => { } }), alone = new(new KeyboardHost(() => null) { Router = _ => { } });
        try
        {
            panel.Opened();
            panel.ToggleRecord();
            panel.Closed();
            Assert.True(shared.IsOn);
            panel.Opened();
            Assert.Equal("Waiting for your first note", panel.StateText);   // the panel shows it again
            alone.ToggleRecord();
            alone.Closed();
            Assert.False(alone.Takes.IsOn);
        }
        finally
        {
            shared.Stop();
            panel.Closed();
            shared.StopPumping();
        }
    });

    [Fact]
    public void The_shared_plugin_is_said_once_and_can_be_changed_there() => WpfThread.Run(() =>
    {
        bool told = false, plugin = false;
        string choice = "shared";
        KeyboardPanel panel = new(new KeyboardHost(() => null)
        {
            Router = _ => { },
            PlaysPlugin = () => plugin,
            PluginKeys = () => choice,
            SetPluginKeys = v => choice = v,
            PluginShareTold = () => told,
            RememberPluginShare = () => told = true,
        });
        Assert.False(panel.OffersPluginKeys);
        plugin = true;
        panel.ShowTarget();
        Assert.True(panel.OffersPluginKeys);
        panel.ToggleRecord();
        panel.TellPluginShared();
        Assert.False(told);   // not over a take: the next key says it
        panel.ToggleRecord();
        panel.TellPluginShared();
        Assert.Equal(("The keys and the song share this plugin.", true), (panel.NoteText, told));
        panel.DiscardReviewed();
        panel.Closed();
    });

    [Fact]
    public void A_key_that_sounds_beside_the_shown_ones_is_marked_at_its_edge() => WpfThread.Run(() =>
    {
        KeysSurface keys = new();
        keys.SetRange(48, 72);
        keys.Light(48, true);
        keys.Light(72, true);
        Assert.False(keys.SoundsBeside(low: true) || keys.SoundsBeside(low: false));
        keys.Light(47, true);
        Assert.True(keys.SoundsBeside(low: true));
        Assert.False(keys.SoundsBeside(low: false));
        keys.Light(47, false);
        keys.Light(73, true);
        Assert.True(keys.SoundsBeside(low: false));
        Assert.False(keys.SoundsBeside(low: true));
    });

    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(5, 0, true)]
    [InlineData(5, 6, true)]
    [InlineData(5, 5, false)]
    [InlineData(5, 4, false)]
    [InlineData(0, 1, false)]   // it would stop before the first bar
    [InlineData(0, 2, true)]
    public void A_punch_out_comes_after_the_punch_in(int from, int to, bool fits) => Assert.Equal(fits, TakeSettings.PunchFits(from, to));

    [Fact]
    public void A_take_says_when_it_was_recorded()
    {
        DateTimeOffset now = new(2026, 3, 4, 15, 0, 0, TimeSpan.FromHours(1));
        Assert.Equal("14:32  ", TakeWords.When(new DateTimeOffset(2026, 3, 4, 13, 32, 0, TimeSpan.Zero), now));
        Assert.Equal("3 Mar 23:05  ", TakeWords.When(new DateTimeOffset(2026, 3, 3, 23, 5, 0, TimeSpan.FromHours(1)), now));
        Assert.Equal(string.Empty, TakeWords.When(null, now));
    }

    [Fact]
    public void A_take_of_another_song_names_the_song()
    {
        object? shown = "songs/first.amplet";
        TakeSession session = new(() => 1000, 1000) { ShownSong = () => shown };
        session.Hear(Played.On(10, 60));
        Assert.True(session.KeepPlayed());
        Assert.Null(session.OtherSong("songs/first.amplet"));
        Assert.Equal("first.amplet", session.OtherSong("songs/second.amplet"));
        Assert.Equal("Keep in line (second.amplet)", TakeWords.Keep(["line"], "second.amplet"));
        Assert.Equal("Keep as new clip (second.amplet)", TakeWords.Keep([null], "second.amplet"));
        session.Discard();
        shown = null;
        session.Hear(Played.On(20, 60));
        Assert.True(session.KeepPlayed());
        Assert.Null(session.OtherSong("songs/second.amplet"));   // it belongs to no song
    }

    [Fact]
    public void A_take_that_is_captured_holds_the_notes_of_the_last_song_that_was_played_in()
    {
        object? shown = "songs/first.amplet";
        TakeSession session = new(() => 1000, 1000) { ShownSong = () => shown };
        session.Hear(Played.On(10, 60));
        session.Hear(Played.Cc(15, 1, 80));
        session.Pump();
        shown = "songs/second.amplet";
        session.Hear(Played.On(20, 62));
        session.Hear(Played.Off(30, 60));
        session.Pump();
        shown = "songs/third.amplet";   // only looked at
        Assert.True(session.KeepPlayed());
        Assert.Equal("songs/second.amplet", session.PendingSong);
        Assert.Equal("second.amplet", session.OtherSong(shown));
        TakePart part = Assert.Single(session.Pending!.Parts);
        Assert.Equal(62, Assert.Single(part.Notes).Pitch);
        Assert.Equal(80, Assert.Single(part.Lanes).Initial);   // the modulation wheel stood there already
    }

    [Fact]
    public void The_first_click_on_From_another_song_opens_the_list_every_time_the_menu_is_opened() => WpfThread.Run(() =>
    {
        SoundSetHost sounds = new()
        {
            State = new SoundSetState(new SoundSetSettings()),
            Own = () => new SetOwn(null, null, string.Empty, null),
            OpenSongs = () => [],
        };
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Sets = sounds, Router = _ => { } });
        void Click() => ((System.Windows.Controls.Panel)panel.Sets!).Children.OfType<System.Windows.Controls.Button>().Single(b => Equals(b.Content, SoundSetPanel.Browse))
            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        try
        {
            for (int time = 0; time < 2; time++)   // the menu closes with the list open, and opens again
            {
                panel.BeginInstruments();
                Assert.False(panel.Sets!.IsBrowsing);
                Click();
                Assert.True(panel.Sets.IsBrowsing);
            }

            Click();
            Assert.False(panel.Sets!.IsBrowsing);
        }
        finally
        {
            panel.Closed();
        }
    });

    [Fact]
    public void In_a_low_panel_a_take_takes_the_place_of_the_instrument_and_the_keys_stay() => WpfThread.Run(() =>
    {
        TakeSession takes = new();
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Takes = takes, Router = _ => { } });
        void Size(double height)
        {
            panel.Measure(new System.Windows.Size(560, height));
            panel.Arrange(new System.Windows.Rect(0, 0, 560, height));
            panel.UpdateLayout();
        }

        try
        {
            Size(200);
            Assert.True(panel.ShowsInstrument);
            takes.Hear(Played.On(Stopwatch.GetTimestamp(), 60));
            Assert.True(panel.KeepPlayed());
            Size(200);
            Assert.False(panel.ShowsInstrument);
            Assert.False(panel.ShowsCountIn);   // 560 wide: it is in the recording options
            KeysSurface keys = System.Windows.LogicalTreeHelper.GetChildren((System.Windows.Controls.Grid)panel.Content).OfType<System.Windows.Controls.DockPanel>()
                .SelectMany(d => d.Children.OfType<KeysSurface>()).Single();
            Assert.True(keys.TranslatePoint(new System.Windows.Point(0, keys.ActualHeight), panel).Y <= 200);
            Assert.True(keys.ActualHeight >= 60);
            Size(400);
            Assert.True(panel.ShowsInstrument);
        }
        finally
        {
            panel.Closed();
            takes.StopPumping();
        }
    });

    [Fact]
    public void The_instruments_are_named_with_their_type_the_one_of_now_is_marked_and_a_click_is_told() => WpfThread.Run(() =>
    {
        InstrumentList list = new();
        List<string?> told = [];
        list.Chosen += told.Add;
        list.Show([], null, "Piano");
        Assert.Equal("No instruments", list.EmptyText);
        Assert.Equal([("Own sound…", true)], list.Rows);
        list.Show([new("lead", "synth"), new("Agjpqy ÉÅ", "gm")], "lead", "Piano");
        Assert.Equal(string.Empty, list.EmptyText);
        Assert.Equal([("lead (synth)", true), ("Agjpqy ÉÅ (gm)", false), ("Own sound…", false)], list.Rows);
        for (int row = 1; row <= 2; row++) ButtonsOf(list)[row].RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(("Agjpqy ÉÅ", null, 2), (told[0], told[1], told.Count));
        Assert.True(list.Rows[0].Current);   // the list keeps no choice of its own
        System.Windows.Controls.Button before = ButtonsOf(list)[0];
        list.Show([new("lead", "synth"), new("Agjpqy ÉÅ", "gm")], "lead", "Piano");
        Assert.Same(before, ButtonsOf(list)[0]);   // the same again: the row that has the focus stays
        list.Show([new("lead", "synth")], "a clip that plays nothing", "Piano");
        Assert.Equal([("lead (synth)", false), ("Own sound…", true)], list.Rows);
    });

    // a button of a Launchkey goes through the list that is open
    [Fact]
    public void The_row_that_becomes_the_one_of_now_is_brought_into_view() => WpfThread.Run(() =>
    {
        InstrumentList list = new();
        KeysInstrument[] forty = [.. Enumerable.Range(1, 40).Select(i => new KeysInstrument("b" + i, "synth"))];
        list.Show(forty, "b1", "Piano");
        System.Windows.Window win = new() { Content = list, ShowActivated = false, Left = -4000, Top = -4000, Width = 300, Height = 200 };
        win.Show();
        try
        {
            WpfThread.PumpUntil(() => ButtonsOf(list)[0].IsVisible, 0, what: "the rows on the screen");
            list.Show(forty, "b30", "Piano");
            Assert.Equal("b30 (synth)", list.InView);
            WpfThread.PumpUntil(() => list.VerticalOffset > 0, 0, what: "the row in view");
            list.Show([.. forty.Take(35)], "b30", "Piano");   // the same one: the list is left where it was scrolled to
            Assert.Equal("b30 (synth)", list.InView);
        }
        finally
        {
            win.Close();
        }
    });

    [Fact]
    public void A_long_list_of_instruments_scrolls_and_cuts_no_letter() => WpfThread.Run(() =>
    {
        InstrumentList list = new();
        list.Show([.. Enumerable.Range(1, 40).Select(i => new KeysInstrument("Agjpqy ÉÅ " + i, "synth"))], null, "Piano");
        list.Measure(new System.Windows.Size(300, 1000));
        list.Arrange(new System.Windows.Rect(list.DesiredSize));
        list.UpdateLayout();
        Assert.InRange(list.ActualHeight, 100, 260);
        Assert.True(list.ScrollableHeight > 500);
        foreach (System.Windows.Controls.Button row in ButtonsOf(list))
        {
            System.Windows.Controls.TextBlock words = ((System.Windows.Controls.DockPanel)row.Content).Children.OfType<System.Windows.Controls.TextBlock>().Last();
            Assert.True(double.IsNaN(row.Height) && double.IsNaN(words.Height));
            Assert.True(words.ActualHeight >= words.FontFamily.LineSpacing * words.FontSize - 1, "a letter is cut");
        }
    });

    [Fact]
    public void The_keys_go_through_the_instruments_and_a_grey_one_says_why_and_cannot_be_chosen() => WpfThread.Run(() =>
    {
        InstrumentList list = new();
        List<string?> told = [];
        list.Chosen += told.Add;
        list.Show([new("lead", "synth"), new("bells", "tracker", "Its plugins run for the song."), new("low", "bass")], "bells", "Piano");
        Assert.Equal([("bells (tracker)", "Its plugins run for the song.")], list.Grey);
        Assert.Equal("Own sound…", list.Rows.Single(r => r.Current).Text);   // the keys play the own sound then
        System.Windows.Window win = new() { Content = list, ShowActivated = false, Left = -4000, Top = -4000, Width = 300, Height = 300 };
        win.Show();
        try
        {
            void Press(System.Windows.Input.Key key)
            {
                System.Windows.Controls.Button row = ButtonsOf(list).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == list.Given);
                foreach (System.Windows.RoutedEvent when in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.KeyDownEvent })
                {
                    System.Windows.Input.KeyEventArgs e = new(
                        System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(row)!, 0, key)
                    { RoutedEvent = when };
                    row.RaiseEvent(e);
                    if (e.Handled) return;
                }
            }

            void Has(string row)
            {
                Assert.Equal(row, list.Given);
                if (win.IsActive) Assert.Equal(row, list.Focused);   // only a window in front has the focus of Windows
            }

            WpfThread.PumpUntil(() => ButtonsOf(list)[0].IsVisible, 0, what: "the rows on the screen");
            list.FocusCurrent();
            Has("Own sound…");
            Press(System.Windows.Input.Key.Down);
            Has("Own sound…");   // the last row
            Press(System.Windows.Input.Key.Home);
            Has("lead (synth)");
            Press(System.Windows.Input.Key.Down);
            Has("bells (tracker)");   // reached as the others are
            Press(System.Windows.Input.Key.Enter);
            Assert.Empty(told);
            Press(System.Windows.Input.Key.Down);
            Press(System.Windows.Input.Key.Enter);
            Assert.Equal("low", Assert.Single(told));
            Press(System.Windows.Input.Key.Up);
            list.Show([new("lead", "synth"), new("bells", "tracker"), new("low", "bass")], "low", "Piano");
            Has("bells (tracker)");   // the answer came: the focus stays on its row, also when the choice moved
            Press(System.Windows.Input.Key.Enter);
            Assert.Equal("bells", told[^1]);
            Press(System.Windows.Input.Key.End);
            Has("Own sound…");
        }
        finally
        {
            win.Close();
        }
    });

    private static List<System.Windows.Controls.Button> ButtonsOf(InstrumentList list) =>
        [.. ((System.Windows.Controls.Panel)list.Content).Children.OfType<System.Windows.Controls.Button>()];

    [Fact]
    public void Each_beat_of_a_count_in_is_told_once_and_its_end_too()
    {
        // 120 a minute, one bar of three beats: a beat is 500
        long now = 0;
        TakeSession session = new(() => now, 1000) { Meter = () => (120, 3) };
        session.Settings.CountInBars = 1;
        List<CountInBeat?> told = [];
        session.Counted += told.Add;
        Assert.Null(session.CountIn);
        session.Start();
        Assert.Equal(new CountInBeat(1, 3), session.CountIn);
        for (now = 100; now <= 1600; now += 100) session.Pump();
        Assert.Equal([new CountInBeat(1, 3), new CountInBeat(2, 3), new CountInBeat(3, 3), null], told);
        Assert.Equal(TakeState.Recording, session.State);
        session.Stop();
        told.Clear();
        session.Start();
        session.Stop();   // stopped while it counts
        Assert.Equal([new CountInBeat(1, 3), null], told);
    }

    [Fact]
    public void What_was_played_is_counted_from_the_first_note_to_the_last()
    {
        long now = 0;
        TakeSession session = new(() => now, 1000);
        Assert.Equal(0, session.PlayedSeconds);
        session.Hear(Played.On(1000, 60));
        session.Hear(Played.Off(3200, 60));
        now = 50_000;
        session.Pump();
        Assert.Equal(3, session.PlayedSeconds);   // 2.2 seconds, not the 49 since
        now = 1000 + 120_001;
        session.Pump();
        Assert.Equal(0, session.PlayedSeconds);   // older than two minutes
    }

    [Fact]
    public void The_correction_from_a_round_trip_takes_off_the_output_latency_once()
    {
        // the round trip is 100, of which the input is 10: the output is 90 late, a take takes off 60, so the correction is 30. A beat is 500, so 590 is beat 1
        long now = 0;
        TakeSession session = new(() => now, 1000) { Meter = () => (120, 4), OutputLatencyMs = () => 60 };
        session.Settings.Metronome = true;
        session.Settings.LatencyOffsetMs = LoopbackGuide.CorrectionOf(100, 10, 60);
        Assert.Equal(30, session.Settings.LatencyOffsetMs);
        session.Start();
        session.Hear(Played.On(590, 60));
        session.Hear(Played.Off(1090, 60));
        now = 2090;
        session.Stop();
        TakeNote note = Assert.Single(session.Pending!.Parts.SelectMany(p => p.Notes));
        Assert.Equal((1.0, 1.0), (Math.Round(note.Start, 3), Math.Round(note.Length, 3)));
    }

    [Fact]
    public void A_discarded_take_can_be_taken_back_and_a_kept_one_that_is_closed_is_not_discarded()
    {
        long now = 0;
        TakeSession session = new(() => now, 1000);
        session.Hear(Played.On(10, 60));
        session.Hear(Played.Off(400, 60));
        now = 1000;
        Assert.True(session.KeepPlayed());
        Take take = session.Pending!;
        session.Discard();
        Assert.Null(session.Pending);
        Assert.Same(take, Assert.Single(session.Discarded));
        Assert.True(session.Open(take));
        session.Keep(take, [new WrittenClip(LiveTarget.Melody, "line", [])], "a.amplet");
        Assert.Empty(session.Discarded);
        Assert.True(session.Open(take));
        session.Discard();
        Assert.Empty(session.Discarded);
        Assert.Single(session.Kept);
    }

    [Fact]
    public void The_strip_names_the_bars_of_the_song_and_moves_them_together() => WpfThread.Run(() =>
    {
        TakeStrip strip = new();
        strip.Show([new ToolNote(0, 1, 60, 90), new ToolNote(20, 1, 62, 90)], 4, first: 9);   // six bars from bar 9 on
        Assert.Equal("6 bars", strip.Chosen);
        strip.Choose(0, 4);
        Assert.Equal("bars 9 to 12, 4 of 6", strip.Chosen);
        strip.Choose(5, 6);
        Assert.Equal("bar 14, 1 of 6", strip.Chosen);
        strip.Show([new ToolNote(0, 1, 60, 90), new ToolNote(20, 1, 62, 90)], 4);
        strip.Choose(0, 4);
        Assert.Equal("bars 1 to 4 of 6", strip.Chosen);
    });

    [Fact]
    public void A_take_is_listened_to_from_its_first_kept_bar_and_stopping_lets_go()
    {
        // 120 a minute; the part starts at beat 8 of the song, its notes at beats 8 and 9, so at 0 and 0.5 seconds
        List<(int Pitch, int Velocity)> heard = [];
        TakeListen listen = new((_, pitch, velocity) => heard.Add((pitch, velocity)));
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(8, 1, 60, 90), new KeptNote(9, 4, 62, 80)], [], 8, 16, true);
        listen.Start([part], 120);
        listen.Step(0);
        Assert.Equal([(60, 90)], heard);
        listen.Step(0.5);
        Assert.Equal([(60, 90), (60, 0), (62, 80)], heard);
        listen.Stop();
        Assert.Equal((62, 0), heard[^1]);
        Assert.False(listen.IsOn);
    }

    [Fact]
    public void A_drum_block_shows_its_voices_and_its_first_pad_and_gives_the_view_back() => WpfThread.Run(() =>
    {
        KeysDrums? drums = null;
        Ample.Audio.Live.DrumKeys keys = Ample.Audio.Live.DrumKeys.Of(["tick", "knock"], new Dictionary<int, string>());
        KeyboardPanel panel = new(new KeyboardHost(() => null) { LiveSound = () => ("x", string.Empty), Router = _ => { }, Drums = () => drums });
        (int First, int Last) before = (panel.First, panel.Last);
        Assert.Null(panel.Voices);
        drums = new KeysDrums("beat", keys);
        panel.ShowTarget();
        Assert.Equal((36, "tick", "knock"), (panel.First, panel.Voices![36], panel.Voices[37]));
        drums = null;
        panel.ShowTarget();
        Assert.Equal(before, (panel.First, panel.Last));
        Assert.Null(panel.Voices);

        // a key that is held keeps its view, and so does a view that was chosen by hand
        panel.NoteOn(60, 100);
        drums = new KeysDrums("beat", keys);
        panel.ShowTarget();
        Assert.Equal(before.First, panel.First);
        panel.NoteOff(60);
        panel.ShowTarget();
        Assert.Equal(before.First, panel.First);   // nor later: only when the block is chosen
        drums = null;
        panel.ShowTarget();
        panel.SetRange(72, 96, true);
        drums = new KeysDrums("other", keys);
        panel.ShowTarget();
        Assert.Equal(72, panel.First);
        panel.Closed();
    });

    [Fact]
    public void Voices_without_a_key_are_named_on_the_panel() => WpfThread.Run(() =>
    {
        string[] full = ["kick", "snare", "rim", "clap", "tom-low", "tom", "tom-hi", "open", "crash", "ride", "hat", "tick"];
        KeysDrums drums = new("beat", Ample.Audio.Live.DrumKeys.Of(full, new Dictionary<int, string>()));
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Drums = () => drums });
        panel.ShowTarget();
        Assert.Equal("No key: tick. A map line in the block gives a voice a key.", panel.SaysText);
        panel.Closed();
    });

    [Fact]
    public void The_name_of_a_drum_on_a_key_is_whole_or_not_there()
    {
        System.Windows.Size name = new(26, 13);
        Assert.False(KeysSurface.Upright(name, new(40, 40)));
        Assert.True(KeysSurface.Upright(name, new(20, 40)));
        Assert.Null(KeysSurface.Upright(name, new(20, 24)));
        Assert.Null(KeysSurface.Upright(name, new(10, 80)));
    }

    [Fact]
    public void A_line_about_the_sound_is_shown_while_there_is_one() => WpfThread.Run(() =>
    {
        string about = string.Empty;
        KeyboardPanel panel = new(new KeyboardHost(() => null) { LiveSound = () => ("lead", string.Empty), Says = () => about });
        Assert.Equal(string.Empty, panel.SaysText);
        about = "Agjpqy ÉÅ.";
        panel.ShowTarget();
        Assert.Equal(about, panel.SaysText);
        about = string.Empty;
        panel.ShowTarget();
        Assert.Equal(string.Empty, panel.SaysText);
        panel.Closed();
    });

    // at 120 a bar is two seconds: a note in bar 1 and one in bar 3, nothing in bar 2
    [Fact]
    public void The_take_in_the_review_is_played_and_stopped_from_elsewhere_and_a_new_recording_ends_it() => WpfThread.Run(() =>
    {
        List<(int Pitch, int Velocity)> heard = [];
        TakeSession takes = new();
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Takes = takes, Router = _ => { }, Audition = (_, pitch, velocity) => heard.Add((pitch, velocity)) });
        try
        {
            Assert.False(panel.TogglePlayTake());   // no take
            long now = Stopwatch.GetTimestamp(), second = Stopwatch.Frequency;
            takes.Hear(Played.On(now - (5 * second), 60));
            takes.Hear(Played.Off(now - (9 * second / 2), 60));
            takes.Hear(Played.On(now - (second / 2), 62));
            takes.Hear(Played.Off(now - (second / 4), 62));
            Assert.True(panel.KeepPlayed());
            Assert.Equal((3, false), (panel.ChosenBars, panel.IsPlayingTake));

            Assert.True(panel.TogglePlayTake());
            Assert.Equal((true, "Stop take"), (panel.IsPlayingTake, panel.PlayTakeText));
            Assert.Equal([(60, 100)], heard);
            Assert.True(panel.TogglePlayTake());
            Assert.Equal((false, "Play take"), (panel.IsPlayingTake, panel.PlayTakeText));
            Assert.Equal((60, 0), heard[^1]);   // the note that sounded ends

            panel.ChooseBars(1, 2);
            Assert.Equal(1, panel.ChosenBars);
            Assert.False(panel.TogglePlayTake());   // nothing was played in bar 2
            Assert.False(panel.IsPlayingTake);

            panel.ChooseBars(0, 1);
            Assert.True(panel.TogglePlayTake());
            takes.Toggle();   // Record of a device: not through the panel
            Assert.Equal((false, "Play take"), (panel.IsPlayingTake, panel.PlayTakeText));
            Assert.Equal((60, 0), heard[^1]);
            Assert.False(panel.TogglePlayTake());   // while it records
        }
        finally
        {
            takes.Stop();
            panel.Closed();
            takes.StopPumping();
        }
    });

    [Fact]
    public void Capture_is_off_until_something_was_played_and_is_explained_once() => WpfThread.Run(() =>
    {
        TakeSession takes = new();
        int saved = 0;
        KeyboardPanel panel = new(new KeyboardHost(() => null) { Takes = takes, Router = _ => { }, SettingsChanged = () => saved++ });
        try
        {
            panel.Opened();
            Assert.Equal("Capture", panel.CaptureText);
            Assert.Equal(string.Empty, panel.NoteText);
            long now = Stopwatch.GetTimestamp();
            takes.Hear(Played.On(now - (2 * Stopwatch.Frequency), 60));
            takes.Hear(Played.Off(now - Stopwatch.Frequency, 60));
            takes.Pump();
            panel.Closed();
            panel.Opened();
            Assert.Equal("Capture 1 s", panel.CaptureText);
            Assert.StartsWith("What you just played is remembered", panel.NoteText, StringComparison.Ordinal);
            Assert.True(takes.Settings.CaptureExplained);
            Assert.Equal(1, saved);
            Assert.True(panel.KeepPlayed());
            Assert.True(panel.IsReviewing);
            Assert.Equal("Keep as new clip", panel.KeepText);
            panel.DiscardReviewed();
            Assert.Equal(("Take discarded.", false), (panel.NoteText, panel.IsReviewing));
        }
        finally
        {
            panel.Closed();
            takes.StopPumping();
        }
    });
}
