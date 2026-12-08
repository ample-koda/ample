using System.Diagnostics;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Review 5, finding 3: what opening a song with fallback takes costs. Runs only with AMPLE_MEASURE=1 (VM or a quiet machine); writes the numbers to the test output.
/// AMPLE_MEASURE_BARS sets the length (default 150 bars, 5 minutes at 120 BPM).
/// </summary>
public sealed class PulseOpenMeasureTests(ITestOutputHelper output)
{
    private static string Song(int bars, int mixed)
    {
        System.Text.StringBuilder s = new(P.Header());
        s.Append("drum-voice pad {\n  voice kick {\n    preset 808-kick\n  }\n  voice snare {\n    preset 909-snare\n  }\n  voice hat {\n    preset 808-hat\n  }\n}\n");
        for (int i = 0; i < 4; i++)
        {
            s.Append(System.Globalization.CultureInfo.InvariantCulture, $"drums d{i} at 1 for {bars} {{\n  kit synth:pad\n  pattern \"kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.\"\n}}\n");
        }

        s.Append("mixer mix {\n");
        for (int i = 0; i < mixed; i++) s.Append(System.Globalization.CultureInfo.InvariantCulture, $"  from d{i}.audio -> audio{i + 1}\n");
        s.Append("}\nmaster master {\n  from mix.audio -> audio\n}\n");
        return s.ToString();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task Open_a_song_with_fallback_takes(int mixed)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_MEASURE") != "1")
        {
            output.WriteLine("skipped: set AMPLE_MEASURE=1");
            return;
        }

        int bars = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_MEASURE_BARS"), out int b) && b > 0 ? b : 150;
        AmpleDocument doc;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(Song(bars, mixed));
        using EngineRig rig = await EngineRig.CreateAsync();
        GC.Collect();
        long heapBefore = GC.GetTotalMemory(true);
        Process me = Process.GetCurrentProcess();
        long setBefore = me.WorkingSet64;
        Stopwatch watch = Stopwatch.StartNew();
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(rig.Engine, rig.Bank, EngineRig.Spec, doc, rig.ProjectRoot, PulseOptions.Default, line =>
        {
            lock (told) told.Add(line);
        });
        double open = watch.Elapsed.TotalSeconds;
        session.Input.Seek(0);
        short[] l = new short[512], r = new short[512];
        while (session.Input.Pull(l, r) == 0 && watch.Elapsed < TimeSpan.FromSeconds(120)) Thread.Sleep(2);
        double first = watch.Elapsed.TotalSeconds;
        me.Refresh();
        GCMemoryInfo info = GC.GetGCMemoryInfo();
        long takes = told.Count(x => x.Contains("plays from its take", StringComparison.Ordinal));
        long takeBytes = takes * (long)bars * P.Bar * 2 * sizeof(short);
        output.WriteLine($"mixed={mixed} bars={bars}: open {open:0.00} s, first audio {first:0.00} s, takes built {takes} (about {takeBytes >> 20} MB decoded), "
            + $"managed heap {(GC.GetTotalMemory(false) - heapBefore) >> 20} MB more, working set {(me.WorkingSet64 - setBefore) >> 20} MB more, "
            + $"LOH after last GC {info.GenerationInfo[3].SizeAfterBytes >> 20} MB, disk of the project take bank: see the project folder {rig.ProjectRoot}");
        Assert.Null(session.Failure);
    }
}
