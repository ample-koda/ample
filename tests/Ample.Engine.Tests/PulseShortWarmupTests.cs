using System.Diagnostics;
using Ample.Engine.Engine;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Measurement (runs only with AMPLE_WARMUP_SONG): what a jump costs and how far it is from Build when the effects start only N bars before the place instead of
/// at the start of the song. AMPLE_WARMUP_PLACES in seconds, AMPLE_PULSE_LISTEN_CACHE the bank of the full Build.
/// </summary>
public sealed class PulseShortWarmupTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Start_the_effects_a_few_bars_back()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_WARMUP_SONG") is not { Length: > 0 } song) return;
        PulseSeekListenTests.Scenario sc = await PulseSeekListenTests.BuildSongAsync(song, output);
        int bar = BuildEngine.Clock(sc.Doc).SamplesPerBar;
        // each row also goes to a file at once, so a run that is stopped keeps what it measured
        void Say(string row)
        {
            output.WriteLine(row);
            if (Environment.GetEnvironmentVariable("AMPLE_WARMUP_LOG") is { Length: > 0 } log) File.AppendAllText(log, DateTime.Now.ToString("HH:mm:ss ", System.Globalization.CultureInfo.InvariantCulture) + row + Environment.NewLine);
        }

        Say("WARM song built");
        // every place once before the timing, so files and code are warm and the rows compare
        foreach (double place in Environment.GetEnvironmentVariable("AMPLE_WARMUP_PLACES")!.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)))
        {
            foreach (int back in (Environment.GetEnvironmentVariable("AMPLE_WARMUP_BACKS") ?? "0,0,1,2,4,8,16").Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)))
            {
                Planner planner = new(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, back * (long)bar, Start.Reconstruct) { ProjectRoot = sc.ProjectRoot, Controls = sc.Controls };
                long a = (long)(place * 44100), b = a + (4L * bar);
                Say($"WARM start {place:0.0} s, {back} bars back");
                Stopwatch watch = Stopwatch.StartNew();
                short[][] got = planner.Range(sc.Master, a, a + bar);
                double first = watch.Elapsed.TotalSeconds;
                Say($"WARM first bar of {place:0.0} s, {back} back, after {first:0.00} s");
                int differ = P.Differ(got, sc.Wanted, a, a + bar);
                int worst = 0;
                for (int c = 0; c < 2; c++)
                    for (int i = 0; i < got[c].Length; i++) worst = Math.Max(worst, Math.Abs(got[c][i] - sc.Wanted[c][a + i]));
                int later = P.Differ(planner.Range(sc.Master, b - bar, b), sc.Wanted, b - bar, b);
                Say($"WARM at {place:0.0} s, {back} bars back: first bar in {first:0.00} s, {differ} samples differ (largest {worst} of 32767), fourth bar {later} differ");
            }
        }
    }
}
