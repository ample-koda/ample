using System.Windows;
using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The free tracks of the Playlist and the list of patterns: which clip lies where, what the mouse asks for, and what is heard without the muted tracks.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class TracksViewTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip n at 1 for 12 {\n  notes 1:0:1:60:90\n}\n"
        + "synth lead at 1 for 4, 5 for 4 {\n  from n.notes -> notes\n}\nsequencer band at 3 for 8 {\n  sequence {\n    sequencer 1\n    channel low bass\n    pattern a bars=2 color=#ff8000\n"
        + "      low 1:0:1:33:110\n    playlist\n      clip a track=6 at=1 for=2\n      clip a track=7 at=5 for=2\n  }\n}\n"
        + "mixer mix {\n  inputs 2\n  from lead.audio -> audio1\n  from band.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static SongEditContext Context => new(Spec, t => Parser.Parse(t, Spec), () => new ParseOptions());

    private static string? SequenceOf(string text, BlockNode node) => EmbeddedSequence.Read(text, node.Line);

    private static IReadOnlyList<TrackClip> Clips(string text)
    {
        AmpleDocument doc = Parser.Parse(text, Spec);
        return TrackModel.Of(doc, PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines)), ViewLines.Parse(text), n => SequenceOf(text, n));
    }

    private static string[] Said(IEnumerable<TrackClip> clips) => [.. clips.Select(c => $"{c.Track} {c.Name} {c.At}+{c.Span}").Order(StringComparer.Ordinal)];

    private static (TracksView View, Host Host) Shown(string text)
    {
        Host host = new();
        TracksView view = new(host);
        view.Show(Parser.Parse(text, Spec).Project, Clips(text), new Dictionary<int, string>(), []);
        view.Measure(new Size(1200, 600));
        view.Arrange(new Rect(0, 0, 1200, 600));
        view.UpdateLayout();
        return (view, host);
    }

    [Fact]
    public void A_song_without_tracks_has_a_track_for_each_sound_and_a_sequence_keeps_its_own() =>
        Assert.Equal(["1 lead 1+4", "1 lead 5+4", "6 a 3+2", "7 a 7+2"], Said(Clips(Song)));

    [Fact]
    public void The_view_block_says_the_track_of_a_block_and_of_one_clip() =>
        Assert.Equal(["2 lead 1+4", "4 lead 5+4", "6 a 3+2", "7 a 7+2"], Said(Clips(Song + "view {\n  on 2 lead\n  on 4 lead 5\n}\n")));

    [Fact]
    public void A_clip_that_moves_takes_its_track_along_and_the_others_stay()
    {
        IReadOnlyList<TrackClip> before = Clips(Song + "view {\n  on 2 lead\n  on 4 lead 5\n}\n");
        IReadOnlyList<TrackClip> after = Clips(Song.Replace("5 for 4", "9 for 4", StringComparison.Ordinal) + "view {\n  on 2 lead\n  on 4 lead 5\n}\n");
        Assert.Equal(["2 lead 1+4", "4 lead 9+4"], Said(TrackModel.Keep(before, after, []).Where(c => c.Pattern is null)));
        Assert.Equal(["2 lead 1+4", "8 lead 9+4"], Said(TrackModel.Keep(before, after, [("lead", 9, 8)]).Where(c => c.Pattern is null)));
    }

    [Theory]
    [InlineData("5 for 4", "9 for 4", true)]
    [InlineData("notes 1:0:1:60:90", "notes 1:0:1:62:90", false)]
    public void Only_an_edit_that_can_move_clips_is_read_again(string from, string to, bool moves) =>
        Assert.Equal(moves, TrackModel.MovesClips(Song, Song.Replace(from, to, StringComparison.Ordinal)));

    [Fact]
    public void The_list_has_a_row_for_each_sound_and_for_each_pattern_of_a_sequencer()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec);
        IReadOnlyList<PatternItem> items = PatternList.Of(doc, PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines)), Clips(Song), n => SequenceOf(Song, n));
        Assert.Equal(["Block lead 4 2 n", "Sequence a 2 2 "], items.Select(i => $"{i.Kind} {i.Name} {i.Bars} {i.Clips} {i.Notes}"));
        Assert.Equal("#ff8000", items[1].Colour);
    }

    [Fact]
    public void What_the_middle_button_holds_stays_under_the_mouse() => WpfThread.Run(() =>
    {
        (TracksView view, _) = Shown(Song);
        view.Arrange(new Rect(0, 0, 1200, 120));   // not every track fits
        Point before = view.PlaceOf(6, 20);
        Assert.False(view.HandTo(new Point(100, 100)));   // nothing is held
        view.TakeHand(new Point(700, 100));
        Assert.True(view.HandTo(new Point(600, 70)));
        Assert.Equal((before.X - 100, before.Y - 30), (view.PlaceOf(6, 20).X, view.PlaceOf(6, 20).Y));
        view.HandTo(new Point(1100, 500));   // past the first bar and the first track: it stops there
        Point first = view.PlaceOf(1, 1);
        view.HandTo(new Point(1190, 900));
        Assert.Equal(first, view.PlaceOf(1, 1));
        view.HandTo(new Point(700, 100));   // back where it was taken
        Assert.Equal(before, view.PlaceOf(6, 20));
    });

    [Fact]
    public void A_drag_moves_a_clip_in_time_and_to_another_track_as_one_question() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        view.Press(view.PlaceOf(1, 6.5));
        view.DragTo(view.PlaceOf(3, 9.5), copy: false);
        view.Release();
        Assert.Equal(["move lead 8+4 track 3"], host.Asked);
    });

    [Theory]
    [InlineData(true, "clip|3|lead|1|8|4")]
    [InlineData(false, "clip|1|lead|1|5|4")]
    public void A_clip_stands_where_it_was_dropped_before_the_song_is_read_again_and_goes_back_when_it_was_refused(bool made, string place) => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        host.Makes = made;
        view.Press(view.PlaceOf(1, 6.5));
        view.DragTo(view.PlaceOf(3, 9.5), copy: false);
        view.Release();
        Assert.Contains(place, view.Places().Split('\n'));
    });

    [Fact]
    public void A_sound_goes_by_the_grid_and_a_pattern_by_whole_bars() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        host.Step = 0.25;
        view.Press(view.PlaceOf(1, 6.5));
        view.DragTo(view.PlaceOf(1, 7.8), copy: false);   // 1.3 bars
        view.Release();
        view.Press(view.PlaceOf(7, 8));
        view.DragTo(view.PlaceOf(7, 8.7), copy: false);
        view.Release();
        host.Tool = PlaylistTool.Cut;
        view.Press(view.PlaceOf(1, 2.55));
        Assert.Equal(["move lead 6.25+4 track 1", "move a 8+2 track 7", "cut lead 2.5"], host.Asked);
    });

    [Fact]
    public void A_drag_back_to_where_it_began_asks_nothing() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        view.Press(view.PlaceOf(1, 6.5));
        view.DragTo(view.PlaceOf(3, 9.5), copy: false);
        view.DragTo(view.PlaceOf(1, 6.5), copy: false);
        view.Release();
        Assert.Empty(host.Asked);
    });

    [Fact]
    public void A_clip_of_a_sequencer_does_not_go_before_its_block() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        view.Press(view.PlaceOf(6, 4));
        view.DragTo(view.PlaceOf(6, 1), copy: false);
        view.Release();
        Assert.Empty(host.Asked);
    });

    [Fact]
    public void The_pencil_places_the_chosen_pattern_over_the_bars_it_is_drawn_over() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        host.Tool = PlaylistTool.Draw;
        view.Press(view.PlaceOf(4, 2.5));
        view.Release();
        view.Drawn = new PatternItem(PatternKind.Sequence, "band", "band", "a", "a", 2, 2);
        view.Press(view.PlaceOf(4, 2.5));
        view.DragTo(view.PlaceOf(4, 6.5), copy: false);
        view.Release();
        Assert.Equal(["say", "place a 2,4,6 of 2 track 4"], host.Asked);
    });

    [Fact]
    public void Scissors_and_eraser_ask_and_mute_does_not() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        host.Tool = PlaylistTool.Cut;
        view.Press(view.PlaceOf(1, 3.1));
        host.Tool = PlaylistTool.Erase;
        view.Press(view.PlaceOf(1, 3.1));
        view.DragTo(view.PlaceOf(6, 3.5), copy: false);
        view.Release();
        host.Tool = PlaylistTool.Mute;
        view.Press(view.PlaceOf(6, 3.5));
        Assert.Equal(["cut lead 3", "remove lead 1, a 3"], host.Asked);
        Assert.Equal(6, Assert.Single(view.Muted));
    });

    [Fact]
    public void A_locked_song_shows_and_changes_nothing() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        host.Locked = true;
        view.Press(view.PlaceOf(1, 6.5));
        view.DragTo(view.PlaceOf(3, 9.5), copy: false);
        view.Release();
        Assert.Empty(host.Asked);
    });

    [Fact]
    public void The_preview_leaves_out_only_the_clips_of_the_muted_tracks()
    {
        string song = Song + "view {\n  on 2 lead\n  on 4 lead 5\n}\n";
        IReadOnlyList<TrackClip> clips = Clips(song);
        (string? one, string? error) = TrackPreview.Without(song, Context, clips, new HashSet<int> { 4, 7 }, SequenceOf);
        Assert.True(one is not null, error);
        Assert.Equal(["lead 1", "a 3"], Clips(one!).Select(c => $"{c.Name} {c.At}"));
        (string? all, error) = TrackPreview.Without(song, Context, clips, new HashSet<int> { 2, 4 }, SequenceOf);
        Assert.True(all is not null, error);
        AmpleDocument doc = Parser.Parse(all!, Spec);
        Assert.Contains("disabled", doc.Blocks.Single(b => b.Name == "lead").Flags);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void The_keys_of_the_Playlist_work_on_a_clip_and_Solo_twice_is_all() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        TrackClip clip = view.Clips.First(c => !c.Whole);
        int asked = host.Asked.Count;
        Assert.True(view.Do("pl-duplicate", clip));
        Assert.Equal(asked + 1, host.Asked.Count);
        Assert.StartsWith("copy", host.Asked[^1], StringComparison.Ordinal);
        Assert.False(view.Do("pl-chain", clip));
        view.Solo(clip.Track);
        Assert.DoesNotContain(clip.Track, view.Muted);
        view.Solo(clip.Track);
        Assert.Empty(view.Muted);
    });

    [Fact]
    public void A_pattern_of_the_list_is_dropped_on_a_track() => WpfThread.Run(() =>
    {
        (TracksView view, Host host) = Shown(Song);
        PatternItem item = new(PatternKind.Drums, "beat", "beat", "fill", "fill", 2, 0);
        Assert.False(view.Hang(item, new Point(5, 5)));
        Assert.True(view.Hang(item, view.PlaceOf(4, 5.5)));
        view.Release();
        Assert.Equal(["place fill 5 of 2 track 4"], host.Asked);
    });

    private sealed class Host : ITracksHost
    {
        public List<string> Asked { get; } = [];

        public bool Locked { get; set; }

        public PlaylistTool Tool { get; set; } = PlaylistTool.Select;

        public double Step { get; set; } = 1;

        public Color ColourOf(TrackClip clip) => Colors.SteelBlue;

        public NoteArt? NotesOf(TrackClip clip) => null;

        public bool Makes { get; set; } = true;

        public long Revision { get; private set; }

        public void Move(TrackClip clip, double at, double span, int track)
        {
            Asked.Add(FormattableString.Invariant($"move {clip.Name} {at}+{span} track {track}"));
            if (Makes) Revision++;
        }

        public void Copy(TrackClip clip, double at, int track) => Asked.Add($"copy {clip.Name} {at} track {track}");

        public void Place(PatternItem item, IReadOnlyList<int> places, int length, int track) => Asked.Add($"place {item.Name} {string.Join(',', places)} of {length} track {track}");

        public void Remove(IReadOnlyList<TrackClip> clips) => Asked.Add("remove " + string.Join(", ", clips.Select(c => $"{c.Name} {c.At}")));

        public void Cut(TrackClip clip, double bar) => Asked.Add(FormattableString.Invariant($"cut {clip.Name} {bar}"));

        public void Open(TrackClip clip) => Asked.Add("open");

        public void Chose(TrackClip clip)
        {
        }

        public void ClipMenu(TrackClip clip) => Asked.Add("clip menu");

        public void TrackMenu(int track) => Asked.Add("track menu");

        public void SectionMenu(IReadOnlyList<SongSection> sections, LoopRange? loop, int bar) => Asked.Add($"section menu {bar}");

        public void RenameSection(IReadOnlyList<SongSection> sections, int index) => Asked.Add($"rename section {sections[index].Name}");

        public void Rename(int track) => Asked.Add("rename");

        public void Seek(double bar) => Asked.Add("seek");

        public void Loop(LoopRange? range) => Asked.Add("loop");

        public void Hear(IReadOnlySet<int> muted) => Asked.Add("hear");

        public void Say(string why) => Asked.Add("say");
    }
}
