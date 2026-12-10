using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A far seek into an instrument that saves no state (the tone twin of the built-in drums, piano, bass and sampler, and a sampler folded to mono) finds the state
/// at the bar line without playing the bars before it, and gives Build's take. A sampler twin made again for every segment decodes its file once.
/// </summary>
public sealed class PulseStateFreeSeekTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private static short[] Tone(double hz, int frames, int level = 12000)
    {
        short[] x = new short[frames];
        for (int i = 0; i < frames; i++) x[i] = (short)(level * Math.Exp(-2.0 * i / frames) * Math.Sin(2 * Math.PI * hz * i / 44100));
        return x;
    }

    private static byte[] Stereo(short[] left, short[] right) => StereoWav.Encode(new StereoBuffer(left, right), 44100);

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take)
    {
        public Planner Fresh() =>
            new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger()) { ProjectRoot = Rig.ProjectRoot };
    }

    private static async Task<Made> Build(EngineRig rig, string song, string block)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        if (report.Blocks.Any(b => b.Block == "chords")) notes["chords"] = P.NotesOf(rig, report, "chords");
        return new Made(rig, doc, notes, P.Take(rig, report, block));
    }

    private static string Sampled(string extra) => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G Am F C G\n}}\n"
        + $"sampler hit at 1 for {Bars} {{\n  file samples/hit.wav\n  root 60\n{extra}  from chords.notes -> notes\n}}\n";

    private static void Write(EngineRig rig, byte[] wav)
    {
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "samples", "hit.wav"), wav);
    }

    private void Seek(Made m, string block, int bar)
    {
        long a = ((long)bar * P.Bar) + 4321, b = a + (P.Bar / 2);
        Planner planner = m.Fresh();   // a fresh ledger and no checkpoints: the state at the bar is found by advancing from bar 0
        Assert.Contains(m.Take[0], s => s != 0);
        Assert.Equal(0, P.Differ(planner.Range(block, a, b), m.Take, a, b));
        long rendered = planner.InstrumentFrames;
        output.WriteLine($"{block}: seek into bar {bar + 1}: {rendered} instrument frames ({rendered / (double)P.Bar:0.00} bars), {planner.AdvancedBars.Count} bars advanced");
        Assert.True(rendered <= 2L * P.Bar, $"{rendered} frames were rendered for a range of {b - a}: the bars before were played to find a state that is empty");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(7)]
    public async Task A_seek_into_bar_N_of_the_built_in_drums_plays_no_bar_before_it_and_is_Builds_take(int bar)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string song = P.Header() + $"drums beat at 1 for {Bars} {{\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x...x...x...x... hat:x.x.x.x.x.x.x.x.\"\n  humanize 40 %\n}}\n";
        Seek(await Build(rig, song, "beat"), "beat", bar);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(6)]
    public async Task A_seek_into_bar_N_of_a_sampler_plays_no_bar_before_it_and_is_Builds_take(int bar)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig, Wav.Encode(Tone(220, 229000), 44100));
        Seek(await Build(rig, Sampled(string.Empty), "hit"), "hit", bar);
    }

    [Fact]
    public async Task A_sampler_folded_to_mono_is_still_found_without_state_and_is_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Write(rig, Stereo(Tone(220, 229000), Tone(330, 229000, 18000)));
        Seek(await Build(rig, Sampled("  channels mono\n"), "hit"), "hit", 5);
    }

    [Fact]
    public async Task A_twin_made_again_by_every_new_planner_decodes_its_file_once_and_a_changed_file_again()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        byte[] first = Wav.Encode(Tone(223.5, 229001), 44100);
        Write(rig, first);
        Made m = await Build(rig, Sampled(string.Empty), "hit");
        int before = DecodedSamples.Shared.DecodesOf(first);
        Assert.True(before >= 1, "Build read the file through the cache");
        for (int i = 0; i < 6; i++)
        {
            Planner planner = m.Fresh();   // a planner of its own (a new song state, a seek after an edit): no twin to play again
            Assert.NotNull(planner.Make(planner.Block("hit")));
        }

        Assert.Equal(before, DecodedSamples.Shared.DecodesOf(first));

        // the same size and write time, other samples: another key, so another decode
        byte[] changed = (byte[])first.Clone();
        changed[^2000] ^= 0x40;
        string path = Path.Combine(rig.ProjectRoot, "samples", "hit.wav");
        DateTime written = File.GetLastWriteTimeUtc(path);
        File.WriteAllBytes(path, changed);
        File.SetLastWriteTimeUtc(path, written);
        Assert.Equal(0, DecodedSamples.Shared.DecodesOf(changed));
        Planner again = m.Fresh();
        Assert.NotNull(again.Make(again.Block("hit")));
        Assert.Equal(1, DecodedSamples.Shared.DecodesOf(changed));
    }

    [Fact]
    public void The_cache_of_decoded_samples_is_bounded_and_keeps_the_newest()
    {
        DecodedSamples cache = new(250_000);
        byte[][] files = [.. Enumerable.Range(0, 4).Select(i => Wav.Encode(Tone(200 + i, 100_000), 44100))];
        foreach (byte[] f in files) Assert.Equal(100_000, cache.Get(f, 44100, 0).Length);
        Assert.True(cache.Held <= 250_000, $"{cache.Held} samples held");
        long decodes = cache.Decodes;
        Assert.Equal(4, decodes);
        cache.Get(files[3], 44100, 0);
        Assert.Equal(decodes, cache.Decodes);   // the newest is still held
        cache.Get(files[0], 44100, 0);
        Assert.Equal(decodes + 1, cache.Decodes);   // the oldest went
        short[] big = new DecodedSamples(10).Get(files[0], 44100, 0);
        Assert.Equal(100_000, big.Length);   // a file over the whole budget is decoded and not kept
    }
}
