using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.Tracker;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The tracker and the song around it: opening a module, taking it in, its place, its lanes, its instruments, and writing it out.</summary>
[Collection("Tracker editor (shared settings)")]
public sealed class TrackerSongUiTests
{
    private const string Mixer = "composition \"host\" { ample 4  tempo 125  master-seed 1 }\n\nmixer mix {\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact, Trait("Tracker", "S-UI-01"), Trait("Tracker", "S-UI-04"), Trait("Tracker", "S-UI-47")]
    public void The_question_about_a_dropped_module_says_what_it_holds_and_gives_each_choice() => TrackerStudioRig.Run([], rig =>
    {
        byte[] bytes = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        (_, TrackerFacts facts) = TrackerFacts.Read("tiny.it", null, bytes, CancellationToken.None);
        TrackerImportWindow window = new("tiny.it", facts, "song.amplet");
        try
        {
            Assert.Equal(TrackerImportMode.Original, window.Chosen.Options.Mode);
            Assert.False(window.Chosen.NewSong);
            foreach ((string name, TrackerImportMode mode) in new[]
            {
                ("Make it editable", TrackerImportMode.Edit), ("Turn it into AMPLE tracks", TrackerImportMode.Tracks), ("Inspect only", TrackerImportMode.Inspect),
                ("Play the original", TrackerImportMode.Original),
            })
            {
                TrackerStudioRig.Named<RadioButton>(window, name).IsChecked = true;
                Assert.Equal(mode, window.Chosen.Options.Mode);
            }

            Assert.Contains(TrackerImportWindow.Describe("tiny.it", facts), l => l.Contains(facts.Format, StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact, Trait("Tracker", "S-UI-02"), Trait("Tracker", "S-UI-54")]
    public void A_module_that_is_only_looked_at_asks_once_and_is_never_written() => TrackerStudioRig.Run([], rig =>
    {
        byte[] bytes = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        Directory.CreateDirectory(Path.Combine(rig.Root, "trackers"));
        string file = Path.Combine(rig.Root, "trackers", "my.it");
        File.WriteAllBytes(file, bytes);
        string[] before = Directory.GetFiles(rig.Root, "*", SearchOption.AllDirectories);
        int made = 0;
        TrackerModuleDocument tab = new(rig.Session, file, () =>
        {
            made++;
            return Task.CompletedTask;
        }, rig.Output);
        try
        {
            WpfThread.PumpUntil(() => tab.View.Controller.Module is not null, leastMs: 0);
            Assert.False(tab.View.Controller.Editable);
            TrackerStudioRig.Wait(tab.View.PlaySongAsync());
            Assert.True(tab.View.Playing);
            tab.View.Stop();
            int asked = 0;
            tab.View.Asked = (_, _) => ++asked;   // Cancel
            tab.View.Controller.Set(g => g with { Record = true });
            foreach (string key in (string[])["z", "x"])
            {
                tab.View.Grid.Press(new TrackerChord("Key" + key.ToUpperInvariant(), key));
                WpfThread.PumpUntil(() => asked > 0, leastMs: 0);
            }

            WpfThread.PumpUntil(() => true, leastMs: 50);
            Assert.Equal((1, 0), (asked, made));
            Assert.Equal(bytes, File.ReadAllBytes(file));
            Assert.Equal(before.Order(), Directory.GetFiles(rig.Root, "*", SearchOption.AllDirectories).Order());
        }
        finally
        {
            tab.Close();
        }
    });

    [Fact, Trait("Tracker", "S-UI-54")]
    public void Make_it_editable_lets_the_block_play_a_text_and_leaves_the_module() => TrackerStudioRig.Run([], rig =>
    {
        byte[] bytes = TrackerSongs.ModuleFile(s => s.Format == TrackerFormat.It);
        TrackerImportSource source = TrackerFacts.Read("my.it", null, bytes, CancellationToken.None).Source;
        TrackerImportResult made = new TrackerImporter(rig.Session.Parse, rig.Session.Spec).Import(
            source, new TrackerImportOptions(), Mixer, wanted => TrackerNewFiles.Free(rig.Root, wanted), CancellationToken.None);
        Assert.Null(TrackerNewFiles.Write(rig.Root, made.Files));
        File.WriteAllText(rig.Session.FirstSong, made.Song!);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, made.Song!);
        try
        {
            TrackerStudioRig.Wait(song.MakeTrackerEditableAsync(made.Blocks[0], inline: false));
            Assert.Contains(".ampletracker", song.Text, StringComparison.Ordinal);
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(rig.Root, made.Files[0].Path)));
            string after = song.Text;
            song.Undo();
            Assert.Equal(made.Song, song.Text);
            song.Redo();
            Assert.Equal(after, song.Text);
        }
        finally
        {
            song.Close();
        }
    });

    [Fact, Trait("Tracker", "S-UI-05"), Trait("Tracker", "S-UI-06"), Trait("Tracker", "S-UI-10")]
    public void Where_it_starts_how_long_it_plays_and_a_second_part_are_lines_of_the_block() => TrackerStudioRig.Block("two", rig =>
    {
        Action<IReadOnlyList<(string Name, string Value)>, string> set = rig.View.Controller.Host.SetBlock!;
        rig.OneStep(() => set([("start", "1:0")], "Start here"));
        Assert.Equal(1, Played(rig).Options.StartOrder);
        rig.OneStep(() => set([("start", ""), ("end", "loop")], "Loop"));
        Assert.Contains("end loop", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => set([("end", ""), ("placements", "restart")], "Restart"));
        Assert.Contains("placements restart", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-08")]
    public void A_missing_sample_is_named_and_a_file_takes_its_place() => TrackerStudioRig.File("tiny", rig =>
    {
        File.Delete(Path.Combine(rig.Root, "trackers", "samples", "tick.wav"));
        Assert.True(rig.View.Controller.Host.Write!(rig.Text, rig.Text + "\n", "a line"));
        rig.View.Controller.Refresh();
        rig.Idle();
        Assert.Contains(rig.View.Controller.Document!.Load.Loaded!.Missing, m => m.Sample == 3);
        string outside = Path.Combine(rig.Folder, "other.wav");
        File.Copy(Path.Combine(TrackerSongs.Folder, "samples", "kick.wav"), outside);
        string path = TrackerStudioRig.Wait(rig.View.TakeAsync(outside))!;
        rig.OneStep(() => rig.Do(new TrackerEditCommand.SampleReplace(3, path)));
        Assert.Empty(rig.View.Controller.Document!.Load.Loaded!.Missing);
    });

    [Fact, Trait("Tracker", "S-UI-11")]
    public void The_song_takes_the_tempo_of_the_module() => TrackerStudioRig.Block("tiny", rig =>
    {
        rig.Do(new TrackerEditCommand.SequenceSet(0, Tempo: 140));
        rig.OneStep(() => TrackerStudioRig.Wait(rig.Song!.TakeTrackerTempoAsync("t")));
        Assert.Matches("composition .*tempo 140", rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-12")]
    public void A_dial_that_shows_the_value_of_before_never_writes_it_back() => TrackerStudioRig.Run([], rig =>
    {
        List<int> written = [];
        TrackerDial dial = new("Pan", 0, 256, v =>
        {
            written.Add(v);
            return Task.FromResult(true);
        });
        dial.Show(128);
        dial.Show(300);
        Assert.Equal(300, dial.Value);
        Assert.Equal(OptionFade.FadedOpacity, dial.Opacity);
        Assert.Empty(written);
    });

    [Fact]
    public void A_midi_control_turns_a_dial_and_it_is_written_once_when_it_rests() => TrackerStudioRig.Run([], rig =>
    {
        List<string> written = [];
        bool takes = true;
        TrackerDial dial = new("Volume", 0, 64, _ => Task.FromResult(false));
        Func<int, Task<bool>> Of(string subject) => v =>
        {
            written.Add($"{subject} {v}");
            return Task.FromResult(takes);
        };
        dial.Learn(new LearnTarget("song", "one"), null, Of("one"));
        KnobControl knob = (KnobControl)dial.Children[0];
        LearnSpot spot = LearnSpot.Of(knob)!;
        dial.Show(32);
        Assert.Equal(0.5, spot.Place);
        Assert.True(spot.Drive(0.25));
        Assert.True(spot.Drive(0.755));
        dial.Show(16);   // the module has another value meanwhile: the hand goes on
        Assert.Equal((0.755, 0.755), (spot.Place, knob.Position));
        Assert.Empty(written);
        spot.Land();
        Assert.Equal(["one 48"], written);
        Assert.Equal(0.755, spot.Place);   // until the module has it
        dial.Show(48);
        Assert.Equal(0.75, spot.Place);

        takes = false;
        spot.Drive(0);
        spot.Land();
        Assert.Equal((0.75, 0.75), (spot.Place, knob.Position));   // refused: the value of the module is back

        spot.Drive(1);
        dial.Learn(new LearnTarget("song", "two"), null, Of("two"));   // another subject: what was turned belongs to the first
        Assert.Equal("one 64", written[^1]);
        dial.FollowsCurve = true;
        Assert.False(spot.Drive(0.5));
        Assert.Equal(3, written.Count);
    });

    [Fact]
    public void The_dials_and_switches_of_a_channel_learn_and_a_turn_is_one_step_back() => TrackerStudioRig.File("tiny", rig =>
    {
        LearnSpot Spot<T>(string name)
            where T : FrameworkElement => LearnSpot.Of(TrackerStudioRig.Named<T>(rig.View, name))!;
        Lay(rig);
        LearnSpot volume = Spot<KnobControl>("Channel 1 volume");
        Assert.Equal((rig.View.Controller.Host.Path, "channel 1 volume"), (volume.Target.Block, volume.Target.Name));
        rig.OneStep(() =>
        {
            volume.Drive(0.25);
            volume.Drive(0.5);
            volume.Land();
        });
        Assert.Equal(32, rig.Module.Channels[0].Volume);
        LearnSpot mute = Spot<System.Windows.Controls.Primitives.ToggleButton>("Mute channel 1");
        string before = rig.Text;
        Assert.True(mute.IsSwitch);
        mute.Drive(1);
        Assert.True(rig.View.IsSilent(1));
        mute.Drive(1);   // it is on already
        Assert.True(rig.View.IsSilent(1));
        mute.Drive(0);
        Assert.False(rig.View.IsSilent(1));
        Assert.Equal(before, rig.Text);   // for the ear alone
    });

    [Fact]
    public void A_dial_of_a_block_writes_its_option_and_leaves_a_curve_alone() => TrackerStudioRig.Block("tiny", rig =>
    {
        Lay(rig);
        LearnSpot gain = LearnSpot.Of(TrackerStudioRig.Named<KnobControl>(rig.View, "Channel 1 gain"))!;
        Assert.Equal(("t", "channel1.gain"), (gain.Target.Block, gain.Target.Name));
        rig.OneStep(() =>
        {
            gain.Drive(0.75);   // -60 to 12: 54 of 72
            gain.Land();
        });
        Assert.Contains("gain -6 dB", rig.Text, StringComparison.Ordinal);
        rig.View.Controller.Host.SetBlock!([("channel1.gain", "auto(1:-12, 2:0)")], "curve");
        rig.View.Controller.Refresh();
        rig.Idle();
        string before = rig.Text;
        Assert.False(gain.Drive(0.5));
        gain.Land();
        Assert.Equal(before, rig.Text);
    });

    [Fact]
    public void What_was_turned_or_done_a_moment_before_closing_is_in_the_text_before_the_question() => TrackerStudioRig.File("tiny", rig =>
    {
        Lay(rig);
        TrackerController editor = rig.View.Controller;
        StoppedClock clock = new();   // it stands still: nothing here is there because time went by
        Assert.True(TrackerStudioRig.Wait(TrackerSettling.SettleAsync([editor], TimeSpan.FromSeconds(10), clock)));
        Assert.Equal(0, clock.Asked);   // nothing waits: no wait

        string before = rig.Text;
        LearnSpot.Of(TrackerStudioRig.Named<KnobControl>(rig.View, "Channel 1 volume"))!.Drive(0.25);
        KnobLearn.Land();   // as the window does before it closes something
        Assert.Equal(before, rig.Text);   // it is worked out aside: the question would not have known
        Assert.True(editor.HasWork);
        Assert.True(TrackerStudioRig.Wait(TrackerSettling.SettleAsync([editor], TimeSpan.FromSeconds(10), clock)));
        Assert.False(editor.HasWork);
        Assert.NotEqual(before, rig.Text);

        // the mouse, a key and a command: the same queue
        before = rig.Text;
        _ = editor.Run(new TrackerEditCommand.ChannelSet(1, Volume: 40));
        Assert.True(TrackerStudioRig.Wait(TrackerSettling.SettleAsync([editor], TimeSpan.FromSeconds(10), clock)));
        Assert.NotEqual(before, rig.Text);
        rig.Idle();
        Assert.Equal(40, rig.Module.Channels[0].Volume);
    });

    [Fact]
    public void A_tracker_that_does_not_get_ready_is_told_after_the_limit() => TrackerStudioRig.File("tiny", rig =>
    {
        using ManualResetEventSlim gate = new();
        TrackerHost real = rig.View.Controller.Host;
        TrackerController slow = new(new TrackerHost
        {
            Name = real.Name,
            ProjectRoot = real.ProjectRoot,
            Path = real.Path,
            Text = real.Text,
            Node = real.Node,
            Spec = real.Spec,
            Write = real.Write,
            Read = (text, token) =>
            {
                gate.Wait(token);
                return real.Read(text, token);
            },
        });
        StoppedClock clock = new();
        slow.Refresh();
        Assert.False(slow.HasWork);   // reading alone holds nothing up
        _ = slow.Run(new TrackerEditCommand.ChannelSet(1, Volume: 40));
        Task<bool> waits = TrackerSettling.SettleAsync([slow], TimeSpan.FromSeconds(10), clock);
        Assert.False(waits.IsCompleted);
        clock.RunOut();
        Assert.False(TrackerStudioRig.Wait(waits));
        gate.Set();
        TrackerStudioRig.Wait(slow.Idle);
        Assert.False(slow.HasWork);
        slow.Close();
    });

    [Fact]
    public void Everything_that_asks_to_save_waits_for_the_edits_first()
    {
        string root = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        int asks = 0;
        foreach (string file in Directory.EnumerateFiles(root, "MainWindow*.cs"))
        {
            string text = File.ReadAllText(file);
            for (int at = text.IndexOf("!AskAboutUnsaved(", StringComparison.Ordinal); at >= 0; at = text.IndexOf("!AskAboutUnsaved(", at + 1, StringComparison.Ordinal))
            {
                asks++;
                Assert.Contains("SettleEditsAsync(", text[Math.Max(0, at - 1400)..at], StringComparison.Ordinal);
            }
        }

        Assert.Equal(3, asks);   // another project, no project, the Studio; a tab asks by itself
        string tabs = File.ReadAllText(Path.Combine(root, "MainWindow.Documents.cs"));
        tabs = tabs[tabs.IndexOf("Task<bool> CloseDocumentAsync(", StringComparison.Ordinal)..];
        Assert.InRange(tabs.IndexOf("SettleEditsAsync([doc])", StringComparison.Ordinal), 0, tabs.IndexOf("if (doc.Dirty)", StringComparison.Ordinal));
    }

    // time passes only when the test says so
    private sealed class StoppedClock : TimeProvider
    {
        private readonly List<Action> waits = [];

        public int Asked { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Asked++;
            waits.Add(() => callback(state));
            return new Wait();
        }

        public void RunOut() => waits.ForEach(w => w());

        private sealed class Wait : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    // the heads are made for the channels that are in view
    private static void Lay(TrackerStudioRig rig)
    {
        rig.View.Measure(new Size(1200, 700));
        rig.View.Arrange(new Rect(0, 0, 1200, 700));
        rig.View.UpdateLayout();
        rig.View.Controller.Refresh();
        rig.Idle();
    }

    [Fact, Trait("Tracker", "S-UI-13"), Trait("Tracker", "S-UI-49")]
    public void The_arrangement_shows_the_orders_where_they_play() => TrackerStudioRig.Block("two", rig =>
    {
        TrackerArrangement played = TrackerArrangement.Of(TrackerHosts.Files(rig.Root), Node(rig), CancellationToken.None)!;
        Assert.Equal([0, 1], played.Spans.Select(s => s.Pattern));
        Assert.Equal(0, played.Spans[0].At, 9);
        Assert.Equal(1, played.Spans[1].At, 9);   // 16 rows of 6 ticks at 125 are a bar at tempo 125
        Assert.Equal(["1 Lead", "2 Bass", "3 Drum"], played.Channels.Where(c => c.Notes.Count > 0).Select(c => c.Name));
    });

    [Fact, Trait("Tracker", "S-UI-14")]
    public void A_channel_gets_a_lane_with_its_name_and_the_ninth_is_refused() => TrackerStudioRig.Block("tiny", rig =>
    {
        TrackerHost host = rig.View.Controller.Host;
        rig.OneStep(() => Assert.Equal("lane1", rig.View.AddTo(host.SetBlock!, "lanes", "lane", 8, "\"Drum\"", "Gave channel 3 a lane")));
        Assert.Contains("lanes lane1=\"Drum\"", rig.Text, StringComparison.Ordinal);
        Assert.Empty(Played(rig).Problems);
        for (int i = 2; i <= 8; i++)
        {
            rig.View.Controller.Refresh();
            rig.Idle();
            Assert.Equal("lane" + i, rig.View.AddTo(host.SetBlock!, "lanes", "lane", 8, "1", "lane"));
        }

        rig.View.Controller.Refresh();
        rig.Idle();
        string before = rig.Text;
        Assert.Null(rig.View.AddTo(host.SetBlock!, "lanes", "lane", 8, "2", "lane"));
        Assert.Equal(before, rig.Text);
    });

    [Fact, Trait("Tracker", "S-UI-45"), Trait("Tracker", "S-UI-46")]
    public void An_instrument_and_the_song_change_places_in_one_step() => TrackerStudioRig.Block("tiny", rig =>
    {
        TrackerSongActions actions = rig.View.Controller.Host.Song!;
        rig.OneStep(() => Assert.NotNull(TrackerStudioRig.Wait(rig.View.Controller.ChangeSong((text, _) => actions.PlayWithBlock(text, "t", 3, "synth"), "Plays with a synth"))));
        Assert.Contains("outside ins:3", rig.Text, StringComparison.Ordinal);
        Assert.Contains("note-lanes notes1=ins:3", rig.Text, StringComparison.Ordinal);
        Assert.Contains("synth t_ins3", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => Assert.NotNull(TrackerStudioRig.Wait(rig.View.Controller.ChangeSong((text, _) => actions.UseInSong(text, "t", 1), "Plays notes of the song"))));
        rig.OneStep(() =>
        {
            TrackerSongAction? made = TrackerStudioRig.Wait(rig.View.Controller.ChangeSong(
                (text, module) => actions.MakeSampler(text, "t", module, 2, "samples/t", w => TrackerNewFiles.Free(rig.Root, w)), "Made a sampler"));
            Assert.NotEmpty(made!.Files);
        });
        Assert.Contains("sampler ", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-48")]
    public void Notes_of_the_song_become_a_fill_and_the_fill_becomes_cells() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.At(0, 4);
        rig.OneStep(() =>
        {
            rig.View.Controller.AddFill("fill pattern 0 channel 4 rows 0..15 instrument 2 = \"c4:1/4 e4:1/4 g4:1/4 c5:1/4\"");
            rig.Idle();
        });
        Assert.Contains("fill pattern 0 channel 4", rig.Text, StringComparison.Ordinal);
        Assert.Equal("C-5", CellCodec.NoteName(rig.Cell(0, 4).Note));   // c4 is MIDI 60, which is C-5 here
        Assert.Equal("E-5", CellCodec.NoteName(rig.Cell(4, 4).Note));
        rig.OneStep(() =>
        {
            rig.View.Controller.Bake(null);
            rig.Idle();
        });
        Assert.DoesNotContain("fill pattern", rig.Text, StringComparison.Ordinal);
        Assert.Equal("E-5", CellCodec.NoteName(rig.Cell(4, 4).Note));
    });

    [Fact, Trait("Tracker", "S-UI-50")]
    public void The_music_goes_to_a_file_and_back() => TrackerStudioRig.Block("tiny", rig =>
    {
        int[] Notes() => [.. rig.Module.Patterns[0].Cells.Select(c => (int)c.Note)];
        int[] before = Notes();
        string? path = null;
        rig.OneStep(() => path = rig.Song!.ExtractTracker("t"));
        Assert.True(File.Exists(Path.Combine(rig.Root, path!)));
        Assert.DoesNotContain("source {", rig.Text, StringComparison.Ordinal);
        rig.OneStep(() => TrackerStudioRig.Wait(rig.Song!.EmbedTrackerAsync("t")));
        Assert.Contains("source {", rig.Text, StringComparison.Ordinal);
        rig.View.Controller.Refresh();
        rig.Idle();
        Assert.Equal(before, Notes());
        Assert.All(rig.Module.Samples, s => Assert.False(s.Missing));
    });

    [Fact, Trait("Tracker", "S-UI-52"), Trait("Tracker", "S-UI-53")]
    public void The_export_shows_what_is_lost_and_writes_the_sound_in_parts() => TrackerStudioRig.File("nna", rig =>
    {
        TrackerPlace? went = null;
        TrackerExportSource source = new("nna", rig.Root, token =>
        {
            BlockNode node = TrackerSongs.Block(("file", "trackers/nna.ampletracker"));
            return (TrackerFiles.TryLoad(TrackerHosts.Files(rig.Root), node, TrackerLimits.Default, token).Loaded!, node);
        }, place => went = place);
        TrackerExportWindow window = new(source);
        try
        {
            string folder = Path.Combine(rig.Folder, "out");
            Directory.CreateDirectory(folder);
            window.PathGiven = (_, name, asFolder) => asFolder ? folder : Path.Combine(folder, name);
            window.Choose("mod");
            TrackerStudioRig.Wait(window.PlanAsync());
            Button? first = null;
            // the first list fills the songs of the module, and that asks for the list again
            WpfThread.PumpUntil(
                () => (first = TrackerStudioRig.All<Button>(window).FirstOrDefault(
                    b => System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("Go to first: ", StringComparison.Ordinal))) is not null,
                leastMs: 0);
            first!.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Assert.NotNull(went);
            Assert.Empty(Directory.GetFiles(folder));   // looking writes nothing
            window.Choose("wav");
            window.Choose(TrackerStems.None, wholeBars: false);
            TrackerStudioRig.Wait(window.PlanAsync());
            TrackerStudioRig.Wait(window.ExportAsync());
            Assert.True(File.Exists(Assert.Single(window.Written)));
            window.Choose(TrackerStems.Channels, wholeBars: false);
            TrackerStudioRig.Wait(window.ExportAsync());
            Assert.NotEmpty(window.Written);
            Assert.All(window.Written, f => Assert.True(File.Exists(f)));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact, Trait("Tracker", "S-UI-55")]
    public void An_edit_for_a_text_that_is_gone_changes_nothing() => TrackerStudioRig.Block("tiny", rig =>
    {
        string before = rig.Text;
        rig.Song!.RestoreText(before + "\n# from somewhere else\n", "outside");
        string now = rig.Text;
        Assert.False(rig.View.Controller.Host.Write!(before, before + "\n# mine\n", "late"));
        Assert.Equal(now, rig.Text);
        Assert.True(rig.Do(new TrackerEditCommand.ChannelSet(1, Name: "First")));
        Assert.Contains("# from somewhere else", rig.Text, StringComparison.Ordinal);
        Assert.Contains("\"First\"", rig.Text, StringComparison.Ordinal);
    });

    [Fact, Trait("Tracker", "S-UI-58")]
    public void At_700_pixels_everything_stays_inside() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.View.Measure(new System.Windows.Size(700, 600));
        rig.View.Arrange(new System.Windows.Rect(0, 0, 700, 600));
        rig.View.UpdateLayout();
        Assert.True(rig.View.DesiredSize.Width <= 700);
        System.Windows.Rect grid = rig.View.Grid.TransformToAncestor(rig.View).TransformBounds(new System.Windows.Rect(rig.View.Grid.RenderSize));
        Assert.InRange(grid.Right, 1, 700.5);
        Assert.True(grid.Height > 100);
    });

    [Fact, Trait("Tracker", "S-UI-61")]
    public void Walk_one_a_new_tune_from_nothing() => TrackerStudioRig.File("tiny", rig =>
    {
        rig.Do(new TrackerEditCommand.Clear(new TrackerSelection(0, 0, 1, TrackerColumn.Note, 15, 4, TrackerColumn.Param)));
        rig.At(0, 1);
        rig.Press("z", "x", "c", "v");
        rig.Do(new TrackerEditCommand.PatternDuplicate(0));
        rig.Do(new TrackerEditCommand.OrderInsert(1, 1));
        TrackerStudioRig.Wait(rig.View.PlaySongAsync());
        Assert.True(rig.Output.Listen(0.4) > 0.01f);
        rig.View.Stop();
        Assert.Equal([0, 1], rig.Module.Sequences[0].Orders.Select(o => (int)o));
    });

    [Fact, Trait("Tracker", "S-UI-62")]
    public void Walk_two_a_module_gets_an_effect_on_one_channel_and_a_synth_for_another() => TrackerStudioRig.Block("tiny", rig =>
    {
        rig.View.AddTo(rig.View.Controller.Host.SetBlock!, "lanes", "lane", 8, "1", "lane");
        rig.View.Controller.Refresh();
        rig.Idle();
        TrackerSongActions actions = rig.View.Controller.Host.Song!;
        TrackerStudioRig.Wait(rig.View.Controller.ChangeSong((text, _) => actions.PlayWithBlock(text, "t", 2, "synth"), "synth"));
        Assert.DoesNotContain(rig.Session.Parse(rig.Text).Diagnostics, d => d.Severity == Severity.Error);
    });

    [Fact, Trait("Tracker", "S-UI-63")]
    public void Walk_three_a_module_is_repaired_and_written_as_a_module_again() => TrackerStudioRig.File("two", rig =>
    {
        rig.Do(new TrackerEditCommand.SetCell(1, 0, 1, "E-5"));
        TrackerWriteOptions options = new(TrackerFormat.It);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(rig.Module, options, CancellationToken.None);
        Assert.Empty(plan.Refusals);
        byte[] bytes = TrackerFormats.Write(rig.Module, options, plan.PlanId, CancellationToken.None);
        TrackerModule again = TrackerFormats.Read(bytes, TrackerLimits.Default, CancellationToken.None).Module!;
        Assert.Equal("E-5", CellCodec.NoteName(again.Patterns[1].Cells[0].Note));
    });

    private static BlockNode Node(TrackerStudioRig rig) => rig.View.Controller.Host.Node(rig.Text)!;

    private static TrackerSettingsResult Played(TrackerStudioRig rig)
    {
        rig.View.Controller.Refresh();
        rig.Idle();
        return rig.View.SettingsOfBlock ?? throw new InvalidOperationException("The block has a problem: " + rig.View.StatusText);
    }
}
