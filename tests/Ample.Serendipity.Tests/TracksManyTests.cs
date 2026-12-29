using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Several clips of the tracks at once.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class TracksManyTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 12 {\n  notes 1:0:1:60:90\n}\nmidi-clip m at 1 for 12 {\n  notes 1:0:1:60:90\n}\n"
        + "synth a at 1 for 4, 9 for 4 {\n  from n.notes -> notes\n}\nsynth b at 5 for 4 {\n  from m.notes -> notes\n}\nsynth c at 21 for 4 {\n}\n"
        + "mixer mix {\n  from a.audio -> audio1\n  from b.audio -> audio2\n  from c.audio -> audio3\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static (TracksView View, Host Host) Shown()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec);
        Host host = new();
        TracksView view = new(host);
        view.Show(doc.Project, TrackModel.Of(doc, PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines)), ViewLines.Parse(Song), _ => null), new Dictionary<int, string>(), []);
        view.Measure(new Size(1200, 300));
        view.Arrange(new Rect(0, 0, 1200, 300));
        return (view, host);
    }

    private static void Drag(TracksView view, Point from, Point to, bool copy = false)
    {
        view.Press(from);
        view.DragTo(to, copy);
        view.Release();
    }

    // a frame over a and b, from an empty place under them
    private static void FrameTwo(TracksView view) => Drag(view, view.PlaceOf(5, 14), view.PlaceOf(1, 2));

    [Fact]
    public void A_frame_picks_what_it_touches_and_a_drag_of_one_takes_all_along() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown();
        FrameTwo(view);
        Assert.Equal(["a 1", "a 9", "b 5"], view.Picked.Select(c => $"{c.Block} {c.At}").Order());
        Drag(view, view.PlaceOf(1, 2.5), view.PlaceOf(2, 4.5));
        Assert.Equal(["move a 3 track 2, a 11 track 2, b 7 track 3"], host.Asked);
        Assert.Equal(3, view.Picked.Count);   // they are still chosen where they are now
        host.Asked.Clear();
        Drag(view, view.PlaceOf(1, 30), view.PlaceOf(1, 30));   // a click on an empty place
        Assert.Empty(view.Picked);
    });

    [Fact]
    public void A_clip_with_sound_can_be_heard_on_its_own_and_a_curve_not() => WpfThread.Run(() =>
    {
        (TracksView view, _) = Shown();
        List<string> heard = [];
        view.ClipHeard += c => heard.Add(c.Block);
        TrackClip b = view.Clips.First(c => c.Block == "b");
        view.HearClip(b);
        view.HearClip(b with { Curve = new CurvePart("gain", 0, 1, string.Empty, new AutoRange(0, 1, string.Empty), 0) });
        Assert.Equal(["b"], heard);
    });

    [Fact]
    public void The_keys_work_on_all_of_them() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown();
        FrameTwo(view);
        Assert.True(view.ManyKey("pl-duplicate", Key.None));
        Assert.True(view.ManyKey(null, Key.Delete));
        Assert.Equal(["copy a 13 track 1, a 21 track 1, b 17 track 2", "remove a 1, a 9, b 5"], host.Asked);
        Assert.True(view.ManyKey(null, Key.Left));   // the first bar is the edge
        Assert.Equal(2, host.Asked.Count);
        view.ManyKey("pl-select-all", Key.None);
        Assert.Equal(4, view.Picked.Count);
    });

    [Fact]
    public void Clips_do_not_go_over_a_clip_of_the_same_sound_that_stays() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown();
        view.TogglePick(view.Clips.First(c => c is { Block: "a", At: 1 }));
        view.TogglePick(view.Clips.First(c => c.Block == "b"));
        Drag(view, view.PlaceOf(1, 2.5), view.PlaceOf(1, 8.5));   // 6 bars: over a at 9, so it stays before it
        Assert.Equal(["move a 5 track 1, b 9 track 2"], host.Asked);
    });

    [Fact]
    public async Task The_song_moves_all_of_them_in_one_step_of_Undo()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-tracksmany-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            WpfThread.Run(() =>
            {
                SongDocument document = new(session, session.FirstSong, Song);
                try
                {
                    MovesAndUndoes(document);
                }
                finally
                {
                    document.Close();
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    private static void MovesAndUndoes(SongDocument document)
    {
        IReadOnlyList<TrackClip> clips = document.TracksNow();
        List<ClipGoes> to = [.. clips.Where(c => c.Block != "c").Select(c => new ClipGoes(c, c.At + 2, c.Track + 1))];
        Assert.True(document.MoveClips(to, copy: false));
        Assert.Contains("synth a at 3 for 4, 11 for 4", document.Text, StringComparison.Ordinal);
        Assert.Contains("synth b at 7 for 4", document.Text, StringComparison.Ordinal);
        Assert.Equal(["a 2", "a 2", "b 3", "c 3"], document.TracksNow().Select(c => $"{c.Block} {c.Track}").Order());
        document.Undo();
        Assert.Equal(Song, document.Text);

        // one that cannot go keeps all of them where they are
        Assert.False(document.MoveClips([.. clips.Where(c => c.Block != "a").Select(c => new ClipGoes(c, c.At + 2, c.Track))], copy: true));
        Assert.Equal(Song, document.Text);

        Assert.True(document.MoveClips([.. clips.Where(c => c.Block != "c").Select(c => new ClipGoes(c, c.At + 24, c.Track))], copy: true));
        Assert.Equal(["a 1", "a 25", "a 33", "a 9", "b 29", "b 5", "c 21"], document.TracksNow().Select(c => $"{c.Block} {c.At}").Order());
        document.Undo();
        Assert.Equal(Song, document.Text);
    }

    internal sealed class Host : ITracksHost
    {
        public List<string> Asked { get; } = [];

        public bool Locked => false;

        public PlaylistTool Tool => PlaylistTool.Select;

        public long Revision => 0;

        public Color ColourOf(TrackClip clip) => Colors.SteelBlue;

        public NoteArt? NotesOf(TrackClip clip) => null;

        public bool MoveMany(IReadOnlyList<ClipGoes> clips, bool copy)
        {
            Asked.Add((copy ? "copy " : "move ") + string.Join(", ", clips.OrderBy(c => c.Clip.Block).ThenBy(c => c.At).Select(c => $"{c.Clip.Block} {c.At} track {c.Track}")));
            return true;
        }

        public void Remove(IReadOnlyList<TrackClip> clips) => Asked.Add("remove " + string.Join(", ", clips.OrderBy(c => c.Block).ThenBy(c => c.At).Select(c => $"{c.Block} {c.At}")));

        public void Move(TrackClip clip, double at, double span, int track) => Asked.Add("one");

        public void Copy(TrackClip clip, double at, int track) => Asked.Add("one copy");

        public void Place(PatternItem item, IReadOnlyList<int> places, int length, int track) => Asked.Add("place");

        public void Cut(TrackClip clip, double bar) => Asked.Add("cut");

        public void Open(TrackClip clip) => Asked.Add("open");

        public void Chose(TrackClip clip)
        {
        }

        public void ClipMenu(TrackClip clip) => Asked.Add("menu");

        public void TrackMenu(int track) => Asked.Add("menu");

        public void SectionMenu(IReadOnlyList<SongSection> sections, LoopRange? loop, int bar) => Asked.Add("menu");

        public void RenameSection(IReadOnlyList<SongSection> sections, int index) => Asked.Add("rename");

        public void Rename(int track) => Asked.Add("rename");

        public void Seek(double bar) => Asked.Add("seek");

        public void Loop(LoopRange? range) => Asked.Add("loop");

        public void Hear(IReadOnlySet<int> muted) => Asked.Add("hear");

        public void Say(string why)
        {
        }
    }
}
