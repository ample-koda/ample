using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What the mouse means on steps and clips, where a new card goes and which keys leave a window: the pure rules, with the tables the web reads too.</summary>
public sealed class RackGesturesTests
{
    private static JsonElement Table(string file)
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", file)));
        return read.RootElement.Clone();
    }

    private static bool Flag(JsonElement one, string name) => one.TryGetProperty(name, out JsonElement v) && v.GetBoolean();

    private static bool Nectar(JsonElement one) => one.GetProperty("scheme").GetString() == "nectar";

    [Fact]
    public void A_drag_draws_what_the_table_says()
    {
        foreach (JsonElement one in Table("rack-gestures.json").GetProperty("paint").EnumerateArray())
        {
            if (one.GetProperty("value").GetString() is not { } value) continue;   // the middle button: the view does not ask
            Assert.Equal(value[0], RackGestures.PaintValue(one.GetProperty("button").GetInt32() == 2, one.GetProperty("first").GetString()![0], Nectar(one)));
        }
    }

    [Fact]
    public void A_click_makes_of_a_step_what_the_table_says()
    {
        foreach (JsonElement one in Table("rack-gestures.json").GetProperty("click").EnumerateArray())
        {
            string does = one.GetProperty("does").GetString()!;
            if (does == "next") continue;   // the AMPLE scheme: the edit itself goes to the next strength
            char first = one.GetProperty("first").GetString()![0], made = RackGestures.ClickValue(first, Flag(one, "shift"), Flag(one, "key"));
            Assert.Equal(does == "nothing" ? first : does[0], made);
        }
    }

    [Fact]
    public void The_right_button_on_a_clip_does_what_the_table_says()
    {
        foreach (JsonElement one in Table("rack-gestures.json").GetProperty("right").EnumerateArray())
        {
            ClipRightClick made = RackGestures.RightClick(Nectar(one), Flag(one, "touch"), Flag(one, "alt"), Flag(one, "onName"), Flag(one, "locked"));
            Assert.Equal(one.GetProperty("does").GetString() == "delete" ? ClipRightClick.Delete : ClipRightClick.Menu, made);
        }
    }

    [Fact]
    public void The_strength_goes_round_and_the_name_never_fills_a_short_clip()
    {
        Assert.Equal("Xox", string.Concat("xXo".Select(c => RackGestures.Strength(c, 1))));
        Assert.Equal('o', RackGestures.Strength('x', -1));
        Assert.True(RackGestures.NameWidth(20) < 20);
        Assert.Equal(60, RackGestures.NameWidth(400));
    }

    [Fact]
    public void A_new_card_lies_on_no_other_card_and_on_the_place_that_was_asked_for_when_it_is_free()
    {
        Size size = new(180, 120);
        Assert.Equal(new Point(100, 100), BoardSpots.Free([], new Point(100, 100), size));
        List<Rect> cards = [];
        for (int i = 0; i < 40; i++)
        {
            Point at = BoardSpots.Free(cards, new Point(100, 100), size);
            Rect card = new(at, size);
            Assert.DoesNotContain(cards, c => c.IntersectsWith(card));
            cards.Add(card);
        }
    }

    [Fact]
    public void A_key_goes_on_to_the_main_window_but_not_from_a_field_or_a_list_that_uses_it() => WpfThread.Run(() =>
    {
        Assert.True(WindowKeys.GoesOn(Key.Space, ModifierKeys.None, null));
        Assert.True(WindowKeys.TakesSpace(new System.Windows.Controls.Primitives.ToggleButton()));   // a click on Loop, then Space: the song plays, Loop stays
        Assert.False(WindowKeys.TakesSpace(new TextBox()));
        Assert.False(WindowKeys.TakesSpace(new ComboBox()));
        Assert.False(WindowKeys.GoesOn(Key.Space, ModifierKeys.None, new TextBox()));
        Assert.False(WindowKeys.GoesOn(Key.F5, ModifierKeys.None, new TextBox()));
        Assert.False(WindowKeys.GoesOn(Key.Space, ModifierKeys.None, new ComboBox()));
        Assert.True(WindowKeys.GoesOn(Key.F6, ModifierKeys.None, new ComboBox()));
        Assert.True(WindowKeys.GoesOn(Key.Z, ModifierKeys.Control, new ListBoxItem()));
    });
}

/// <summary>The strip that plays the sound that was clicked in the Project panel (issue 63): it shows the file, opens no window, and "Play on click" is a choice of the person.</summary>
public sealed class SoundAuditionTests
{
    [Fact]
    public void A_click_shows_the_sound_in_the_strip_without_a_window_and_a_missing_file_says_why() => WpfThread.Run(() =>
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-audition-" + Guid.NewGuid().ToString("N") + ".wav");
        using (NAudio.Wave.WaveFileWriter made = new(file, new NAudio.Wave.WaveFormat(44100, 16, 1))) made.Write(new byte[8820], 0, 8820);
        StudioBehaviour.Attach(new StudioSettings());
        try
        {
            StudioBehaviour.Set("sound.play", "off");   // no sound device is needed for this
            int windows = Application.Current.Windows.Count;
            SoundAudition strip = new();
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
            strip.Choose(file);
            Assert.Equal(Visibility.Visible, strip.Visibility);
            Assert.Equal(file, strip.File);
            Assert.Equal(windows, Application.Current.Windows.Count);
            string? said = null;
            strip.Problem += line => said = line;
            StudioBehaviour.Set("sound.play", "on");
            strip.Choose(file + ".gone.wav");
            WpfThread.PumpUntil(() => said is not null, 0, 30_000);
            Assert.Contains("cannot be played", said, StringComparison.Ordinal);
            strip.Clear();
            Assert.Null(strip.File);
        }
        finally
        {
            StudioBehaviour.Attach(null);
            File.Delete(file);
        }
    });
}

/// <summary>A sound that is dropped on the Playlist: the view says the file, the bar and the line, and refuses what is no clip (issues 2 and 53).</summary>
public sealed class PlaylistDropTests
{
    [Fact]
    public void A_list_of_files_is_dropped_on_its_bar_and_a_text_file_says_why_not() => WpfThread.Run(() =>
    {
        PlaylistView view = new() { Width = 900, Height = 300 };
        view.Measure(new Size(900, 300));
        view.Arrange(new Rect(0, 0, 900, 300));
        List<(string Path, int Bar, PlaylistLine? Line, bool Alone)> dropped = [];
        view.FileDropped += (path, bar, line, alone) => dropped.Add((path, bar, line, alone));
        double x = Enumerable.Range(0, 900).First(at => view.DropBar(at) == 5);
        Drop(view, new Point(x, 200), DragDropKeyStates.None, "a.wav", "b.wav");
        Drop(view, new Point(x, 200), DragDropKeyStates.AltKey, "a.wav");
        Assert.Equal([("a.wav", 5, null, false), ("a.wav", 5, null, true)], dropped);
        Assert.NotNull(PlaylistView.WhyNot("notes.txt"));
        Assert.Null(PlaylistView.WhyNot("a.wav"));
    });

    // WPF has no public way to make the arguments of a drop
    private static void Drop(UIElement target, Point at, DragDropKeyStates keys, params string[] files)
    {
        System.Reflection.ConstructorInfo make = typeof(DragEventArgs).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Single();
        DragEventArgs e = (DragEventArgs)make.Invoke([new DataObject(DataFormats.FileDrop, files), keys, DragDropEffects.Copy, target, at]);
        e.RoutedEvent = DragDrop.DropEvent;
        target.RaiseEvent(e);
    }
}

/// <summary>The rows of the channel rack of a whole song: the same as in the web (spec-tests/nectar/rack-rows.json).</summary>
public sealed class ChannelRackSongTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec);

    private static IReadOnlyList<RackRow> Rows(string song)
    {
        AmpleDocument doc = Parse(song);
        return ChannelRackSong.Rows(doc, Spec, PlaylistModel.Derive(doc, Spec), b => EmbeddedSequence.Read(song, b.Line));
    }

    private static string Said(RackRow r)
    {
        string mixer = r.Mixer is { } m && !r.Inside ? $" {m.Block}:{m.Lane}" : string.Empty;
        string steps = r.Steps is { } s ? " " + string.Concat(s.Select(c => c.Value)) : r.Kind == RackRowKind.Channel ? " " + r.Text : string.Empty;
        return r.Kind.ToString().ToLowerInvariant() + " " + r.Name + mixer + steps + (r.Clip is { } clip ? " " + clip : string.Empty);
    }

    [Fact]
    public void A_sound_that_is_dropped_becomes_what_the_table_says()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "rack-drop.json")));
        foreach (JsonElement one in read.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = one.GetProperty("name").GetString()!;
            List<RackRow> rows =
            [
                .. one.GetProperty("rows").EnumerateArray().Select(r => new RackRow(Enum.Parse<RackRowKind>(r[0].GetString()!, ignoreCase: true), r[2].GetString()!, r[3].GetString()!,
                    r[1].GetString()!)
                {
                    Steps = r.GetArrayLength() > 4 && r[4].GetString() == "drum" ? [new RackCell(0, 0, '.')] : null,
                }),
            ];
            int on = one.GetProperty("on").GetInt32();
            (bool replace, string? block, string? why) = ChannelRackSong.DropOf(rows, on < 0 ? null : rows[on], one.GetProperty("path").GetString()!);
            if (one.TryGetProperty("why", out _))
            {
                Assert.True(why is { Length: > 0 }, name);
                continue;
            }

            Assert.Equal((name, one.GetProperty("kind").GetString() == "replace", one.GetProperty("block").GetString(), (string?)null), (name, replace, block, why));
        }
    }

    [Fact]
    public void A_file_for_a_voice_takes_the_place_of_the_one_it_had()
    {
        Assert.Equal("kick:samples/kit/a", ChannelRackSong.WithMapEntry(null, "kick", "samples/kit/a.wav"));
        Assert.Equal("snare:x/y;kick:samples/b", ChannelRackSong.WithMapEntry("\"kick:samples/kit/a;snare:x/y\"", "kick", "samples/b.wav"));
        Assert.Null(ChannelRackSong.WithMapEntry(null, "kick", "loose.wav"));
    }

    [Fact]
    public void The_rows_are_those_of_the_table()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "rack-rows.json")));
        foreach (JsonElement one in read.RootElement.GetProperty("cases").EnumerateArray())
        {
            string song = string.Join('\n', one.GetProperty("song").EnumerateArray().Select(l => l.GetString()));
            string wanted = string.Join('\n', one.GetProperty("rows").EnumerateArray().Select(l => l.GetString()));
            Assert.Equal(one.GetProperty("name").GetString() + "\n" + wanted, one.GetProperty("name").GetString() + "\n" + string.Join('\n', Rows(song).Select(Said)));
        }
    }

    [Fact]
    public void A_channel_that_has_no_sound_yet_says_so_on_its_row()
    {
        const string Song = "composition \"r\" { ample 4  tempo 120  master-seed 1 }\nsequencer sq at 1 for 4 {\n  sequence {\n    sequencer 1\n    channel new drum\n"
            + "    channel kick drum sample=k.wav\n    channel hum loop\n    channel lead notes\n    pattern a bars=1\n      new x...\n  }\n}\n";
        Assert.Equal(["new has no sample yet, so it is silent.", null, "hum has no file yet, so it is silent.", null], Rows(Song).Where(r => r.Kind == RackRowKind.Channel).Select(r => r.NoSound));
    }

    [Fact]
    public void A_big_song_draws_only_the_rows_in_view()
    {
        Assert.Equal((0, 18), ChannelRackSong.Visible(2000, 28, 0, 280));
        (int first, int last) = ChannelRackSong.Visible(2000, 28, 28_000, 280);
        Assert.Equal((992, 1018), (first, last));
        Assert.Equal((0, 0), ChannelRackSong.Visible(0, 28, 0, 280));
    }

    [Fact]
    public void One_other_step_leaves_the_rest_of_the_voices_and_their_options()
    {
        (IReadOnlyList<DrumVoice> voices, _, _) = StepPatterns.ParseDrums("kick:x...@l-3 snare:....x.......x...@p5", 16);
        string made = StepPatterns.FormatDrums(ChannelRackSong.WithSteps(voices, 0, [2], 'X', 16));
        Assert.Equal("kick:x.X.x...x...x...@l-3 snare:....x.......x...@p5", made);   // the short voice is written out over the bar as it plays
    }
}
