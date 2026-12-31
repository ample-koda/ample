using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The roll's Play: an older render never replaces a newer sound, a change of the song (tempo, instrument values) or the clip's length is heard,
/// a roll emptied while it plays stops Play instead of playing the old sound, and closing the song or the roll window leaves no timer or handler behind.
/// </summary>
public sealed class RollPreviewTests : IAsyncLifetime
{
    private const string Song = """
        composition "roll" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 1 {
          notes 1:0:1:60:110 1:2:1:67:100
        }

        synth lead {
          from melody.notes -> notes
        }

        master final {
          from lead.audio -> audio
        }
        """;

    private static readonly ToolNote[] Two = [new(0, 1, 60, 110), new(2, 1, 67, 100)];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-rollpreview-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        await File.WriteAllTextAsync(songPath, Song);
    }

    public Task DisposeAsync()
    {
        StudioAudioOutput.Shared.SilentDevice = false;   // the output is the one of the whole process: a test after this one listens to it
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public void A_render_of_an_older_edit_that_lands_after_a_newer_one_is_dropped()
    {
        RollPreviewLaps laps = new();
        laps.Started("a");
        long older = laps.Changed("b")!.Value;
        long newer = laps.Changed("c")!.Value;
        RollPreviewSound late = new([1], 2, 2), fresh = new([2], 4, 2);
        Assert.True(laps.Landed(newer, fresh));
        Assert.False(laps.Landed(older, late));
        Assert.Same(fresh, laps.TakeNext());
        Assert.Null(laps.TakeNext());   // the next lap plays the same sound again
    }

    [Fact]
    public void A_sound_that_lands_after_Stop_is_dropped_and_an_unchanged_key_renders_nothing()
    {
        RollPreviewLaps laps = new();
        laps.Started("a");
        Assert.Null(laps.Changed("a"));
        long number = laps.Changed("b")!.Value;
        laps.Stopped();
        Assert.False(laps.Landed(number, new RollPreviewSound([1], 2, 2)));
        Assert.Null(laps.Next);
    }

    [Fact]
    public void The_key_follows_the_tempo_the_instrument_and_the_clip_length_not_only_the_notes()
    {
        string key = RollPreviewLaps.KeyOf(Two, Song, 4, 4);
        Assert.Equal(key, RollPreviewLaps.KeyOf(Two, Song, 4, 4));
        Assert.NotEqual(key, RollPreviewLaps.KeyOf(Two, Song.Replace("tempo 120", "tempo 90", StringComparison.Ordinal), 4, 4));
        Assert.NotEqual(key, RollPreviewLaps.KeyOf(Two, Song.Replace("synth lead {", "synth lead {\n  cutoff 800 Hz", StringComparison.Ordinal), 4, 4));
        Assert.NotEqual(key, RollPreviewLaps.KeyOf(Two, Song, 4, 8));
        Assert.NotEqual(key, RollPreviewLaps.KeyOf([Two[0]], Song, 4, 4));
    }

    [Fact]
    public void An_open_song_has_its_text_for_the_views_and_the_reading_of_the_build_for_the_sound()
    {
        const string Old = "composition \"old\" { ample 2  tempo 120 }\n\ndrum-voice beat at 1 for 1 {\n  voice snare { preset 909-snare }\n  pattern snare:x...\n}\n";
        string? written = "none", played = null;
        int line = -1, playedLine = -2;
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session!, songPath, Old);
            try
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                if (!Until(() => doc.AsPlayed is not null, TimeSpan.FromSeconds(30))) return;
                string? Peaks(Ample.Language.AmpleDocument song) => song.Blocks.Single(b => b.Name == "beat").Parameters.LastOrDefault(p => p.Name == "voice-peaks")?.Value;
                (written, played) = (Peaks(doc.Parsed!), Peaks(doc.AsPlayed!));
                (line, playedLine) = (doc.Parsed!.Blocks[0].Line, doc.AsPlayed!.Blocks[0].Line);
            }
            finally
            {
                doc.Close();
            }
        });
        Assert.Equal((null, "ample-legacy-v0.3.2"), (written, played));
        Assert.Equal(line, playedLine);
    }

    [Fact]
    public void A_roll_emptied_while_it_plays_stops_Play_at_the_lap_instead_of_playing_the_old_sound()
    {
        bool playing = false, stopped = false;
        string said = string.Empty;
        WpfThread.Run(() =>
        {
            StudioAudioOutput.Shared.SilentDevice = true;
            SongDocument doc = new(session!, songPath, Song);
            doc.StatusChanged += line => said = line;
            try
            {
                playing = StartPreview(doc);
                DeleteAll(RollOf(doc));
                stopped = Until(() => !doc.RollPreviewPlaying, TimeSpan.FromSeconds(10));
            }
            finally
            {
                doc.Close();
            }
        });
        Assert.True(playing, said);
        Assert.True(stopped, said);
        Assert.Equal("melody has no notes to play.", said);
    }

    [Fact]
    public void Closing_the_song_while_the_tab_roll_plays_stops_the_timer_and_the_output_handler()
    {
        bool playing = false, after = true, listening = true;
        WpfThread.Run(() =>
        {
            StudioAudioOutput.Shared.SilentDevice = true;
            SongDocument doc = new(session!, songPath, Song);
            playing = StartPreview(doc);
            doc.Close();
            after = doc.RollPreviewPlaying;
            listening = (bool)typeof(SongDocument).GetField("previewListening", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(doc)!;
        });
        Assert.True(playing);
        Assert.False(after);
        Assert.False(listening);
    }

    [Fact]
    public void Opening_and_closing_the_roll_window_three_times_leaves_no_Play_button_handler()
    {
        int before = -1, open = -1, closed = -1;
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session!, songPath, Song);
            Window owner = new() { Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -2000 };
            owner.Content = doc;
            owner.Show();
            try
            {
                Pump();
                before = doc.PreviewListeners;   // the Play button of the tab
                for (int i = 0; i < 3; i++)
                {
                    doc.OpenRollWindow(owner, activate: false);
                    Pump();
                    open = doc.PreviewListeners;
                    RollWindowOf(doc)!.Close();
                    Pump();
                }

                closed = doc.PreviewListeners;
            }
            finally
            {
                doc.Close();
                owner.Close();
            }
        });
        Assert.Equal(before + 1, open);
        Assert.Equal(before, closed);
    }

    [Fact]
    public void The_tools_of_the_roll_window_work_on_the_roll_of_the_window()
    {
        bool inTab = false, inWindow = false, items = false;
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session!, songPath, Song);
            Window owner = new() { Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -2000 };
            owner.Content = doc;
            owner.Show();
            try
            {
                Until(() => doc.Parsed is not null, TimeSpan.FromSeconds(30));
                doc.OpenRollAt(LineOf("midi-clip melody"));
                doc.OpenRollWindow(owner, activate: false);
                Pump();
                inTab = ReferenceEquals(doc.ToolRoll, RollOf(doc));
                Button tools = ToolsIn((DependencyObject)RollWindowOf(doc)!.Content)!;
                tools.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                inWindow = !ReferenceEquals(doc.ToolRoll, RollOf(doc));
                items = doc.RollToolsMenu!.Items.OfType<MenuItem>().Any(i => i is { Header: "Chord progression…", IsEnabled: true });
                doc.RollToolsMenu.IsOpen = false;
                RollWindowOf(doc)!.Close();
                Pump();
                inTab &= ReferenceEquals(doc.ToolRoll, RollOf(doc));   // the window is gone: the tools are for the tab again
            }
            finally
            {
                doc.Close();
                owner.Close();
            }
        });
        Assert.True(inTab);
        Assert.True(inWindow);
        Assert.True(items);
    }

    private static Button? ToolsIn(DependencyObject at)
    {
        if (at is Button b && System.Windows.Automation.AutomationProperties.GetName(b) == "Roll tools") return b;
        return LogicalTreeHelper.GetChildren(at).OfType<DependencyObject>().Select(ToolsIn).FirstOrDefault(x => x is not null);
    }

    private static bool StartPreview(SongDocument doc)
    {
        // as in the Studio, what follows an await comes back to this thread
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if (!Until(() => doc.Parsed is not null, TimeSpan.FromSeconds(30))) return false;
        doc.OpenRollAt(LineOf("midi-clip melody"));
        Pump();
        doc.ToggleRollPreview();
        return Until(() => doc.RollPreviewPlaying, TimeSpan.FromSeconds(60));
    }

    private static int LineOf(string start) => Array.FindIndex(Song.Split('\n'), l => l.StartsWith(start, StringComparison.Ordinal)) + 1;

    private static PianoRollView RollOf(SongDocument doc) =>
        (PianoRollView)typeof(SongDocument).GetField("roll", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(doc)!;

    // what Ctrl+A and Delete do in the roll: the notes go and the roll writes the clip's text
    private static void DeleteAll(PianoRollView view)
    {
        ((System.Collections.IList)typeof(PianoRollView).GetField("notes", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Clear();
        typeof(PianoRollView).GetMethod("RaiseChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(view, null);
    }

    private static Window? RollWindowOf(SongDocument doc) =>
        typeof(SongDocument).GetField("rollWindow", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(doc) as Window;

    private static bool Until(Func<bool> done, TimeSpan limit)
    {
        DateTime end = DateTime.UtcNow + limit;
        while (!done() && DateTime.UtcNow < end) Pump();
        return done();
    }

    private static void Pump()
    {
        DispatcherFrame frame = new();
        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
