using System.Diagnostics;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>Measurement (runs only with AMPLE_FOLLOW_SONG): what each follow of a first-ever play costs, one after the other and all at once, with and without a segment store.</summary>
public sealed class PulseFollowMeasureTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Follows_one_by_one_and_at_once()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_FOLLOW_SONG") is not { Length: > 0 } song) return;
        PulseSeekListenTests.Scenario sc = await PulseSeekListenTests.BuildSongAsync(song, output);
        int bar = Ample.Engine.Engine.BuildEngine.Clock(sc.Doc).SamplesPerBar;
        string log = Environment.GetEnvironmentVariable("AMPLE_FOLLOW_LOG")!;
        void Say(string row) => File.AppendAllText(log, row + Environment.NewLine);
        BlockNode[] follows = [.. sc.Doc.Blocks.Where(b => b.Type == "follow" && !b.Skipped)];
        Dictionary<string, byte[]> reference = [];
        string mode = Environment.GetEnvironmentVariable("AMPLE_FOLLOW_MODE") ?? "serial";
        SegmentStore? store = mode.Contains("store", StringComparison.Ordinal) ? new SegmentStore(4L << 30, bar, maxSegmentBars: 1) : null;
        Planner planner = new(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, new StateLedger()) { ProjectRoot = sc.ProjectRoot };
        Stopwatch all = Stopwatch.StartNew();
        // "cheap-ledger" / "cheap-plain": what the first play measures up front, with the planner as it is or with one that keeps no states
        if (mode.StartsWith("cheap", StringComparison.Ordinal))
        {
            BlockNode[] cheap = [.. follows.Where(f => Ample.Audio.Streaming.StreamingInstruments.Types.Contains(sc.Doc.Blocks.First(b => b.Name == f.Froms.First(x => !x.Disabled).Block).Type))];
            Parallel.ForEach(cheap, new ParallelOptions { MaxDegreeOfParallelism = 8 }, f =>
            {
                Stopwatch one = Stopwatch.StartNew();
                _ = (mode == "cheap-plain"
                    ? new Planner(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, P.FromStart, Start.Sequential) { ProjectRoot = sc.ProjectRoot } : planner.Fork()).FollowControl(f.Name, "level");
                Say($"{mode}: {f.Name} took {one.Elapsed.TotalSeconds:0.00} s");
            });
            Say($"{mode}: {cheap.Length} cheap follows after {all.Elapsed.TotalSeconds:0.00} s");
            return;
        }

        if (mode.StartsWith("prepare", StringComparison.Ordinal))
        {
            planner.PrepareInstruments();
            Say($"{mode}: instruments prepared after {all.Elapsed.TotalSeconds:0.00} s");
        }

        void One(BlockNode follow, Planner front)
        {
            Stopwatch watch = Stopwatch.StartNew();
            _ = front.FollowControl(follow.Name, "level");
            Say($"{mode}: {follow.Name} listens to {follow.Froms.First(f => !f.Disabled).Block}, {front.Length(follow.Froms.First(f => !f.Disabled).Block) / 44100} s of audio, "
                + $"took {watch.Elapsed.TotalSeconds:0.00} s (done at {all.Elapsed.TotalSeconds:0.00} s)");
        }

        if (mode.Contains("parallel", StringComparison.Ordinal)) Parallel.ForEach(follows, new ParallelOptions { MaxDegreeOfParallelism = 8 }, f => One(f, planner.Fork()));
        else foreach (BlockNode f in follows) One(f, planner);
        Say($"{mode}: all {follows.Length} follows after {all.Elapsed.TotalSeconds:0.00} s; instruments {planner.InstrumentTime.TotalSeconds:0.0} thread-s, "
            + $"effects {planner.EffectTime.TotalSeconds:0.0} thread-s")
            ;
    }
}
