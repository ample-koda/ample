using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A curve of a parameter as clips on the tracks: what moves is a clip, what stands still is not.</summary>
public sealed class CurveClipsTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static IReadOnlyList<AutoPoint> Points(string text) => AutomationModel.Parse("auto(" + text + ")")!;

    private static string Text(IReadOnlyList<AutoPoint>? points) => points is null ? "none" : AutomationModel.Format(points);

    [Theory]
    [InlineData("1:20 hold, 5:20, 9:80, 20:80, 24:20", "5+4 20+4")]   // the value at the start is no clip
    [InlineData("1:0 hold, 9:50 hold, 12:0 hold", "9+1 12+1")]   // a value that is only set is a clip of a bar
    [InlineData("1:0, 1.5:50 hold, 2:0", "1+1")]   // steps close together stay one clip
    [InlineData("1:30, 9:30", "1+8")]
    [InlineData("1:0, 9:50", "1+8")]
    public void Only_what_moves_is_a_clip(string curve, string clips) =>
        Assert.Equal(clips, string.Join(' ', CurveClips.Pieces(Points(curve)).Select(p => FormattableString.Invariant($"{p.At}+{p.Span}"))));

    [Fact]
    public void A_clip_moves_and_the_rest_of_the_curve_stays()
    {
        IReadOnlyList<AutoPoint> curve = Points("1:20 hold, 5:20, 9:80, 20:80, 24:20");
        Assert.Equal(Text(Points("1:20 hold, 7:20, 11:80, 20:80, 24:20")), Text(CurveClips.Moved(curve, 1, 2, 2)));
        Assert.Equal(Text(Points("1:20 hold, 5:20, 13:80, 20:80, 24:20")), Text(CurveClips.Moved(curve, 1, 2, 0, 2)));
        Assert.Null(CurveClips.Moved(curve, 1, 2, 12));   // the next clip is in the way
        Assert.Null(CurveClips.Moved(curve, 1, 2, -5));   // before the song
    }

    [Fact]
    public void A_copy_does_not_change_what_was_heard_before_it()
    {
        IReadOnlyList<AutoPoint> curve = Points("1:20 hold, 5:20, 9:80, 40:80");
        IReadOnlyList<AutoPoint> made = CurveClips.Copied(curve, 1, 2, 20);
        Assert.Equal(Text(Points("1:20 hold, 5:20, 9:80 hold, 20:20, 24:80 hold, 40:80")), Text(made));
        foreach (double bar in new[] { 1.0, 5, 7, 9, 15, 19.9 }) Assert.Equal(AutomationModel.ValueAt(curve, bar), AutomationModel.ValueAt(made, bar));
    }

    [Fact]
    public void A_clip_that_is_deleted_leaves_the_value_before_it()
    {
        IReadOnlyList<AutoPoint> curve = Points("1:20 hold, 5:20, 9:80, 20:80, 24:20");
        IReadOnlyList<AutoPoint>? left = CurveClips.Without(curve, 1, 2);
        Assert.Equal(20, AutomationModel.ValueAt(left!, 15));
        Assert.Null(CurveClips.Without(Points("1:0, 9:50"), 0, 1));
    }

    [Fact]
    public void Every_curve_of_a_song_has_a_track_of_its_own_and_the_one_the_view_block_says()
    {
        const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 16 {\n}\nfilter dark {\n  cutoff auto(1:200, 9:4000)\n  from lead.audio -> audio\n}\n"
            + "volume soft {\n  gain auto(1:0 hold, 5:-12 hold)\n  from dark.audio -> audio\n}\nmaster out {\n  from soft.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Spec);
        IReadOnlyList<TrackClip> clips = CurveClips.Of(doc, Spec, ViewLines.Parse(Song), []);
        Assert.Equal(["dark.cutoff 1 1+8", "soft.gain 2 5+1"], clips.Select(c => FormattableString.Invariant($"{c.Key.Block} {c.Track} {c.At}+{c.Span}")));
        string placed = ViewEdits.ClipTrack(Song, 7, "dark.cutoff", null).Text!;
        Assert.Equal(7, CurveClips.Of(Parser.Parse(placed, Spec), Spec, ViewLines.Parse(placed), []).First(c => c.Block == "dark").Track);
        Assert.DoesNotContain(Parser.Parse(placed, Spec).Diagnostics, d => d.Severity == Severity.Error);
    }
}
