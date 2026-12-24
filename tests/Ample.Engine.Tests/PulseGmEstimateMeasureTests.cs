using System.Diagnostics;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Measurement (runs only with AMPLE_EST_SONG): how far the level of a gm take guessed from its first seconds is from the exact one, and what each costs.
/// </summary>
public sealed class PulseGmEstimateMeasureTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_level_from_the_first_seconds()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_EST_SONG") is not { Length: > 0 } song) return;
        PulseSeekListenTests.Scenario sc = await PulseSeekListenTests.BuildSongAsync(song, output);
        Planner planner = new(EngineRig.Spec, sc.Doc, sc.Notes, sc.Bars, 0, Start.Reconstruct) { ProjectRoot = sc.ProjectRoot, Controls = sc.Controls };
        string log = Environment.GetEnvironmentVariable("AMPLE_EST_LOG")!;
        foreach (BlockNode block in sc.Doc.Blocks.Where(b => !b.Skipped && b.Type == "gm"))
        {
            long exact = 0;
            List<string> row = [];
            foreach (int seconds in new[] { 0, 4, 16, 64 })
            {
                SoundFontStream.EstimateFrames = seconds * 44100;
                byte[]? notes = block.Froms.FirstOrDefault(f => f.Input == "notes") is { } from && sc.Notes.TryGetValue(from.Block, out byte[]? n) ? n : null;
                Stopwatch watch = Stopwatch.StartNew();
                // no measures: every twin runs its own pass
                IStreamingInstrument? twin = StreamingInstruments.Create(
                    block, EngineRig.Spec.Templates[block.Type], notes, planner.Timing(1, sc.Bars), BuildEngine.EffectiveBars(block, sc.Doc, Ample.Audio.Engine.BuildFiles.None, EngineRig.Spec),
                    BuildEngine.SongSeed(sc.Doc, block), sc.ProjectRoot);
                double took = watch.Elapsed.TotalSeconds;
                if (twin is not SoundFontStream font)
                {
                    row.Add("no twin");
                    break;
                }

                long unity = font.Measured[0].Unity;
                if (seconds == 0) exact = unity;
                string off = seconds == 0 || unity <= 0 || exact <= 0 ? string.Empty : $" {20 * Math.Log10((double)exact / unity):+0.0;-0.0;0.0} dB";
                row.Add(seconds == 0 ? $"exact {took:0.00} s" : $"first {seconds} s: {took:0.00} s{off}");
            }

            SoundFontStream.EstimateFrames = 0;
            File.AppendAllText(log, $"{block.Name}: {string.Join(" | ", row)}" + Environment.NewLine);
        }
    }
}
