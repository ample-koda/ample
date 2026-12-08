using System.Diagnostics;
using System.Globalization;
using Ample.Engine.Engine;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Measurement (runs only with AMPLE_WHERE_SONG): which blocks of a quick start differ from the exact planner over a place, per lead, and where the difference starts.
/// AMPLE_WHERE_PLACE in seconds, AMPLE_WHERE_LEADS, AMPLE_WHERE_LOG.
/// </summary>
public sealed class PulseWhereOffMeasureTests(ITestOutputHelper output)
{
    private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    [Fact]
    public async Task Blocks_off_at_a_place()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_WHERE_SONG") is not { Length: > 0 } song) return;
        PulseSeekListenTests.Scenario sc = await PulseSeekListenTests.BuildSongAsync(song, output);
        void Say(string row) => File.AppendAllText(Env("AMPLE_WHERE_LOG", "where.log"), DateTime.Now.ToString("HH:mm:ss ", CultureInfo.InvariantCulture) + row + Environment.NewLine);
        int bar = BuildEngine.Clock(sc.Doc).SamplesPerBar;
        long a = (long)(double.Parse(Env("AMPLE_WHERE_PLACE", "246"), CultureInfo.InvariantCulture) * 44100) / bar * bar, b = a + (2L * bar);
        Planner planner = new(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), new SegmentStore(4L << 30, bar, maxSegmentBars: 1), new StateLedger())
        {
            ProjectRoot = sc.ProjectRoot,
            Controls = sc.Controls,
        };
        Stopwatch watch = Stopwatch.StartNew();
        foreach (int lead in Env("AMPLE_WHERE_LEADS", "4").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)))
        {
            ApproximateResult made = planner.ApproxRange(sc.Master, a, b, lead, 8, true, null, CancellationToken.None);
            Say($"lead {lead}: quick made in {watch.Elapsed.TotalSeconds:0.0} s; refused {string.Join(", ", made.Refused.Keys.Take(8))}");
            IReadOnlyList<Ample.Engine.Segments.QuickDeviation> found = planner.CheckApproximate(sc.Master, made, a, b, CancellationToken.None);
            Say($"lead {lead}: compared after {watch.Elapsed.TotalSeconds:0.0} s: {found.Count} blocks differ; master largest {found.FirstOrDefault(d => d.Type == "master")?.Largest}");
            // a difference of one step is rounding: only what is bigger says where to look
            foreach (Ample.Engine.Segments.QuickDeviation d in found.Where(d => d.Cause && d.Largest > 30).OrderByDescending(d => d.Largest).Take(10)) Say("  " + d);
            foreach (Ample.Engine.Segments.QuickDeviation d in found.Where(d => !d.Cause && d.Type != "master").OrderByDescending(d => d.Largest).Take(10)) Say("  " + d);
        }
    }
}
