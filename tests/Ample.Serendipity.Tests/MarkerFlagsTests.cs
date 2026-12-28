using System.IO;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The markers on the ruler of the Playlist: their menu and keys, the drag of a flag, and both views of a song.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class MarkerFlagsTests
{
    private static readonly int[] LastFirst = [2, 1, 0];

    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 24 {\n  wave saw\n}\nmaster out {\n  from lead.audio -> audio\n}\n\n"
        + "view {\n  marker \"Drop gjpqy ÉÅ\" at 9\n  marker \"Intro\" at 1\n  marker \"Out\" at 17\n}\n";

    private string text = Song;
    private LoopRange? loop;
    private double played, at = 1;
    private string? answer;
    private bool locked;

    private MarkerPlace Place() => new(
        SongMarkers.Read(text.Split('\n')), at, 24, locked, Edit, range => loop = range, bar => played = bar, (_, _) => answer);

    private bool Edit(Func<string, SongEditResult> edit, string done)
    {
        SongEditResult made = edit(text);
        if (made.Ok) text = made.Text!;
        return made.Ok;
    }

    private string[] Markers() => [.. SongMarkers.Read(text.Split('\n')).Select(m => $"{m.At} {m.Name}")];

    private void Run(int index, string header) => MarkerMenus.Items(Place(), index).First(i => i?.Header == header)!.Value.Run();

    [Fact]
    public void The_menu_of_a_marker_names_plays_loops_and_removes_it()
    {
        Run(0, "Play from here");
        Assert.Equal(9, played);
        Run(0, "Loop bars 9 to 16");
        Assert.Equal(new LoopRange(9, 16), loop);
        Run(2, "Loop bars 17 to 24");   // the last one: to the end of the song
        Assert.Equal(new LoopRange(17, 24), loop);
        answer = null;
        Run(1, "Rename marker...");
        Assert.Equal(Song, text);
        answer = "Start";
        Run(1, "Rename marker...");
        Run(0, "Remove marker");
        Assert.Equal(["1 Start", "17 Out"], Markers());
    }

    [Fact]
    public void A_song_that_is_only_looked_at_is_played_and_not_changed()
    {
        locked = true;
        answer = "No";
        Assert.Equal(["Play from here", "Loop bars 9 to 16"], MarkerMenus.Items(Place(), 0).Where(i => i is { Enabled: true }).Select(i => i!.Value.Header));
        Assert.False(MarkerMenus.New(Place(), 5)!.Value.Enabled);
        Assert.True(MarkerMenus.Do(Place(), "pl-marker-add"));
        Assert.Equal(Song, text);
    }

    [Theory]
    [InlineData("pl-marker-next", 1, 9)]
    [InlineData("pl-marker-next", 9.5, 17)]
    [InlineData("pl-marker-next", 17, 0)]
    [InlineData("pl-marker-previous", 17, 9)]
    [InlineData("pl-marker-previous", 9.2, 1)]   // just after a marker while it plays: the one before
    [InlineData("pl-marker-previous", 12, 9)]
    [InlineData("pl-marker-previous", 1, 0)]
    public void The_keys_go_from_marker_to_marker(string command, double from, double to)
    {
        at = from;
        Assert.True(MarkerMenus.Do(Place(), command));
        Assert.Equal(to, played);
        Assert.False(MarkerMenus.Do(Place(), "pl-mute"));
    }

    [Fact]
    public void A_new_marker_comes_at_the_place_of_the_sound_and_a_bar_has_one()
    {
        (at, answer) = (5.7, "Verse");
        MarkerMenus.Do(Place(), "pl-marker-add");
        Assert.Contains("5 Verse", Markers());
        answer = "Verse 2";
        MarkerMenus.Do(Place(), "pl-marker-add");   // there is one already: it gets another name
        Assert.Contains("5 Verse 2", Markers());
        Assert.False(MarkerMenus.New(Place(), 5)!.Value.Enabled);
        Assert.True(MarkerMenus.New(Place(), 6)!.Value.Enabled);
    }

    [Fact]
    public void A_flag_that_is_dropped_stands_there_at_once_and_goes_back_when_it_was_refused()
    {
        MarkerFlags flags = new();
        flags.Show(Place().Markers);
        flags.Press(0, 100);
        flags.DragTo(102, 10, false);   // the hand shakes: still a click
        flags.Release(Place());
        Assert.Equal((9, Song), ((int)played, text));
        flags.Press(0, 100);
        flags.DragTo(140, 12, false);
        flags.Release(Place());
        Assert.Equal(12, flags.Shown[0].At);
        Assert.Contains("12 Drop gjpqy ÉÅ", Markers());
        flags.Press(0, 100);
        flags.DragTo(240, 17, false);   // another one stands there
        flags.Release(Place());
        Assert.Equal(12, flags.Shown[0].At);
        flags.Press(0, 100);
        flags.DragTo(240, 20, true);   // locked: nothing moves
        flags.Release(Place());
        Assert.Equal(12, flags.Shown[0].At);
    }

    [Theory]
    [InlineData(StudioTheme.Metal)]
    [InlineData(StudioTheme.Dark)]
    public async Task Both_views_of_the_Playlist_show_the_flags_and_the_room_goes_with_the_last_one(string theme)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-markers-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                using InTheme _ = new(theme);
                // with the context of the dispatcher, as in the Studio: the first check of the song starts here and has to come back to this thread
                SongDocument doc = System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => new SongDocument(session, Path.Combine(project, "t.amplet"), Song));
                try
                {
                    PlaylistView lines = doc.Playlist;
                    void Reads(int count) => WpfThread.PumpUntil(
                        () =>
                        {
                            lines.Derive();   // the views get the song one after the other, after its check
                            return doc.ParsedRevision == doc.Revision && lines.Flags.Shown.Count == count;
                        },
                        0,
                        what: $"{count} markers in the lines");
                    Reads(3);
                    Lay(lines);
                    Assert.Equal(["Drop gjpqy ÉÅ", "Intro", "Out"], lines.Flags.Shown.Select(m => m.Name));
                    Assert.Equal([0, 1, 2], Found(lines.Flags).Order());
                    Assert.Equal(-1, lines.Flags.At(new Point(500, 20)));   // the bar numbers
                    Assert.Equal(24, lines.MarkersOf!().End);
                    double seen = 0;
                    doc.SeekRequested += bar => seen = bar;
                    Assert.True(MarkerMenus.Do(lines.MarkersOf!(), "pl-marker-next"));
                    Assert.Equal(9, seen);
                    lines.Flags.Press(2, 0);
                    lines.Flags.DragTo(50, 21, false);
                    lines.Flags.Release(lines.MarkersOf!());
                    Assert.Contains("marker \"Out\" at 21", doc.Text, StringComparison.Ordinal);
                    foreach (int left in LastFirst) lines.MarkersOf!().Edit(t => ViewEdits.MarkerRemove(t, left), "gone");
                    Reads(0);
                    Assert.Equal(0, lines.Flags.Height);
                    Assert.DoesNotContain("view {", doc.Text, StringComparison.Ordinal);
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

    [Fact]
    public void The_tracks_show_the_flags_too() => WpfThread.Run(() =>
    {
        TracksView view = new(new TracksManyTests.Host()) { MarkersOf = Place };
        view.Show(null, [], new Dictionary<int, string>(), []);
        view.ShowMarkers(Place().Markers);
        Lay(view);
        Assert.Equal([0, 1, 2], Found(view.Flags).Order());
        view.ShowMarkers([]);
        Lay(view);
        Assert.Empty(Found(view.Flags));
    });

    private static void Lay(FrameworkElement view)
    {
        view.Measure(new Size(1200, 500));
        view.Arrange(new Rect(0, 0, 1200, 500));
        view.InvalidateVisual();
        view.UpdateLayout();
    }

    private static int[] Found(MarkerFlags flags) => [.. Enumerable.Range(0, 1200).Select(x => flags.At(new Point(x, 48))).Where(i => i >= 0).Distinct()];
}
