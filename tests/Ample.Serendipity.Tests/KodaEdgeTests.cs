using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Koda sinks into the nearest edge and jumps back as the web Koda does: the keyframes, lengths and timing functions are read from <c>web/styles/koda-layer.css</c>
/// and the places from <c>web/app/koda.js</c>, so a change there shows here. Pure numbers: no window is needed.
/// </summary>
public sealed class KodaEdgeTests
{
    private const double Left = 700, Top = 420, Width = 150, Height = 138.46, AreaWidth = 1000, AreaHeight = 600;

    private static readonly (double X, double Y) Away = (310, -77);

    private static string Css => File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "styles", "koda-layer.css"));

    private static string Js => File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "app", "koda.js"));

    private static double Number(string text) => double.Parse(text.StartsWith('.') ? "0" + text : text.Replace("-.", "-0."), CultureInfo.InvariantCulture);

    // the keyframes of an animation of the web file: where in the animation, and the shift and scale written there (--hx and --hy are the way out of sight)
    private static List<(double At, KodaSlide Pose)> Keyframes(string name)
    {
        Match all = Regex.Match(Css, "@keyframes " + name + @"\{((?:[^{}]*\{[^{}]*\})+)\}");
        Assert.True(all.Success, name + " is not in koda-layer.css");
        List<(double, KodaSlide)> keys = [];
        foreach (Match frame in Regex.Matches(all.Groups[1].Value, @"(\d+)%\{transform:([^}]*)\}"))
        {
            string transform = frame.Groups[2].Value;
            double tx = 0, ty = 0, sx = 1, sy = 1;
            if (Regex.Match(transform, @"translate\((var\(--hx\)|[^,]+),(var\(--hy\)|[^)]+)\)") is { Success: true } move)
            {
                tx = move.Groups[1].Value == "var(--hx)" ? Away.X : Number(move.Groups[1].Value.Replace("px", string.Empty));
                ty = move.Groups[2].Value == "var(--hy)" ? Away.Y : Number(move.Groups[2].Value.Replace("px", string.Empty));
            }

            if (Regex.Match(transform, @"scale\(([^,)]+)(?:,([^)]+))?\)") is { Success: true } scale)
            {
                sx = Number(scale.Groups[1].Value);
                sy = scale.Groups[2].Success ? Number(scale.Groups[2].Value) : sx;
            }

            keys.Add((Number(frame.Groups[1].Value) / 100, new KodaSlide(tx, ty, sx, sy)));
        }

        return keys;
    }

    private static (double Seconds, CubicBezier Ease) Timing(string rule)
    {
        Match m = Regex.Match(Css, Regex.Escape(rule) + @"[^}]*?([\d.]+)s cubic-bezier\(([^)]+)\)");
        Assert.True(m.Success, rule + " is not in koda-layer.css");
        double[] b = [.. m.Groups[2].Value.Split(',').Select(Number)];
        return (Number(m.Groups[1].Value), new CubicBezier(b[0], b[1], b[2], b[3]));
    }

    private static void Same(KodaSlide want, KodaSlide got, string what)
    {
        Assert.True(
            Math.Abs(want.Tx - got.Tx) < 1e-6 && Math.Abs(want.Ty - got.Ty) < 1e-6 && Math.Abs(want.Sx - got.Sx) < 1e-6 && Math.Abs(want.Sy - got.Sy) < 1e-6,
            $"{what}: the web has {want}, Koda has {got}");
    }

    [Theory]
    [InlineData("koda-hide", ".float.is-hiding{animation:koda-hide")]
    [InlineData("koda-appear", ".float.is-appearing{animation:koda-appear")]
    public void The_way_to_the_edge_and_back_has_the_keyframes_and_the_timing_of_the_web(string name, string rule)
    {
        bool hide = name == "koda-hide";
        List<(double At, KodaSlide Pose)> keys = Keyframes(name);
        Assert.Equal(4, keys.Count);
        (double seconds, CubicBezier ease) = Timing(rule);
        Assert.Equal(hide ? KodaEdge.HideSeconds : KodaEdge.AppearSeconds, seconds);
        KodaSlide At(double f) => hide ? KodaEdge.Hide(f, Away) : KodaEdge.Appear(f, Away);
        for (int i = 0; i < keys.Count; i++)
        {
            Same(keys[i].Pose, At(keys[i].At), $"{name} at {keys[i].At:P0}");
            if (i == 0) continue;
            // halfway between two keyframes the timing function of the web decides how far Koda is
            (double from, KodaSlide a) = keys[i - 1];
            (double to, KodaSlide b) = keys[i];
            double k = ease.At(0.5);
            KodaSlide half = new(a.Tx + ((b.Tx - a.Tx) * k), a.Ty + ((b.Ty - a.Ty) * k), a.Sx + ((b.Sx - a.Sx) * k), a.Sy + ((b.Sy - a.Sy) * k));
            Same(half, At((from + to) / 2), $"{name} halfway to {to:P0}");
        }
    }

    [Fact]
    public void Koda_goes_to_the_nearest_edge_and_not_always_to_the_right()
    {
        Assert.Contains("const d = { left: r.left, right: innerWidth - r.right, bottom: innerHeight - r.bottom, top: r.top };", Js, StringComparison.Ordinal);
        Assert.Equal(KodaSide.Left, KodaEdge.Nearest(20, 300, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal(KodaSide.Right, KodaEdge.Nearest(830, 300, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal(KodaSide.Top, KodaEdge.Nearest(400, 30, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal(KodaSide.Bottom, KodaEdge.Nearest(400, 440, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal(KodaSide.Left, KodaEdge.Nearest(10, 10, Width, Height, AreaWidth, AreaHeight));   // as near to two edges: the first of the web's list
    }

    [Fact]
    public void Out_of_sight_and_looking_out_are_where_the_web_puts_them()
    {
        Assert.Contains(
            "const gone = { left: -(r.left + r.width + 24), right: innerWidth - r.left + 24, top: -(r.top + r.height + 24), bottom: innerHeight - r.top + 24 };",
            Js, StringComparison.Ordinal);
        Assert.Contains("const keep = peek ? (edge === 'bottom' || edge === 'top' ? 64 : 46) : 0;", Js, StringComparison.Ordinal);
        Assert.Equal((-(Left + Width + 24), 0.0), KodaEdge.Gone(KodaSide.Left, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((AreaWidth - Left + 24, 0.0), KodaEdge.Gone(KodaSide.Right, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((0.0, -(Top + Height + 24)), KodaEdge.Gone(KodaSide.Top, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((0.0, AreaHeight - Top + 24), KodaEdge.Gone(KodaSide.Bottom, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((AreaWidth - Left + 24 - 46, 0.0), KodaEdge.Peek(KodaSide.Right, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((-(Left + Width + 24) + 46, 0.0), KodaEdge.Peek(KodaSide.Left, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((0.0, AreaHeight - Top + 24 - 64), KodaEdge.Peek(KodaSide.Bottom, Left, Top, Width, Height, AreaWidth, AreaHeight));
        Assert.Equal((0.0, -(Top + Height + 24) + 64), KodaEdge.Peek(KodaSide.Top, Left, Top, Width, Height, AreaWidth, AreaHeight));
    }

    [Fact]
    public void The_note_that_stays_sits_against_the_edge_where_Koda_was()
    {
        Assert.Contains(".koda-tab{position:fixed;pointer-events:auto;width:34px;height:34px", Css, StringComparison.Ordinal);
        Assert.Contains("`${Math.max(10, me.p.spot.top + 40)}px`", Js, StringComparison.Ordinal);
        Assert.Contains("`${me.p.spot.left + 60}px`", Js, StringComparison.Ordinal);
        Assert.Contains("const PULL = 70;", Js, StringComparison.Ordinal);
        Assert.Equal((AreaWidth - 34, Top + 40), KodaEdge.Tab(KodaSide.Right, Left, Top, AreaWidth, AreaHeight));
        Assert.Equal((0.0, Top + 40), KodaEdge.Tab(KodaSide.Left, Left, Top, AreaWidth, AreaHeight));
        Assert.Equal((Left + 60, 0.0), KodaEdge.Tab(KodaSide.Top, Left, Top, AreaWidth, AreaHeight));
        Assert.Equal((Left + 60, AreaHeight - 34), KodaEdge.Tab(KodaSide.Bottom, Left, Top, AreaWidth, AreaHeight));
        Assert.Equal((0.0, 10.0), KodaEdge.Tab(KodaSide.Left, Left, -200, AreaWidth, AreaHeight));   // never out of the window
        Assert.Equal((30.0, 250.0), KodaEdge.TabDrag(KodaSide.Right, AreaWidth - 30, 250, AreaWidth, AreaHeight));
        Assert.Equal((80.0, 400.0), KodaEdge.TabDrag(KodaSide.Bottom, 400, AreaHeight - 80, AreaWidth, AreaHeight));
    }

    [Fact]
    public void The_timers_of_the_web_are_the_lengths_Koda_keeps()
    {
        Assert.Contains("paintPresence(false); save(); }, 760);", Js, StringComparison.Ordinal);   // hidden after the animation of .75 s
        Assert.Contains("me.showThought?.(); }, 900);", Js, StringComparison.Ordinal);
        Assert.Equal(0.9, KodaEdge.AppearHoldSeconds);
        Assert.Contains(".float.is-peeking{transform:translate(var(--px),var(--py));transition:transform .5s cubic-bezier(.3,1.5,.5,1)}", Css, StringComparison.Ordinal);
        Assert.Equal(0.5, KodaEdge.PeekSeconds);
        KodaSlide half = KodaEdge.PeekOut(0.5, (100, 0), (54, 0));
        Assert.Equal(100 - (46 * new CubicBezier(0.3, 1.5, 0.5, 1).At(0.5)), half.Tx, 9);
        Assert.Equal(new KodaSlide(54, 0), KodaEdge.PeekOut(1, (100, 0), (54, 0)));
    }

    [Fact]
    public void With_reduced_motion_Koda_only_fades()
    {
        Assert.Contains("@media (prefers-reduced-motion:reduce){.koda.koda-layer .float.is-hiding{animation:none;opacity:0}", Css, StringComparison.Ordinal);
        Assert.Equal(new KodaSlide(Opacity: 0.5), KodaEdge.Hide(0.5, Away, still: true));
        Assert.Equal(new KodaSlide(Opacity: 0), KodaEdge.Hide(1, Away, still: true));
        Assert.Equal(new KodaSlide(Opacity: 0.25), KodaEdge.Appear(0.25, Away, still: true));
        Assert.Equal(KodaSlide.None, KodaEdge.Appear(1, Away, still: true));
        Assert.Equal(new KodaSlide(54, 0), KodaEdge.PeekOut(0.1, (100, 0), (54, 0), still: true));
    }

    [Fact]
    public void A_way_back_that_starts_halfway_the_way_out_goes_on_from_where_Koda_is()
    {
        KodaSlide was = KodaEdge.Hide(0.6, Away);
        KodaSlide first = KodaEdge.Appear(0, Away);
        Same(was, KodaEdge.From(first, first, was, 0), "the first frame");
        KodaSlide later = KodaEdge.Appear(0.5, Away);
        Assert.Equal(later, KodaEdge.From(later, first, was, 0.5));   // after the first part the animation is the web's own
        Assert.Equal(later, KodaEdge.From(later, first, first, 0.1));   // nothing ran before: the web's own from the start
    }

    [Fact]
    public void The_jump_back_is_koda_jump_twice_and_then_Koda_stands()
    {
        string css = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "styles", "koda.css"));
        Assert.Contains(".koda .pet[data-emo=jump] .all{animation:koda-jump .95s cubic-bezier(.3,.9,.4,1) 2}", css, StringComparison.Ordinal);
        Assert.Contains(
            "@keyframes koda-jump{0%{transform:scale(1.12,.86)}28%{transform:translateY(-58px) scale(.92,1.12) rotate(-4deg)}60%{transform:translateY(0) scale(1.12,.86)}"
            + "78%{transform:scale(.97,1.04)}100%{transform:none}}", css, StringComparison.Ordinal);
        Assert.Equal((0.95, 2), (KodaMotion.JumpSeconds, KodaMotion.JumpTimes));
        KodaPose top = KodaMotion.Body("jump", 0.95 * 0.28);
        Assert.Equal((-58.0, 0.92, 1.12, -4.0), (Math.Round(top.Ty, 6), Math.Round(top.Sx, 6), Math.Round(top.Sy, 6), Math.Round(top.Rot, 6)));
        Assert.Equal(-58, KodaMotion.Body("jump", 0.95 + (0.95 * 0.28)).Ty, 6);   // the second jump
        Assert.Equal(new KodaPose(1), KodaMotion.Body("jump", 1.9));   // it ended: no pose stays
        Assert.Equal(new KodaPose(1), KodaMotion.Body("jump", 30));
        Assert.Equal(1.12, KodaMotion.Body("jump", 0).Sx, 6);
    }
}
