using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The second note, the beam and the little notes of a thinking Koda come and go as on the web (the transitions of <c>web/styles/koda.css</c>), and the little
/// notes hop at the web's pace. The lines of the web file are asserted, so a change there shows here.
/// </summary>
public sealed class KodaThinkTests
{
    private static string Css => File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "styles", "koda.css"));

    [Fact]
    public void The_things_of_thinking_come_in_as_the_transitions_of_the_web()
    {
        string css = Css;
        Assert.Contains(".koda .note2{opacity:0;transform:translateX(46px);transition:opacity .35s,transform .55s cubic-bezier(.3,1.6,.5,1)}", css, StringComparison.Ordinal);
        Assert.Contains(".koda .beam{stroke-dasharray:100;stroke-dashoffset:100;transition:stroke-dashoffset .5s .25s ease-out}", css, StringComparison.Ordinal);
        Assert.Contains(".koda .walkers{opacity:0;transition:opacity .3s .5s}", css, StringComparison.Ordinal);
        Assert.Equal(new KodaThink(0, 46, 0, 0), KodaMotion.Think(0, thinking: true));
        KodaThink early = KodaMotion.Think(0.175, thinking: true);
        Assert.Equal(CubicBezier.Ease.At(0.5), early.Note, 9);
        Assert.Equal(46 * (1 - new CubicBezier(0.3, 1.6, 0.5, 1).At(0.175 / 0.55)), early.NoteX, 9);
        Assert.Equal((0.0, 0.0), (early.Beam, early.Walkers));   // the beam waits .25 s, the little notes .5 s
        KodaThink half = KodaMotion.Think(0.5, thinking: true);
        Assert.Equal(1, half.Note);
        Assert.Equal(Math.Min(1, 100 * CubicBezier.EaseOut.At(0.5) / Math.Sqrt((81 * 81) + (18 * 18))), half.Beam, 9);
        Assert.Equal(0, half.Walkers);
        Assert.Equal(CubicBezier.Ease.At(0.5), KodaMotion.Think(0.65, thinking: true).Walkers, 9);
        Assert.True(KodaMotion.Think(0.4, thinking: true).NoteX < 0, "the note overshoots its place: the bounce of the web's timing function");
        Assert.Equal(KodaThink.There, KodaMotion.Think(KodaMotion.ThinkSeconds, thinking: true));
    }

    [Fact]
    public void They_go_the_same_way_when_Koda_stops_thinking()
    {
        Assert.Equal(KodaThink.There, KodaMotion.Think(0, thinking: false));
        KodaThink going = KodaMotion.Think(0.175, thinking: false);
        Assert.Equal(1 - CubicBezier.Ease.At(0.5), going.Note, 9);
        Assert.Equal((1.0, 1.0), (going.Beam, going.Walkers));
        Assert.Equal(new KodaThink(0, 46, 0, 0), KodaMotion.Think(KodaMotion.ThinkSeconds, thinking: false));
    }

    [Fact]
    public void A_little_note_hops_up_in_35_hundredths_and_the_same_way_back()
    {
        Assert.Contains(".koda .hop{animation:koda-walkhop .35s ease-out infinite alternate}", Css, StringComparison.Ordinal);
        Assert.Contains("@keyframes koda-walkhop{from{transform:translateY(0)}to{transform:translateY(-6px)}}", Css, StringComparison.Ordinal);
        string art = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "app", "koda-art.js"));
        Assert.Contains("<g class=\"hop\" style=\"animation-delay:-.17s\">", art, StringComparison.Ordinal);
        Assert.Equal(0, KodaMotion.WalkHop(0), 9);
        Assert.Equal(-6 * CubicBezier.EaseOut.At(0.5), KodaMotion.WalkHop(0.175), 9);
        Assert.Equal(-6, KodaMotion.WalkHop(0.35), 9);
        Assert.Equal(KodaMotion.WalkHop(0.175), KodaMotion.WalkHop(0.525), 9);   // alternate: the way back is the way up, backwards
        Assert.Equal(0, KodaMotion.WalkHop(0.7), 9);
        Assert.Equal(KodaMotion.WalkHop(0.17), KodaMotion.WalkHop(0, ahead: 0.17), 9);
    }
}
