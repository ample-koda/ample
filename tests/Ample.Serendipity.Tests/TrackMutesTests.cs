using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>A muted track while the song plays: the lines whose clips all lie on muted tracks are silent in the mixer, a line that has another clip goes on.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class TrackMutesTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 12 {\n  notes 1:0:1:60:90\n}\n"
        + "synth a at 1 for 4, 9 for 4 {\n  from n.notes -> notes\n}\nsynth b at 5 for 4 {\n  from n.notes -> notes\n}\n"
        + "mixer mix {\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static readonly AmpleDocument Doc = Parser.Parse(Song, Spec);

    private static readonly PlaylistLayout Layout = PlaylistModel.Derive(Doc, Spec, [], PlaylistViewLines.Read(Doc.Lines));

    // a at bar 1 on track 1, a at bar 9 on another track, b on track 2
    private static IReadOnlyList<TrackClip> Clips(int second) =>
        [new(1, "a", 0, "a", 1, 4, "a"), new(second, "a", 1, "a", 9, 4, "a"), new(2, "b", 0, "b", 5, 4, "b")];

    private static int[] Silent(TrackMutes mutes) =>
        [.. SilentLines.PortsOf(Doc, Layout, mutes.Lines, new HashSet<string>()).Where(p => p.Key == "mix").SelectMany(p => p.Value.Ports())];

    [Fact]
    public void The_mixer_input_of_a_muted_track_is_silent_and_the_others_are_heard()
    {
        Assert.Equal([1], Silent(TrackMutes.Of(Layout.Lines, Clips(1), new HashSet<int> { 1 })));
        Assert.Equal([2], Silent(TrackMutes.Of(Layout.Lines, Clips(1), new HashSet<int> { 2 })));
        Assert.Equal([1, 2], Silent(TrackMutes.Of(Layout.Lines, Clips(1), new HashSet<int> { 1, 2 })));
        Assert.Empty(Silent(TrackMutes.Of(Layout.Lines, Clips(1), new HashSet<int>())));
        Assert.Empty(Silent(TrackMutes.Of(Layout.Lines, Clips(1), new HashSet<int> { 7 })));
    }

    [Fact]
    public void A_sound_with_a_clip_on_a_track_that_is_heard_goes_on_and_is_counted()
    {
        TrackMutes mutes = TrackMutes.Of(Layout.Lines, Clips(3), new HashSet<int> { 1 });
        Assert.Empty(Silent(mutes));
        Assert.Equal(1, mutes.Partly);
        Assert.Equal([1], Silent(TrackMutes.Of(Layout.Lines, Clips(3), new HashSet<int> { 1, 3 })));
    }

    [Fact]
    public void A_curve_on_a_muted_track_silences_nothing_and_keeps_nothing_heard()
    {
        CurvePart curve = new("gain", 0, 1, "auto(1:0, 4:1)", new AutoRange(0, 1, string.Empty), 0);
        IReadOnlyList<TrackClip> clips = [.. Clips(1), new(5, "a", 0, "a", 1, 4, "gain") { Curve = curve }];
        Assert.Empty(Silent(TrackMutes.Of(Layout.Lines, clips, new HashSet<int> { 5 })));
        Assert.Equal([1], Silent(TrackMutes.Of(Layout.Lines, clips, new HashSet<int> { 1 })));
    }

    [Fact]
    public void Every_change_of_the_mutes_is_told() => WpfThread.Run(() =>
    {
        TracksView view = new(new TracksManyTests.Host());
        int told = 0;
        view.MutesChanged += () => told++;
        view.Show(Doc.Project, Clips(1), new Dictionary<int, string>(), []);
        view.ToggleMute(1);
        view.Solo(2);
        view.ClearMutes();
        Assert.Equal(3, told);
        Assert.Empty(view.Muted);
    });
}
