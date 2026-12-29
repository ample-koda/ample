using Ample.Audio.Engine;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>The random curves of the curve block (plan/note-tools NT7): random(...) and walk(...). The golden numbers are the same as in web/lib/test/random-curves.test.mjs.</summary>
public sealed class RandomCurveTests
{
    private const int PerBar = 88200;
    private const int Rate = 44100;

    [Fact]
    public void Random_is_sample_and_hold_with_the_golden_values()
    {
        IReadOnlyList<(long Sample, int Value)> points = RandomCurves.Points("random(1, 200, 800, seed=7)", PerBar, Rate);
        Assert.Equal(514, points.Count);
        Assert.Equal([(0L, 518), (88199L, 518), (88200L, 505), (176399L, 505), (176400L, 770), (264599L, 770), (264600L, 412), (352799L, 412)], points.Take(8));
    }

    [Fact]
    public void Walk_moves_by_at_most_the_step_and_stays_between_low_and_high()
    {
        IReadOnlyList<(long Sample, int Value)> points = RandomCurves.Points("walk(0.5, 200, 800, 100, seed=7)", PerBar, Rate);
        Assert.Equal(513, points.Count);
        Assert.Equal([(0L, 500), (44100L, 597), (88200L, 565), (132300L, 549), (176400L, 573), (220500L, 666)], points.Take(6));
        for (int i = 1; i < points.Count; i++) Assert.InRange(Math.Abs(points[i].Value - points[i - 1].Value), 0, 100);
        Assert.All(points, p => Assert.InRange(p.Value, 200, 800));
    }

    [Fact]
    public void A_rate_in_seconds_and_the_seed_decide_the_curve()
    {
        IReadOnlyList<(long Sample, int Value)> seconds = RandomCurves.Points("random(0.5s, 0, 10, seed=1)", PerBar, Rate);
        Assert.Equal([(0L, 5), (22049L, 5), (22050L, 4), (44099L, 4), (44100L, 0), (66149L, 0)], seconds.Take(6));
        Assert.Equal(RandomCurves.Points("random(1, 0, 1000, seed=3)", PerBar, Rate), RandomCurves.Points("random(1, 0, 1000, seed=3)", PerBar, Rate));
        Assert.NotEqual(RandomCurves.Points("random(1, 0, 1000, seed=3)", PerBar, Rate), RandomCurves.Points("random(1, 0, 1000, seed=4)", PerBar, Rate));
    }

    [Fact]
    public void The_widest_bounds_of_a_whole_number_give_the_same_values_as_the_browser()
    {
        Assert.All(RandomCurves.Points("walk(1, -2000000000, 2000000000, 0, seed=1)", PerBar, Rate), p => Assert.Equal(0, p.Value));   // the middle, not past low
        Assert.Equal(
            [(0L, 597440862), (88199L, 597440862), (88200L, 1639088221), (176399L, 1639088221), (176400L, -1828124756), (264599L, -1828124756)],
            RandomCurves.Points("random(1, -2147483648, 2147483647, seed=7)", PerBar, Rate).Take(6));
        Assert.Equal(
            [(0L, 0), (88200L, -213369494), (176400L, -1942871164), (264600L, -2147483647), (352800L, -1758324415)],
            RandomCurves.Points("walk(1, -2147483647, 2147483647, 2147483647, seed=7)", PerBar, Rate).Take(5));
    }

    [Theory]
    [InlineData("random(1, -2147483649, 5, seed=1)")]
    [InlineData("random(1, 200, 800)")]
    [InlineData("random(1, 800, 200, seed=1)")]
    [InlineData("random(0, 1, 5, seed=1)")]
    [InlineData("random(0.0001, 1, 5, seed=1)")]
    [InlineData("random(1, 1, 5, seed=-1)")]
    [InlineData("walk(1, 1, 5, seed=1)")]
    [InlineData("walk(1, 1, 5, -2, seed=1)")]
    [InlineData("random(1, a, 5, seed=1)")]
    public void A_malformed_random_curve_is_refused_with_AMP5371(string text) =>
        Assert.Equal("AMP5371", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => RandomCurves.Points(text, PerBar, Rate)).DiagnosticCode);

    // #3229: the migration asks how many values a curve has before a song is built; it has to count what the build counts, also with later tempos and meters and from a later bar
    [Theory]
    [InlineData("tempo 120")]
    [InlineData("tempo 200  tempo 40 at 2")]
    [InlineData("tempo 40  tempo 200 at 2")]
    [InlineData("tempo 90  tempo 180 at 100  meter 7/8 at 9")]
    public void The_count_before_a_build_is_the_count_of_the_build(string tempo)
    {
        Ample.Language.SongClock song = Ample.Language.SongClock.Of(EngineRig.Parse($"composition \"x\" {{ ample 4  {tempo}  master-seed 1 }}\n").Project, Rate);
        foreach (int bar in new[] { 1, 5 })
        {
            Ample.Language.SongClock clock = song.From(bar);
            foreach (string rate in new[] { "0.01", "0.03", "0.04", "0.1", "1", "0.01s", "0.03s", "0.06s", "0.1s", "0.2s", "2s" })
            {
                string text = $"random({rate}, 0, 9, seed=1)";
                bool counted = Ample.Language.RandomCurveText.Read(text)!.ValuesOn(clock) >= Ample.Language.RandomCurveText.MaxValues;
                Assert.True(counted == Record.Exception(() => RandomCurves.Points(text, clock)) is Ample.Core.Abstractions.AmpleException, $"{tempo}, bar {bar}: {text}");
            }
        }
    }

    [Fact]
    public async Task The_curve_block_builds_the_same_values_as_the_browser_preview()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        int[] at = [0, 500, 999, 1000, 1500, 2000, 2999, 3000];
        (string Value, int[] Expected)[] cases =
        [
            ("random(1, 200, 800, seed=7)", [518, 518, 518, 518, 518, 505, 505, 505]),
            ("walk(0.5, 200, 800, 100, seed=7)", [500, 548, 596, 597, 581, 565, 550, 549]),
        ];
        foreach ((string value, int[] expected) in cases)
        {
            string text = "composition \"c\" { ample 1  tempo 120  master-seed 1 }\ncurve wobble at 1 for 4 {\n  value " + value + "\n}\n";
            BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(text));
            using Stream stream = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.First(b => b.Block == "wobble").TakeId!).Data.First(d => d.Role == "level").DataId);
            using MemoryStream bytes = new();
            stream.CopyTo(bytes);
            ControlCurve curve = ControlCurve.Decode(bytes.ToArray());
            Assert.Equal(expected, at.Select(i => curve.Values[i]));
        }
    }
}
