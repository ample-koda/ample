using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Ample.Engine.Engine;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Measurement (runs only with AMPLE_LIVE_SONG): a live start, every block begun at the same frame, a lead of N bars before the place, instruments made in parallel and a
/// block that several read made once. The time to the first bar at the place, and how far that bar is from Build. AMPLE_LIVE_PLACES, AMPLE_LIVE_LEADS, AMPLE_LIVE_LOG.
/// </summary>
public sealed class PulseLiveStartMeasureTests(ITestOutputHelper output)
{
    private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    [Fact]
    public async Task Every_block_begins_at_the_same_place()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_LIVE_SONG") is not { Length: > 0 } song) return;
        PulseSeekListenTests.Scenario sc = await PulseSeekListenTests.BuildSongAsync(song, output);
        int bar = BuildEngine.Clock(sc.Doc).SamplesPerBar;
        void Say(string row)
        {
            output.WriteLine(row);
            File.AppendAllText(Env("AMPLE_LIVE_LOG", "live.log"), DateTime.Now.ToString("HH:mm:ss ", CultureInfo.InvariantCulture) + row + Environment.NewLine);
        }

        string[] instruments = [.. sc.Doc.Blocks.Where(b => !b.Skipped && Ample.Audio.Streaming.StreamingInstruments.Types.Contains(b.Type)).Select(b => b.Name)];
        Say($"LIVE song built: {sc.Doc.Blocks.Count} blocks, {instruments.Length} instruments, bar {bar / 44100.0:0.00} s");
        foreach (double place in Env("AMPLE_LIVE_PLACES", "30").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)))
        {
            foreach (int lead in Env("AMPLE_LIVE_LEADS", "1").Split(',').Select(x => int.Parse(x, CultureInfo.InvariantCulture)))
            {
                long a = (long)(place * 44100), from = Math.Max(0, a - (lead * (long)bar)), b = a + bar;
                Planner planner = new(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, 0, Start.Reconstruct)
                {
                    ProjectRoot = sc.ProjectRoot,
                    Controls = sc.Controls,
                    Made = new ConcurrentDictionary<(string, long, long), Lazy<short[][]>>(),
                };
                Stopwatch watch = Stopwatch.StartNew();
                if (Env("AMPLE_LIVE_PREPARE", "0") == "1")
                {
                    int prepared = planner.PrepareInstruments();
                    Say($"LIVE prepared {prepared} SoundFont instruments in {watch.Elapsed.TotalSeconds:0.00} s");
                    watch.Restart();
                }

                int ahead = 0;
                Parallel.ForEach(instruments, new ParallelOptions { MaxDegreeOfParallelism = 8 }, name =>
                {
                    try
                    {
                        if (b <= planner.Length(name))
                        {
                            _ = planner.Fork().Range(name, from, b);
                            Interlocked.Increment(ref ahead);
                        }
                    }
                    catch (Exception e) when (e is NotSupportedException or InvalidOperationException)
                    {
                        // an instrument that is not under the master, or one the planner refuses: the pass below says so when it matters
                    }
                });
                double instrumentsDone = watch.Elapsed.TotalSeconds;
                short[][] got = planner.Range(sc.Master, from, b);
                double done = watch.Elapsed.TotalSeconds;
                int differ = 0, largest = 0;
                for (int c = 0; c < 2; c++)
                {
                    for (long i = a; i < b; i++)
                    {
                        int d = Math.Abs(got[c][i - from] - sc.Wanted[c][i]);
                        if (d == 0) continue;
                        differ++;
                        largest = Math.Max(largest, d);
                    }
                }

                Say($"LIVE at {place:0.0} s, lead {lead} bars: first bar after {done:0.00} s ({ahead} instruments in parallel in {instrumentsDone:0.00} s), "
                    + $"{differ} samples differ (largest {largest}), {(done > 0 ? (b - from) / 44100.0 / done : 0):0.0}x real time");
            }
        }
    }
}
