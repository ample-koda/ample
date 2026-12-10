using System.IO;
using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Native counterparts of the browser specs about the transport (plan/native-studio-parity.md, task P). Each test names the spec and the test title it ports;
/// what the browser checks through the page is checked here on the model the window uses (the build coordinator and the key map).
/// </summary>
public sealed class ParityTransportTests
{
    private static readonly object SongA = new(), SongB = new();

    // spec parity/player-rapid-switch: "a second Play while the first is still loading wins, and the first never starts"
    [Fact]
    public void A_second_play_while_the_first_is_loading_wins_and_the_first_never_starts()
    {
        BuildCoordinator builds = new();
        BuildTicket first = builds.Start(BuildKind.Manual, SongA)!;
        BuildTicket second = builds.Start(BuildKind.Manual, SongA)!;
        Assert.True(first.Token.IsCancellationRequested);
        Assert.False(builds.Owns(first));   // its result can never take the player
        Assert.True(builds.Owns(second));
        builds.Finish(first);   // the first ends late: the second is still the one that is busy
        Assert.True(builds.ManualBusy);
        Assert.True(builds.Owns(second));
    }

    // spec parity/player-rapid-switch: "a Stop while a Play is loading leaves nothing playing and nothing pending"
    [Fact]
    public void A_stop_while_a_play_is_loading_leaves_nothing_playing_and_nothing_pending()
    {
        BuildCoordinator builds = new();
        BuildTicket live = builds.Start(BuildKind.Live, SongB)!;
        BuildTicket play = builds.Start(BuildKind.Manual, SongA)!;
        Assert.Null(builds.Start(BuildKind.Live, SongB));   // nothing new from Live while a Play is loading
        builds.CancelAll();
        Assert.False(builds.Owns(play));
        Assert.False(builds.Owns(live));
        builds.Finish(play);
        builds.Finish(live);
        Assert.False(builds.ManualBusy);
    }

    // spec parity/build-stopped: "the events of a stopped build are ignored"
    [Fact]
    public void The_result_of_a_stopped_build_is_ignored_and_a_new_build_after_it_owns_the_player()
    {
        BuildCoordinator builds = new();
        BuildTicket stopped = builds.Start(BuildKind.Manual, SongA)!;
        builds.CancelAll();
        BuildTicket next = builds.Start(BuildKind.Manual, SongA)!;
        Assert.False(builds.Owns(stopped));
        builds.Finish(stopped);
        Assert.True(builds.Owns(next));
    }

    // spec parity/transport: "Space plays and stops, Ctrl+B builds, and typing in a field keeps the space"
    [Fact]
    public void Space_plays_and_stops_ctrl_b_builds_and_a_text_field_or_the_editor_keeps_the_space()
    {
        StudioCommand space = KeyMap.CommandFor(null, new KeyChord(Key.Space, ModifierKeys.None))!;
        Assert.Equal("play-pause", space.Id);
        Assert.False(space.InText);     // a text field types the space
        Assert.False(space.InEditor);   // so does the code editor
        Assert.Equal("build-play-alt", KeyMap.CommandFor(null, new KeyChord(Key.B, ModifierKeys.Control))!.Id);
        Assert.Equal("build-play", KeyMap.CommandFor(null, new KeyChord(Key.F5, ModifierKeys.None))!.Id);
        Assert.True(KeyMap.Find("build-play-alt")!.InText);   // a build also starts from a text field, as F5 does
    }

    // the Play or pause command (Space) takes the toolbar button's path: Pulse and Fuse leave the built song null, so a check on it never paused them
    [Fact]
    public void The_play_pause_command_takes_the_toolbar_path_and_never_tests_the_built_song()
    {
        string dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "src", "Ample.Serendipity", "MainWindow.xaml.cs"))) dir = Path.GetDirectoryName(dir)!;
        string line = File.ReadAllLines(Path.Combine(dir, "src", "Ample.Serendipity", "MainWindow.xaml.cs")).Single(l => l.Contains("case \"play-pause\":"));
        Assert.Contains("PlayPauseClick(", line);
        Assert.DoesNotContain("built is null", line);
        Assert.Equal(TransportAct.Pause, TransportRules.Act(loaded: true, paused: false));   // Pulse or Fuse playing
        Assert.Equal(TransportAct.Resume, TransportRules.Act(loaded: true, paused: true));
        Assert.Equal(TransportAct.Play, TransportRules.Act(loaded: false, paused: false));
    }

    // spec parity/transport: "Play builds first when the song is out of date and just plays when it is built; Stop is one button"
    [Fact]
    public void Stop_is_one_key_that_works_everywhere()
    {
        StudioCommand stop = KeyMap.CommandFor(null, new KeyChord(Key.Escape, ModifierKeys.None))!;
        Assert.Equal("stop", stop.Id);
        Assert.True(stop.InText);
        Assert.True(stop.InEditor);
    }
}
