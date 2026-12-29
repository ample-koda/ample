using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 LK1 and LK6 at the window: with a router it makes no sound itself, and a take is one step of Undo. The windows are not shown.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class KeyboardTakeTests
{
    private const string Song = "composition \"k\" { ample 3  tempo 120  master-seed 1 }\n\nmidi-clip line {\n  notes 1:0:1:50:90\n}\n";

    [Fact]
    public void With_a_router_the_keys_only_go_there() => WpfThread.Run(() =>
    {
        int own = 0;
        List<LiveMidiMessage> sent = [];
        KeyboardPanel window = new(new KeyboardHost(() => null) { OwnSound = (_, _) => { own++; return Task.CompletedTask; }, Router = sent.Add });
        window.TransposeBy(2);
        window.NoteOn(60, 90);
        window.NoteOff(60);
        Assert.Equal(0, own);
        Assert.Equal([(LiveMidiKind.NoteOn, 62, 90), (LiveMidiKind.NoteOff, 62, 0)], sent.Select(m => (m.Kind, m.Number, m.Value)));
        Assert.All(sent, m => Assert.Equal((LivePorts.Screen, 1), (m.Port, m.Channel)));
        window.Closed();
    });

    [Fact]
    public void Without_a_router_the_window_records_its_own_keys_and_shows_the_take() => WpfThread.Run(() =>
    {
        KeyboardPanel window = new(new KeyboardHost(() => null) { OwnSound = (_, _) => Task.CompletedTask });
        window.ToggleRecord();
        Assert.True(window.Takes.IsOn);
        window.NoteOn(60, 90);
        window.NoteOff(60);
        window.ToggleRecord();
        Assert.True(window.IsReviewing);
        Assert.Equal(1, window.Takes.Pending!.NoteCount);
        Assert.Equal(string.Empty, window.KeepReviewed());   // no song: the take stays
        Assert.NotNull(window.Takes.Pending);
        window.Closed();
    });

    [Fact]
    public async Task From_an_open_keyboard_to_a_clip_in_the_song_takes_three_clicks()
    {
        // the walk of the audit "first keyboard to a recorded clip" is four clicks: "Play with it" in the notice of the window, and these three
        string folder = Path.Combine(Path.GetTempPath(), "ample-walk-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "walk.amplet"), Song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
                int clicks = 0;
                void Click(string name)
                {
                    ButtonBase button = Buttons(panel).Single(b => AutomationProperties.GetName(b) == name);
                    Assert.True(button.IsEnabled, name);
                    button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    clicks++;
                }

                Click("Record");
                panel.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                panel.Takes.Hear(Played.Off(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                panel.Takes.Pump();
                Assert.StartsWith("Recording", panel.StateText, StringComparison.Ordinal);
                Click("Stop");
                Assert.Matches("^New clip \\+ .+ > new master$", panel.KeepLines.Does);
                panel.ChooseClipOnly(true);
                Assert.Equal(("New clip, not connected", TakeSettings.ConnectOff), (panel.KeepLines.Does, panel.Takes.Settings.Connect));
                panel.ChooseClipOnly(false);
                Click("Keep as new clip");
                Assert.Equal(3, clicks);
                Assert.Contains("midi-clip played-notes", doc.Text, StringComparison.Ordinal);
                Assert.Contains("from played-notes.notes -> notes", doc.Text, StringComparison.Ordinal);
                Assert.Contains("master master", doc.Text, StringComparison.Ordinal);
                doc.Undo();   // one step takes the clip, the sound and the master back
                Assert.Equal(Song, doc.Text);
                Assert.StartsWith("1 note in played-notes.", panel.NoteText, StringComparison.Ordinal);
                panel.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task Who_wants_to_be_asked_is_asked_once_by_Keep_and_not_by_Capture_or_Keep_at_once()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-ask-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "ask.amplet"), Song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
                panel.Takes.Settings.Connect = TakeSettings.ConnectAsk;
                void Record()
                {
                    panel.ToggleRecord();
                    panel.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                    panel.Takes.Hear(Played.Off(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                    panel.ToggleRecord();
                }

                Record();
                Assert.False(panel.IsAsking);
                Assert.Equal(string.Empty, panel.KeepReviewed());
                Assert.True(panel.IsAsking);
                Assert.Equal(Song, doc.Text);
                panel.Answer(clipOnly: true);
                Assert.Contains("midi-clip played-notes", doc.Text, StringComparison.Ordinal);
                Assert.DoesNotContain("master master", doc.Text, StringComparison.Ordinal);
                Assert.Equal(TakeSettings.ConnectAsk, panel.Takes.Settings.Connect);   // the answer was for this take
                doc.Undo();

                panel.Takes.Settings.KeepAtOnce = true;
                Record();
                Assert.False(panel.IsAsking);
                Assert.Contains("master master", doc.Text, StringComparison.Ordinal);
                doc.Undo();

                panel.Takes.Settings.KeepAtOnce = false;
                panel.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 64));
                Assert.True(panel.KeepPlayed());
                Assert.NotEqual(string.Empty, panel.KeepReviewed());   // Capture asks nothing
                Assert.Contains("master master", doc.Text, StringComparison.Ordinal);
                panel.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    private static IEnumerable<ButtonBase> Buttons(DependencyObject from)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(from).OfType<DependencyObject>())
        {
            if (child is ButtonBase button) yield return button;
            foreach (ButtonBase inner in Buttons(child)) yield return inner;
        }
    }

    [Fact]
    public async Task An_instrument_is_chosen_in_the_panel_as_on_the_board_and_the_list_follows_the_song()
    {
        const string text = Song + "\nsynth lead {\n  wave sine\n  from line.notes -> notes\n}\n\nbass low {\n}\n\nreverb room {\n  from lead.audio -> audio\n}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-instruments-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "instruments.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                SongDocument? shown = doc;
                List<string?> chosen = [];
                doc.SelectionChanged += chosen.Add;
                KeyboardPanel panel = new(new KeyboardHost(() => shown) { Router = _ => { } });
                string[] Names() => [.. panel.Instruments.Rows.Select(r => r.Text)];
                string Current() => panel.Instruments.Rows.Single(r => r.Current).Text;
                void Click(string name) => Buttons(panel.Instruments).Single(b => AutomationProperties.GetName(b) == name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

                Assert.Equal(["lead (synth)", "low (bass)", "Own sound…"], Names());   // a clip and an effect are no instruments
                Assert.Equal("Own sound…", Current());
                Click("low (bass)");
                Assert.Equal(("low", "low (bass)"), (doc.ChosenBlock, Current()));
                Assert.Equal(["low"], chosen);   // told once, by the board: Properties and the encoders hear the same
                doc.SelectBlock("line");
                panel.ShowTarget();
                Assert.Equal("lead (synth)", Current());   // a clip plays the instrument it goes to
                doc.SelectBlock("low");

                panel.Opened();   // what is shown follows by itself
                doc.EditSong((song, _) => SongEditResult.Of(song.Replace("bass low", "bass deep", StringComparison.Ordinal)), "Renamed");
                WpfThread.PumpUntil(() => Names().Contains("deep (bass)"), 0, 60_000);
                Assert.DoesNotContain("low (bass)", Names());
                shown = null;
                WpfThread.PumpUntil(() => Names().Length == 1, 0, 60_000);
                Assert.Equal("No instruments", panel.Instruments.EmptyText);
                panel.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task The_instrument_menu_opens_on_the_one_of_now_turns_a_row_grey_when_the_answer_comes_and_closes_with_Esc()
    {
        const string text = Song + "\nsynth lead {\n  wave sine\n}\n\ntracker bells {\n  file bells.ampletracker\n}\n\ndrums beat {\n}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-menu-" + Guid.NewGuid().ToString("N")[..8]);
        using ManualResetEventSlim answer = new();
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "menu.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                doc.SelectBlock("lead");
                int window = Environment.CurrentManagedThreadId;
                bool inWindow = false;
                KeyboardPanel panel = new(new KeyboardHost(() => doc)
                {
                    Router = _ => { },
                    WhyNot = (block, _) =>
                    {
                        inWindow |= Environment.CurrentManagedThreadId == window;
                        answer.Wait(TimeSpan.FromSeconds(60));
                        return block.Type == "tracker" ? "Its plugins run for the song." : null;
                    },
                });
                Window win = new() { Content = panel, ShowActivated = false, Left = -4000, Top = -4000, Width = 700, Height = 300 };
                win.Show();
                try
                {
                    Flyout menu = Buttons(panel).OfType<Flyout>().Single(f => f.ToolTip as string == "What the keys play");
                    menu.IsChecked = true;
                    WpfThread.PumpUntil(() => panel.Instruments.Given is not null, 0, what: "a row that is given the focus");
                    Assert.Equal("lead (synth)", panel.Instruments.Given);
                    if (win.IsActive) Assert.Equal("lead (synth)", panel.Instruments.Focused);   // only a window in front has the focus of Windows
                    Assert.Empty(panel.Instruments.Grey);   // the list does not wait for the module
                    answer.Set();
                    WpfThread.PumpUntil(() => panel.Instruments.Grey.Count > 0, 0, what: "the answer that turns a row grey");
                    Assert.Equal([("bells (tracker)", "Its plugins run for the song.")], panel.Instruments.Grey);   // drums play under the keys, also without a clip
                    Assert.Equal("lead (synth)", panel.Instruments.Given);
                    Assert.False(inWindow);
                    int stopped = 0;
                    bool Esc() => DragEscape.Route(System.Windows.Input.Key.Escape, null, () => ++stopped > 0);
                    Assert.True(menu.IsChecked, "the menu closed by itself");
                    Assert.True(Esc());
                    Assert.Equal(0, stopped);   // the song plays on
                    Assert.False(menu.IsChecked);
                    Assert.Equal("lead", doc.ChosenBlock);   // Esc chooses nothing
                    Assert.True(Esc());
                    Assert.Equal(1, stopped);   // with no menu open it is the Esc of the window again
                }
                finally
                {
                    answer.Set();
                    win.Close();
                    panel.Closed();
                    doc.Close();
                }
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task Keep_writes_into_another_song_with_one_click_and_a_take_by_itself_asks_first()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-other-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument first = new(session, Path.Combine(folder, "first.amplet"), Song), second = new(session, Path.Combine(folder, "second.amplet"), Song), shown = first;
                WpfThread.PumpUntil(() => first.Parsed is not null && second.Parsed is not null, 0, 60_000);
                TakeSession takes = new() { ShownSong = () => shown };
                KeyboardPanel panel = new(new KeyboardHost(() => shown) { Takes = takes, Router = _ => { } });
                takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                panel.Closed();
                takes.Settings.KeepAtOnce = true;
                Assert.True(takes.KeepPlayed());
                shown = second;
                panel.Opened();   // nobody pressed Keep: it asks
                Assert.Equal("This take was played for first.amplet. second.amplet is shown.", panel.NoteText);
                takes.Settings.KeepAtOnce = false;
                Assert.Equal((Song, Song), (first.Text, second.Text));
                Assert.NotNull(takes.Pending);
                Assert.NotEqual(string.Empty, panel.KeepReviewed());   // the button says the song
                Assert.Equal(Song, first.Text);
                Assert.Contains("midi-clip played-notes", second.Text, StringComparison.Ordinal);

                shown = first;
                panel.Closed();
                takes.Settings.KeepAtOnce = true;
                takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 62));
                Assert.True(takes.KeepPlayed());   // from a device, with the panel closed
                Assert.Equal(Song, first.Text);
                panel.Opened();
                Assert.Contains("midi-clip played-notes", first.Text, StringComparison.Ordinal);
                panel.Closed();
                takes.StopPumping();
                first.Close();
                second.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task Knobs_and_notes_are_one_step_of_undo_and_Keep_again_starts_from_the_old_value()
    {
        const string text = Song + "\nsynth lead {\n  cutoff 800 Hz\n}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-knobs-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "knobs.amplet"), text);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
                TakePart played = new(LiveTarget.Melody, "lead", [new TakeNote(4, 1, 60, 100, 0, [])], []);
                // bar 2 and bar 3 of a song in 4/4: beats 4 and 8
                Take take = new([played], 0, 12, 4, 0, 0, 1, true) { Knobs = [new KnobLane("lead", "cutoff", [new KnobPoint(4, 1000, 0), new KnobPoint(8, 2000, 0)])] };
                panel.Takes.Keep(take, [], doc);
                Assert.True(panel.ReopenTake());
                Assert.EndsWith("Curve: cutoff of lead", panel.KeepLines.Does, StringComparison.Ordinal);
                Assert.NotEqual(string.Empty, panel.KeepReviewed());
                Assert.Contains("cutoff auto(1:800 hold, 2:1000, 2.99:1000, 3:2000)", doc.Text, StringComparison.Ordinal);
                Assert.Contains("2:0:1:60:100", doc.Text, StringComparison.Ordinal);   // the take begins in bar 1, the note in bar 2
                Assert.True(panel.ReopenTake());
                panel.ChooseBars(0, 2);   // without bar 3: the old value is put back first
                panel.KeepReviewed();
                Assert.Contains("cutoff auto(1:800 hold, 2:1000)", doc.Text, StringComparison.Ordinal);
                doc.Undo();
                doc.Undo();
                Assert.Equal(text, doc.Text);
                panel.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task A_take_of_melody_and_drums_is_one_step_of_undo_and_can_be_written_again()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-take-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "take.amplet"), Song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                KeyboardPanel window = new(new KeyboardHost(() => doc) { Router = _ => { } });
                window.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                window.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 36, target: LiveTarget.Drums, channel: 10));
                Assert.True(window.KeepPlayed());
                Assert.Equal("played-notes", window.KeepReviewed());
                Assert.Contains("midi-clip drums-notes", doc.Text, StringComparison.Ordinal);
                string written = doc.Text;
                Assert.True(window.ReopenTake());
                window.KeepReviewed();
                Assert.Equal(written, doc.Text);   // the same choice again: the same song, not twice the notes
                doc.Undo();
                Assert.Equal(Song, doc.Text);
                window.Closed();
                doc.Close();
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }
}
