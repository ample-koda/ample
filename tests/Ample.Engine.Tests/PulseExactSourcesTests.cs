using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

// Exact mode plays only exact frames: an instrument whose segment key the planner has not audited must play from its take, not stay silent.
public sealed class PulseExactSourcesTests(ITestOutputHelper output)
{
    private static short[] Noise(int frames)
    {
        short[] s = new short[frames];
        uint x = 12345;
        for (int i = 0; i < frames; i++)
        {
            x = (x * 1103515245) + 12345;
            s[i] = (short)((int)(x >> 16) % 8000);
        }

        return s;
    }

    public static TheoryData<string> Songs => new()
    {
        "click beat at 1 for 8 {\n  per_beat 1\n}\n",
        "import-audio beat at 1 for 8 {\n  file samples/r.wav\n}\n",
        "ambience beat at 1 for 8 {\n  file samples/r.wav\n}\n",
    };

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task Exact_plays_a_source_whose_key_is_not_audited(string source)
    {
        string song = P.Header() + source + "master master {\n  from beat.audio -> audio\n}\n";
        using EngineRig fresh = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(fresh.ProjectRoot, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(fresh.ProjectRoot, "samples", "r.wav"), Wav.Encode(Noise(44100 * 6), 44100));
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact }, null,
            line => { lock (told) told.Add(line); }, CancellationToken.None);
        session.Input.Seek(2 * P.Bar);
        short[] left = new short[512], right = new short[512];
        long got = 0, loud = 0;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            for (int i = 0; i < n; i++) loud += left[i] != 0 || right[i] != 0 ? 1 : 0;
            got += n;
        }

        lock (told)
        {
            foreach (string line in told.Where(l => !l.StartsWith("adaptive:", StringComparison.Ordinal))) output.WriteLine(line);
        }

        output.WriteLine($"{got} frames ({loud} not silent) in {watch.Elapsed.TotalSeconds:0.00} s; refused: {session.Failure ?? "no"}");
        Assert.True(got >= P.Bar, "Exact is silent");
        Assert.True(loud > 0, "Exact plays only zeros");
    }

    // Dynamic and Quick start such a block at once with its live twin: no take is built for it when Pulse opens
    [Theory]
    [InlineData(PulseMode.Dynamic)]
    [InlineData(PulseMode.Quick)]
    public async Task Dynamic_and_Quick_play_the_twin_without_building_a_take(PulseMode mode)
    {
        string song = P.Header() + "click beat at 1 for 8 {\n  per_beat 1\n}\nmaster master {\n  from beat.audio -> audio\n}\n";
        using EngineRig fresh = await EngineRig.CreateAsync();
        List<string> told = [];
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, EngineRig.Parse(song), fresh.ProjectRoot, PulseOptions.Default with { Mode = mode }, null,
            line => { lock (told) told.Add(line); }, CancellationToken.None);
        session.Input.Seek(2 * P.Bar);
        short[] left = new short[512], right = new short[512];
        long got = 0;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (got < P.Bar && watch.Elapsed < TimeSpan.FromSeconds(30))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);
            got += n;
        }

        string[] takes;
        lock (told) takes = [.. told.Where(l => l.Contains("plays from its take", StringComparison.Ordinal))];
        output.WriteLine($"{mode}: {got} frames in {watch.Elapsed.TotalSeconds:0.00} s; {string.Join(" | ", takes)}");
        Assert.Empty(takes);
        // Dynamic sounds here only with #2051 (a refused exact key no longer stops the twin); Quick has no exact producer
        if (mode == PulseMode.Quick) Assert.True(got >= P.Bar, $"{mode} is silent");
    }

    // one rule: every type with a live twin is keyed by the planner or played from its take in Pulse
    [Fact]
    public void Every_instrument_type_is_keyed_or_plays_its_take()
    {
        List<string> open = [];
        foreach (string type in StreamingInstruments.Types)
        {
            BlockNode block = new() { Type = type, Name = "b", RawName = "b" };
            if (!SegmentPlanner.KeyAudited(type) && SegmentPlanner.TakeReason(block, string.Empty) is null) open.Add(type);
        }

        Assert.Empty(open);
    }
}
