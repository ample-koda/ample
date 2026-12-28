using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>Working in the pattern of the tracker: keys, blocks, orders and channels. Each change is one step of Undo.</summary>
[Collection("Tracker editor (shared settings)")]
public sealed class TrackerGridUiTests
{
    private static readonly byte C4 = (byte)CellCodec.NoteOf("C-4"), D4 = (byte)CellCodec.NoteOf("D-4"), E4 = (byte)CellCodec.NoteOf("E-4"), C5 = (byte)CellCodec.NoteOf("C-5");

    [Fact, Trait("Tracker", "S-UI-18")]
    public void A_bar_goes_in_with_keys_alone_on_another_octave_and_step() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(0, 4);
        rig.Press("z", "x", "c");
        Assert.Equal([C4, D4, E4], Enumerable.Range(0, 3).Select(r => rig.Cell(r, 4).Note));
        Assert.Equal(1, rig.Cell(0, 4).Instrument);
        Assert.Equal(3, rig.View.Controller.Grid.Row);
        rig.View.Do("octave-up");
        rig.View.Do("step-up");
        rig.Idle();
        rig.Press("z", "z");
        Assert.Equal(C5, rig.Cell(3, 4).Note);
        Assert.Equal(C5, rig.Cell(5, 4).Note);
        Assert.True(rig.Cell(4, 4).IsEmpty);
        rig.OneStep(() => rig.Press("z"));
    });

    [Fact, Trait("Tracker", "S-UI-19")]
    public void Digits_fill_a_number_and_a_wrong_letter_leaves_the_cell_and_says_why() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(0, 1, TrackerColumn.Instrument);
        rig.Press("0");   // each digit is a step of Undo
        rig.OneStep(() => rig.Press("3"));
        Assert.Equal(3, rig.Cell(0, 1).Instrument);
        rig.At(0, 1, TrackerColumn.Effect);
        string before = rig.Text;
        rig.Press("9");   // no letter of an effect of this format
        Assert.Equal(before, rig.Text);
        Assert.NotEmpty(rig.View.StatusText);
        rig.OneStep(() => rig.Press("a"));
        Assert.NotEqual(TrackerEffect.None, rig.Cell(0, 1).Effect);
    });

    [Fact, Trait("Tracker", "S-UI-20")]
    public void Off_clear_and_an_inserted_row_do_what_they_say() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(1, 1);
        rig.OneStep(() => rig.Press("1"));
        Assert.Equal("===", CellCodec.NoteName(rig.Cell(1, 1).Note));
        rig.At(1, 1);
        rig.OneStep(() => rig.Press("Delete"));
        Assert.True(rig.Cell(1, 1).IsEmpty);
        rig.At(0, 1);
        rig.OneStep(() => rig.Press("Insert"));
        Assert.True(rig.Cell(0, 1).IsEmpty);
        Assert.Equal(C5, rig.Cell(1, 1).Note);
        Assert.Equal(C4, rig.Cell(0, 2).Note);   // the other channel stands still
    });

    [Fact, Trait("Tracker", "S-UI-23")]
    public void A_block_is_cut_and_pasted_and_a_mix_paste_fills_only_what_is_empty() => TrackerStudioRig.File("tiny", rig =>
    {
        string? clip = null;
        rig.View.ClipboardWritten = text => clip = text;
        rig.View.ClipboardGiven = () => clip;
        rig.At(0, 1);
        rig.Press("Shift+Down", "Shift+Down", "Shift+Down", "Shift+Down");
        rig.OneStep(() => rig.Press("Ctrl+x"));
        Assert.Equal((TrackerNote.None, TrackerNote.None), (rig.Cell(0, 1).Note, rig.Cell(4, 1).Note));
        Assert.Equal(1, rig.Cell(0, 1).Instrument);   // only the column that was selected
        rig.At(8, 4);
        rig.OneStep(() => rig.Press("Ctrl+v"));
        Assert.Equal(C5, rig.Cell(8, 4).Note);
        Assert.Equal(C5, rig.Cell(12, 4).Note);
        rig.At(0, 2);
        rig.OneStep(() => rig.Press("Ctrl+Shift+v"));
        Assert.Equal(C4, rig.Cell(0, 2).Note);   // it had a note
        Assert.Equal(C5, rig.Cell(4, 2).Note);
    });

    [Fact, Trait("Tracker", "S-UI-24")]
    public void The_clipboard_of_OpenMPT_goes_both_ways() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.View.ClipboardGiven = () => "ModPlug Tracker  IT\r\n|D-501v64...\r\n|...........\r\n";
        rig.At(2, 4);
        rig.OneStep(() => rig.Press("Ctrl+v"));
        Assert.Equal((byte)CellCodec.NoteOf("D-5"), rig.Cell(2, 4).Note);
        string mine = TrackerClipboard.CopyForOpenMpt(rig.View.Controller.Grid with { Selection = new TrackerSelection(0, 0, 1, TrackerColumn.Note, 0, 1, TrackerColumn.Param) }, rig.Module);
        Assert.StartsWith("ModPlug Tracker  IT", mine, StringComparison.Ordinal);
        Assert.Contains("|C-501v64", mine, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-25")]
    public void A_selection_goes_up_blends_and_shrinks() => TrackerStudioRig.File("tiny", rig =>
    {
        Select(rig, 0, 12, 1);
        rig.OneStep(() => rig.Press("Ctrl+Up"));
        Assert.Equal(C5 + 1, rig.Cell(0, 1).Note);
        Assert.Equal(C5 + 1, rig.Cell(12, 1).Note);
        Assert.Equal(C4, rig.Cell(0, 2).Note);
        rig.At(12, 1, TrackerColumn.Volume);
        rig.Press("v", "1", "6");
        Select(rig, 0, 12, 1, TrackerColumn.Volume);
        rig.OneStep(() => rig.Press("Ctrl+j"));
        // 64 at row 0 and 16 at row 12 is 4 less a row
        Assert.Equal((64, 60, 40, 16), (Loud(0), Loud(1), Loud(6), Loud(12)));
        int Loud(int row) => rig.Cell(row, 1).Volume;
        Select(rig, 0, 15, 1);
        rig.OneStep(() => Assert.True(Ask(rig, "shrink")));
        Assert.Equal(C5 + 1, rig.Cell(2, 1).Note);   // it was on row 4
    });

    [Fact, Trait("Tracker", "S-UI-26")]
    public void Replacing_an_instrument_says_how_often() => TrackerStudioRig.File("tiny", rig =>
    {
        TrackerFindWindow window = new(rig.View);
        window.Set(["", "1", "", ""], ["", "2", "", ""], 1);
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(window.ReplaceAsync())));
        Assert.Equal(2, rig.Cell(0, 1).Instrument);
        Assert.Equal("Changed 4 cells.", window.Said);
        window.Close();
    });

    [Fact, Trait("Tracker", "S-UI-27")]
    public void Ten_edits_are_ten_steps_back_and_ten_forth() => TrackerStudioRig.File("tiny", rig =>
    {
        List<string> texts = [rig.Text];
        rig.At(0, 4);
        for (int i = 0; i < 10; i++)
        {
            rig.Press("zxcvbnmzxc"[i].ToString());
            texts.Add(rig.Text);
        }

        Assert.Equal(11, texts.Distinct().Count());
        for (int i = 9; i >= 0; i--)
        {
            rig.View.Controller.Host.Undo!();
            Assert.Equal(texts[i], rig.Text);
        }

        for (int i = 1; i <= 10; i++)
        {
            rig.View.Controller.Host.Redo!();
            Assert.Equal(texts[i], rig.Text);
        }
    });

    [Fact, Trait("Tracker", "S-UI-28")]
    public void Another_key_scheme_and_a_key_of_ones_own_are_kept_and_the_keys_of_the_window_stay()
    {
        TrackerEditorSettings before = TrackerEditorSettings.Shared;
        try
        {
            TrackerEditorSettings own = new() { Scheme = "it" };
            Assert.Null(own.TrySet("play-here", "Ctrl+P"));
            Assert.NotNull(own.TrySet("play-here", "Tab"));
            Assert.NotNull(own.TrySet("play-here", "Escape"));
            string json = System.Text.Json.JsonSerializer.Serialize(own);
            TrackerEditorSettings.Use(System.Text.Json.JsonSerializer.Deserialize<TrackerEditorSettings>(json)!);
            Assert.Equal("it", TrackerEditorSettings.Shared.Scheme);
            TrackerStudioRig.File("tiny", rig =>
            {
                rig.At(1, 1);
                rig.Press("1");   // note cut in the scheme of IT
                Assert.Equal("^^^", CellCodec.NoteName(rig.Cell(1, 1).Note));
                Assert.Equal("play-here", TrackerKeys.Meaning(new TrackerChord("KeyP", "p", Ctrl: true), "it", TrackerColumn.Note, TrackerEditorSettings.Shared.Keys).Command);
                Assert.False(TrackerKeys.Owns(new TrackerChord("Escape", "Escape"), "it", TrackerColumn.Note, TrackerEditorSettings.Shared.Keys));
                rig.Press("Tab");
                Assert.Equal(2, rig.View.Controller.Grid.Channel);
            });
        }
        finally
        {
            TrackerEditorSettings.Use(before);
        }
    }

    [Fact, Trait("Tracker", "S-UI-30")]
    public void Patterns_are_added_copied_resized_and_deleted_and_a_loss_is_asked_first() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.OneStep(() => Assert.True(Ask(rig, "pattern-add", ("rows", "32"))));
        Assert.Equal(32, rig.Module.Patterns[1].Rows);
        rig.At(0, 1);
        rig.OneStep(() => Assert.True(Ask(rig, "pattern-duplicate")));
        Assert.Equal(3, rig.Module.Patterns.Length);
        rig.View.Controller.Set(g => g with { Pattern = 0, Row = 0 });
        int asked = 0;
        rig.View.Asked = (_, _) => ++asked;   // the second answer: Cancel
        string before = rig.Text;
        Assert.False(Ask(rig, "pattern-resize", ("rows", "8")));
        Assert.Equal((1, before), (asked, rig.Text));
        rig.View.Asked = (_, _) => 0;
        rig.OneStep(() => Assert.True(Ask(rig, "pattern-resize", ("rows", "8"))));
        Assert.Equal(8, rig.Module.Patterns[0].Rows);
        rig.View.Controller.Set(g => g with { Pattern = 1, Row = 0 });
        Assert.Contains("rows 32", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => Assert.True(Ask(rig, "pattern-delete")));
        Assert.DoesNotContain("rows 32", rig.Text, StringComparison.Ordinal);
        Assert.Equal(3, rig.Module.Patterns.Length);   // the number of a pattern in the middle stays free, so the last one keeps its own
    });

    [Fact, Trait("Tracker", "S-UI-31"), Trait("Tracker", "U-17")]
    public void Orders_move_double_and_get_their_own_pattern() => TrackerStudioRig.File("two", rig =>
    {
        rig.OneStep(() => rig.Do(new TrackerEditCommand.OrderMove(0, 1)));
        Assert.Equal([1, 0], rig.Module.Sequences[0].Orders.Select(o => (int)o));
        rig.OneStep(() => Assert.True(Ask(rig, "order-duplicate", 1)));
        Assert.Equal([1, 0, 0], rig.Module.Sequences[0].Orders.Select(o => (int)o));
        rig.OneStep(() => Assert.True(Ask(rig, "make-unique", 2)));
        Assert.Equal([1, 0, 2], rig.Module.Sequences[0].Orders.Select(o => (int)o));
        rig.OneStep(() => Assert.True(Ask(rig, "sequence-add", ("name", "Boss"))));
        Assert.Equal("Boss", rig.Module.Sequences[1].Name);
    });

    [Fact, Trait("Tracker", "S-UI-32")]
    public void A_channel_is_added_named_moved_and_deleted_and_the_lanes_follow() => TrackerStudioRig.Block("tiny", rig =>
    {
        rig.View.Controller.Host.SetBlock!([("lanes", "lane1=2 lane2=3")], "lanes");
        rig.View.Controller.Refresh();
        rig.Idle();
        rig.OneStep(() => rig.Do(new TrackerEditCommand.ChannelMove(1, 3)));
        Assert.Contains("lanes lane1=1 lane2=2", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.ChannelAdd(null, "Pad")));
        Assert.Equal("Pad", rig.Module.Channels[4].Name);
        rig.OneStep(() => rig.Do(new TrackerEditCommand.ChannelDelete(1)));
        Assert.Contains("lane2=1", rig.Text, StringComparison.Ordinal);
        Assert.Equal(4, rig.Module.Channels.Length);
    });

    [Fact, Trait("Tracker", "S-UI-33")]
    public void Tempo_beats_and_swing_are_values_of_the_song_panel_and_the_grid_shows_the_beats() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.OneStep(() => Field(rig, "Song", "rows-per-beat", "3"));
        Assert.Equal(3, rig.Module.Profile.RowsPerBeat);
        int[] beats = [.. Enumerable.Range(0, 10).Where(r => TrackerGridModel.Accent(rig.Module, 0, r) > 0)];
        Assert.Equal([0, 3, 6, 9], beats);
        rig.OneStep(() => Field(rig, "Song", "tempo", "140"));
        Assert.Contains("tempo 140", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-34")]
    public void A_pattern_of_another_module_comes_with_its_instrument_and_its_sample_file() => TrackerStudioRig.File("tiny", rig =>
    {
        string other = System.IO.Path.Combine(rig.Root, "trackers", "two.ampletracker");
        System.IO.File.WriteAllText(other, TrackerSongs.Text("two"));
        rig.View.Answered = (_, start) => new Dictionary<string, string>(start) { ["patterns"] = "1" };
        rig.View.Asked = (_, _) => 0;
        rig.OneStep(() => Assert.True(TrackerStudioRig.Wait(rig.View.TakeFromAsync(other))));
        Assert.Equal(2, rig.Module.Patterns.Length);
        Assert.Equal(6, rig.Module.Samples.Length);
        Assert.Equal(4, rig.Cell(0, 1, 1).Instrument);
        Assert.All(rig.Module.Samples.Skip(3), s => Assert.False(s.Missing));
    });

    [Fact, Trait("Tracker", "S-UI-35")]
    public void Clean_up_takes_only_what_nothing_uses() => TrackerStudioRig.File("two", rig =>
    {
        rig.Do(new TrackerEditCommand.PatternAdd(16, "Idle"));
        rig.OneStep(() => Assert.True(Ask(rig, "clean-up")));
        Assert.Equal(2, rig.Module.Patterns.Length);
        Assert.Equal(3, rig.Module.Samples.Length);
    });

    [Fact, Trait("Tracker", "S-UI-56")]
    public void Every_command_of_the_grid_is_in_the_key_table_and_no_key_catches_a_person() => TrackerStudioRig.File("tiny", rig =>
    {
        foreach (string scheme in TrackerKeys.Schemes)
        {
            Assert.Empty(TrackerKeys.Clashes(scheme));
            Assert.False(TrackerKeys.Owns(new TrackerChord("Escape", "Escape"), scheme, TrackerColumn.Note));
            Assert.Contains(TrackerKeys.Rows, r => r.Id == "area-next" && TrackerKeys.KeysOf(r, scheme).Length > 0);
        }

        Assert.True(TrackerKeys.Rows.Length >= 60);
        string[] own = ["copy", "cut", "paste", "paste-mix", "paste-insert", "paste-overflow", "amplify", "find", "go-to", "effect-help", "area-next", "area-previous"];
        string[] sound = ["play-row", "play-row-note", "play-here", "play-pattern", "stop", "mute", "solo"];
        foreach (TrackerKeyRow row in TrackerKeys.Rows.Where(r => !own.Contains(r.Id) && !sound.Contains(r.Id)))
        {
            Assert.NotNull(TrackerActions.Do(row.Id, rig.View.Controller.Grid, rig.Module));
        }
    });

    [Fact, Trait("Tracker", "S-UI-57")]
    public void A_screen_reader_hears_the_whole_cell_under_the_cursor() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(4, 1);
        string spoken = rig.View.Controller.Grid.Spoken(rig.Module);
        Assert.Contains("4", spoken, StringComparison.Ordinal);
        Assert.Contains("C", spoken, StringComparison.Ordinal);
        System.Windows.Automation.Peers.AutomationPeer peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(rig.View.Grid);
        Assert.NotNull(peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Grid));
        for (int i = 0; i < 50; i++) rig.View.Do("down");
        rig.Idle();
        Assert.InRange(rig.View.Controller.Grid.Row, 0, 15);
    });

    [Theory]
    [InlineData("Play song")]
    [InlineData("Play pattern")]
    [InlineData("Play from here")]
    [InlineData("Stop")]
    [InlineData("Record")]
    [InlineData("Follow")]
    public void After_a_click_on_the_transport_the_note_keys_go_to_the_pattern_and_after_a_key_they_stay(string name) => TrackerStudioRig.File("tiny", rig =>
    {
        Window window = new() { Content = rig.View, Width = 900, Height = 600, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.Activate();
            ButtonBase button = TrackerStudioRig.Named<ButtonBase>(rig.View, name);
            Assert.True(button.Focus());

            // the end of a click with the mouse; the button took the focus at its begin
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
            Assert.Same(rig.View.Grid, Keyboard.FocusedElement);

            // Space on a button is a click too, but whoever is there with the keyboard goes on from there
            Assert.True(button.Focus());
            int clicks = 0;
            button.Click += (_, _) => clicks++;
            foreach (RoutedEvent way in (RoutedEvent[])[Keyboard.KeyDownEvent, Keyboard.KeyUpEvent])
            {
                InputManager.Current.ProcessInput(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(button)!, Environment.TickCount, Key.Space)
                {
                    RoutedEvent = way,
                });
            }

            Assert.Equal(1, clicks);
            Assert.Same(button, Keyboard.FocusedElement);
            rig.Idle();
        }
        finally
        {
            window.Close();
        }
    });

    private static void Select(TrackerStudioRig rig, int from, int to, int channel, TrackerColumn column = TrackerColumn.Note)
    {
        TrackerColumn last = column == TrackerColumn.Note ? TrackerColumn.Param : column;
        rig.View.Controller.Set(g => g with { Row = from, Channel = channel, Column = column, Selection = new TrackerSelection(g.Pattern, from, channel, column, to, channel, last) });
    }

    private static bool Ask(TrackerStudioRig rig, string op, params (string Name, string Value)[] values) => Ask(rig, op, null, values);

    private static bool Ask(TrackerStudioRig rig, string op, int? order, params (string Name, string Value)[] values)
    {
        rig.View.Answered = (_, start) =>
        {
            Dictionary<string, string> given = new(start, StringComparer.Ordinal);
            foreach ((string name, string value) in values) given[name] = value;
            return given;
        };
        bool changed = TrackerStudioRig.Wait(rig.View.AskAsync(op, null, order));
        rig.Idle();
        return changed;
    }

    private static void Field(TrackerStudioRig rig, string place, string field, string value)
    {
        TrackerEditCommand? command = TrackerCommands.SetValue(rig.Module, place.ToLowerInvariant(), 1, field, value, out string? problem);
        Assert.Null(problem);
        rig.Do(command!);
    }
}

/// <summary>The tests that read or change the shared settings of the tracker editor run one after the other.</summary>
[CollectionDefinition("Tracker editor (shared settings)")]
public sealed class TrackerEditorRunsAlone;
