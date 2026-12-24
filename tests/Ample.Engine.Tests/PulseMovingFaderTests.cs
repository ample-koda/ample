using System.Diagnostics;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A bus whose fader moves (#2174): segment Pulse plays it as Build does in every mode. Before, the planner refused the bus, so Exact played nothing and Dynamic and
/// Quick turned the refused bus into silence, which made the whole song silent behind it.
/// </summary>
public sealed class PulseMovingFaderTests(ITestOutputHelper output)
{
    // full until bar 4, down to nothing at bar 5, nothing after: what the listener hears at bar 2 is the lead, at bar 6 is silence
    private static string Song(string curve) => P.Header()
        + "midi-clip chords at 1 for 8 {\n  chords Am F C G Am F C G\n}\n"
        + "synth lead at 1 for 8 {\n  from chords.notes -> notes\n}\n"
        + $"bus group {{\n  fader auto(1:100, 4:100, 5:0, 8:0)\n  fader-curve {curve}\n  from lead.audio -> audio1\n}}\n"
        + "master master {\n  from group.audio -> audio\n}\n";

    private static short[][] Heard(PulseSession session, long from, long frames)
    {
        session.Input.Seek(from);
        short[] l = new short[frames], r = new short[frames], left = new short[512], right = new short[512];
        long got = 0;
        Stopwatch watch = Stopwatch.StartNew();
        while (got < frames && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            int take = (int)Math.Min(n, frames - got);
            Array.Copy(left, 0, l, got, take);
            Array.Copy(right, 0, r, got, take);
            got += take;
        }

        Assert.True(got == frames, $"only {got} of {frames} frames came in 60 s; refused: {session.Failure ?? "no"}");
        return [l, r];
    }

    private static long Loud(short[][] x, int from = 0) => x[0].Skip(from).Count(v => v != 0) + x[1].Skip(from).Count(v => v != 0);

    [Theory]
    [InlineData(PulseMode.Exact, "linear")]
    [InlineData(PulseMode.Exact, "nectar")]
    [InlineData(PulseMode.Dynamic, "nectar")]
    [InlineData(PulseMode.Quick, "linear")]
    [Trait("Speed", "Slow")]
    public async Task A_bus_whose_fader_moves_is_heard_as_Build_makes_it(PulseMode mode, string curve)
    {
        string song = Song(curve);
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        short[][] want = P.Take(rig, report, "master");
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(
            rig.Engine, rig.Bank, EngineRig.Spec, EngineRig.Parse(song), rig.ProjectRoot, PulseOptions.Default with { Mode = mode }, null,
            line => { lock (told) told.Add(line); }, CancellationToken.None);

        long full = P.Bar + 4321, gone = (5 * (long)P.Bar) + 777;   // inside bar 2 (fader at 100 %), inside bar 6 (fader at 0)
        short[][] loud = Heard(session, full, P.Bar), quiet = Heard(session, gone, P.Bar);
        lock (told)
        {
            foreach (string line in told.Where(l => !l.StartsWith("adaptive:", StringComparison.Ordinal))) output.WriteLine(line);
        }

        short[][] built = [want[0][(int)gone..(int)(gone + P.Bar)], want[1][(int)gone..(int)(gone + P.Bar)]];
        output.WriteLine($"{mode} {curve}: bar 2 {Loud(loud)} samples not zero, bar 6 {Loud(quiet)}; build bar 6 {Loud(built)}");
        Assert.Null(session.Failure);
        Assert.True(Loud(loud) > P.Bar, $"{mode}: the bus is silent where its fader is at 100 %");
        Assert.Equal(0, Loud(quiet));   // the fader is applied, not left out: at 0 the bus is silent, as in Build
        if (mode == PulseMode.Exact)
        {
            Assert.Equal(0, P.Differ(loud, want, full, full + P.Bar));   // Exact is Build's master bit for bit
            Assert.Equal(0, P.Differ(quiet, want, gone, gone + P.Bar));
            // inside bar 4 the fader goes down, where the nectar law and a straight line differ: Pulse follows the curve of the song bit for bit
            long ramp = (3 * (long)P.Bar) + 4321;
            short[][] down = Heard(session, ramp, P.Bar);
            Assert.Equal(0, P.Differ(down, want, ramp, ramp + P.Bar));
            string other = curve == "nectar" ? "linear" : "nectar";
            short[][] otherBuilt = P.Take(rig, await rig.Engine.BuildAsync(EngineRig.Parse(Song(other))), "master");
            short[][] otherDown = [otherBuilt[0][(int)ramp..(int)(ramp + P.Bar)], otherBuilt[1][(int)ramp..(int)(ramp + P.Bar)]];
            int apart = P.Differ(otherDown, want, ramp, ramp + P.Bar);
            output.WriteLine($"bar 4: {apart} samples differ between the {curve} and {other} builds");
            Assert.True(apart > P.Bar / 2, $"bar 4: the {curve} and {other} builds are nearly the same ({apart} samples differ)");
        }
    }
}
