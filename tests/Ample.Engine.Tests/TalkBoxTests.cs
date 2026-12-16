using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// The talkbox (a port of the mda TalkBox): the numbers below follow from the original's code (gains 0.5 p^2 and 2 p^2, a window that has to fill before anything is heard),
/// there was no C++ build to compare against. Plus the block: defaults equal omitted, every option changes the sound, a missing voice is an error, a cycle is refused.
/// </summary>
[Trait("Category", "Effects")]
public sealed class TalkBoxTests : IDisposable
{
    private const int Rate = 16000;   // window 261 samples, order 8 (q 100 %) or 1 (q 0 %)
    private readonly string folder = Directory.CreateTempSubdirectory("ample-talkbox-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    // a voice-like signal: a 140 Hz pulse train through a swelling resonance, and a sawtooth carrier at 110 Hz
    private static float[] Voice(int count) => [.. Enumerable.Range(0, count).Select(i => (float)(0.4 * Math.Sin(2 * Math.PI * 140 * i / Rate) * (0.6 + (0.4 * Math.Sin(2 * Math.PI * 3 * i / Rate))) + (0.2 * Math.Sin(2 * Math.PI * 900 * i / Rate))))];

    private static float[] Saw(int count) => [.. Enumerable.Range(0, count).Select(i => (float)(0.5 * ((((110.0 * i / Rate) % 1) * 2) - 1)))];

    private static double Energy(float[] x, int from, int to) => x.Skip(from).Take(to - from).Sum(v => (double)v * v);

    [Fact]
    public void Only_the_dry_part_is_half_the_voice_exactly()
    {
        float[] voice = Voice(4000), carrier = Saw(4000);
        float[] result = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(WetPercent: 0, DryPercent: 100));
        Assert.Equal(voice.Select(v => 0.5f * v), result);   // 2 * (100 / 200)^2 = 0.5
    }

    [Fact]
    public void Swap_exchanges_the_roles_of_the_two_inputs()
    {
        float[] voice = Voice(4000), carrier = Saw(4000);
        float[] result = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(WetPercent: 0, DryPercent: 100, Swap: true));
        Assert.Equal(carrier.Select(v => 0.5f * v), result);
        Assert.NotEqual(TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings()), TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(Swap: true)));
    }

    [Fact]
    public void A_silent_voice_is_silent_and_nothing_is_heard_before_the_first_window_is_done()
    {
        float[] carrier = Saw(4000);
        Assert.All(TalkBox.Process(new float[4000], carrier, Rate, new TalkBox.Settings()), v => Assert.Equal(0f, v));
        float[] result = TalkBox.Process(Voice(4000), carrier, Rate, new TalkBox.Settings());
        Assert.All(result.Take(260), v => Assert.Equal(0f, v));   // the first filtered window is read from sample 263 on (window 261)
        Assert.True(Energy(result, 1000, 4000) > 1e-6, "the carrier speaks once the windows run");
    }

    [Fact]
    public void Wet_is_linear_in_amplitude_and_dry_adds_the_voice()
    {
        float[] voice = Voice(4000), carrier = Saw(4000);
        float[] full = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings());
        float[] half = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(WetPercent: 50));
        for (int i = 0; i < full.Length; i++) Assert.Equal(full[i] * 0.5f, half[i], 1e-6);   // linear: 50 % is half the amplitude of 100 % (6 dB)
        float[] twice = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(WetPercent: 200));
        for (int i = 0; i < full.Length; i++) Assert.Equal(full[i] * 2f, twice[i], 1e-6);
        float[] with = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(DryPercent: 100));
        for (int i = 0; i < full.Length; i++) Assert.Equal(full[i] + (0.5f * voice[i]), with[i], 1e-6);
        float[] soft = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(WetPercent: 0, DryPercent: 20));
        for (int i = 0; i < full.Length; i++) Assert.Equal(0.1f * voice[i], soft[i], 1e-6);   // 20 % is 0.5 * 0.2 = 0.1, 14 dB under the voice (the squared law gave 0.02)
    }

    [Fact]
    public void Quality_and_the_carrier_change_the_sound_and_the_same_input_gives_the_same_samples()
    {
        float[] voice = Voice(4000), carrier = Saw(4000);
        float[] a = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings());
        Assert.Equal(a, TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings()));
        Assert.NotEqual(a, TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(QualityPercent: 0)));
        Assert.NotEqual(a, TalkBox.Process(voice, Saw(4000).Select(v => v * 0.5f + 0.1f).ToArray(), Rate, new TalkBox.Settings()));
    }

    [Fact]
    public void Gain_scales_the_result_in_dB()
    {
        float[] voice = Voice(4000), carrier = Saw(4000);
        float[] plain = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings());
        float[] louder = TalkBox.Process(voice, carrier, Rate, new TalkBox.Settings(GainDb: 6));
        float factor = (float)Math.Pow(10, 6 / 20.0);   // 1.9953
        for (int i = 0; i < plain.Length; i++) Assert.Equal(plain[i] * factor, louder[i], 1e-6);
    }

    [Theory]
    [InlineData(0.002)]
    [InlineData(0.05)]
    [InlineData(0.9)]
    public void A_matched_voice_has_the_same_average_level_whatever_it_started_at(double amplitude)
    {
        float[] sine = [.. Enumerable.Range(0, Rate).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * 200 * i / Rate)))];
        float[] matched = TalkBox.MatchVoice(sine, Rate);
        double rms = Math.Sqrt(matched.Sum(v => (double)v * v) / matched.Length);
        Assert.Equal(TalkBox.TargetRms, rms, 0.002);
        Assert.Equal(new float[100], TalkBox.MatchVoice(new float[100], Rate));   // silence stays silence
    }

    [Fact]
    public void A_pause_does_not_count_in_the_average_and_a_burst_is_held_to_the_ceiling()
    {
        float[] steady = [.. Enumerable.Range(0, Rate).Select(i => (float)(0.05 * Math.Sin(2 * Math.PI * 200 * i / Rate)))];
        float[] withPause = [.. steady, .. new float[Rate * 2]];
        Assert.Equal(TalkBox.MatchVoice(steady, Rate)[1234], TalkBox.MatchVoice(withPause, Rate)[1234], 1e-6);

        float[] voice = [.. steady.Select(v => v * 2f)];   // rms about 0.07 before matching
        for (int i = 4000; i < 4100; i++) voice[i] = 0.9f;   // a plosive far above the words
        float[] matched = TalkBox.MatchVoice(voice, Rate);
        float[] limited = TalkBox.LimitVoice(matched, Rate, 9, exact: false);
        float ceiling = TalkBox.TargetRms * (float)Math.Pow(10, 9 / 20.0);
        Assert.True(matched.Max(Math.Abs) > 4 * ceiling, "the burst is far above the ceiling before");
        Assert.True(limited.Max(Math.Abs) <= ceiling * 1.0001f, "and held to it after");
        Assert.Equal(matched.Take(3000), limited.Take(3000));   // the words below the ceiling are untouched
    }

    [Fact]
    public async Task A_quiet_voice_gives_the_same_result_as_a_loud_one_unless_the_level_is_raw()
    {
        async Task<short[]> With(double scale, string level)
        {
            short[] carrier = [.. Saw(Rate).Select(v => (short)(v * 20000))], voice = [.. Voice(Rate).Select(v => (short)(v * 20000 * scale))];
            Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(carrier, Rate), ["modulator"] = Wav.Encode(voice, Rate) };
            RenderRequest request = new(Block(new() { ["level"] = level }), EngineRig.Spec.Templates["talkbox"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
            IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "talkbox").RenderAsync(request, CancellationToken.None);
            return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
        }

        static double Peak(short[] x) => x.Max(v => Math.Abs((int)v));
        double loud = Peak(await With(1, "matched")), quiet = Peak(await With(0.02, "matched"));
        Assert.InRange(quiet / loud, 0.9, 1.1);   // 34 dB less voice, the same sound (within the 16-bit steps of the quiet voice)
        Assert.True(Peak(await With(0.02, "raw")) < 0.2 * Peak(await With(1, "raw")), "raw follows the level of the voice");
    }

    [Fact]
    public async Task The_limit_option_changes_the_sound_only_when_on_and_the_gain_option_scales_it()
    {
        short[] plain = await RenderAsync([]);
        Assert.Equal(plain, await RenderAsync(new() { ["limit"] = "off", ["ceiling"] = "0 dB", ["gain"] = "0 dB", ["level"] = "matched" }));
        Assert.NotEqual(plain, await RenderAsync(new() { ["limit"] = "on", ["ceiling"] = "0 dB" }));
        Assert.NotEqual(plain, await RenderAsync(new() { ["gain"] = "-6 dB" }));
        Assert.NotEqual(plain, await RenderAsync(new() { ["level"] = "raw" }));
    }

    [Fact]
    public void The_speech_peak_level_is_minus_three_dBFS_for_any_speech()
    {
        Assert.Equal(-3 - (20 * Math.Log10(1000 / 32768.0)), SpeechRenderer.PeakOffsetDb([100, -1000, 500], SampleMath.Legacy), 1e-9);   // 27.31 dB
        Assert.Equal(0, SpeechRenderer.PeakOffsetDb(new short[10], SampleMath.Legacy));
    }

    [Fact]
    public async Task Speech_with_level_peak_peaks_at_minus_three_dBFS_and_the_default_is_unchanged()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        async Task<short[]> Take(string extra)
        {
            BuildReport report = await engine.BuildAsync(Parse("composition \"s\" { ample 2  tempo 120  master-seed 1 }\nspeech v at 1 for 2 {\n  text \"Ample.\"\n" + extra + "}\nmaster out {\n  from v.audio -> audio\n}\n"), new BuildOptions());
            BlockResult r = report.Blocks.Single(b => b.Block == "v");
            Assert.True(r.Status is "rendered" or "cached", r.Status + ": " + r.Message);
            await using Stream data = bank.OpenData(bank.GetTake(r.TakeId!).Data.First(d => d.Role is "audio" or "out").DataId);
            using MemoryStream ms = new();
            await data.CopyToAsync(ms);
            return Wav.Decode(ms.ToArray()).Samples;
        }

        short[] peak = await Take("  level peak\n");
        Assert.InRange(20 * Math.Log10(peak.Max(v => Math.Abs((int)v)) / 32768.0), -3.1, -2.9);
        Assert.Equal(await Take(""), await Take("  level matched\n"));
        Assert.NotEqual(await Take(""), peak);
    }

    private static BlockNode Block(Dictionary<string, string> parameters)
    {
        BlockNode block = new() { Type = "talkbox", Name = "tb" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        return block;
    }

    private static async Task<short[]> RenderAsync(Dictionary<string, string> parameters, bool withVoice = true)
    {
        short[] carrier = [.. Saw(Rate).Select(v => (short)(v * 20000))], voice = [.. Voice(Rate).Select(v => (short)(v * 20000))];
        Dictionary<string, byte[]> inputs = new() { ["in"] = Wav.Encode(carrier, Rate) };
        if (withVoice) inputs["modulator"] = Wav.Encode(voice, Rate);
        RenderRequest request = new(Block(parameters), EngineRig.Spec.Templates["talkbox"], Rate, Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await ExtraEffects.All.Single(r => r.BlockType == "talkbox").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "out").Data).Samples;
    }

    [Fact]
    public async Task The_defaults_equal_leaving_every_option_out_and_each_option_changes_the_sound()
    {
        short[] plain = await RenderAsync([]);
        Assert.Equal(plain, await RenderAsync(new() { ["wet"] = "100 %", ["dry"] = "0 %", ["swap"] = "off", ["quality"] = "100 %", ["enabled"] = "on" }));
        foreach ((string name, string value) in new[] { ("wet", "150 %"), ("dry", "50 %"), ("swap", "on"), ("quality", "20 %") })
        {
            Assert.NotEqual(plain, await RenderAsync(new() { [name] = value }));
        }
    }

    [Fact]
    public async Task Off_passes_the_carrier_and_a_missing_voice_is_an_error()
    {
        short[] carrier = [.. Saw(Rate).Select(v => (short)(v * 20000))];
        Assert.Equal(carrier, await RenderAsync(new() { ["enabled"] = "off" }));
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => RenderAsync([], withVoice: false));
        Assert.Equal("AMP5482", e.DiagnosticCode);
    }

    private async Task<(BuildEngine Engine, Takebank Bank)> RigAsync()
    {
        string root = Path.Combine(folder, "p" + Guid.NewGuid().ToString("N")[..8]);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "voice.wav"), Wav.Encode([.. Voice(3 * 44100).Select(v => (short)(v * 20000))], 44100));
        return (new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank);
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private const string Head = "composition \"s\" { ample 2  tempo 120  master-seed 1 }\n"
        + "midi-clip riff at 1 for 1 {\n  notes 1:0:2:57:100\n}\n"
        + "synth lead at 1 for 1 {\n  wave saw\n  from riff.notes -> notes\n}\n"
        + "import-audio vox at 1 for 1 {\n  file samples/voice.wav\n}\n";

    [Fact]
    public async Task A_track_is_the_voice_and_is_not_heard_unless_it_is_sent_on()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        AmpleDocument doc = Parse(Head + "talkbox tb {\n  from lead.audio -> audio\n  from vox.audio -> modulator\n}\nmaster out {\n  from tb.audio -> audio\n}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await engine.BuildAsync(doc, new BuildOptions());
        BlockResult tb = report.Blocks.Single(b => b.Block == "tb");
        Assert.True(tb.Status is "rendered" or "cached", tb.Status + ": " + tb.Message);
        BlockResult master = report.Blocks.Single(b => b.Block == "out");
        Assert.True(master.Status is "rendered" or "cached", master.Status + ": " + master.Message);
    }

    [Fact]
    public async Task A_talkbox_without_its_voice_does_not_render()
    {
        (BuildEngine engine, _) = await RigAsync();
        BuildReport report = await engine.BuildAsync(Parse(Head + "talkbox tb {\n  from lead.audio -> audio\n}\nmaster out {\n  from tb.audio -> audio\n}\n"), new BuildOptions());
        BlockResult tb = report.Blocks.Single(b => b.Block == "tb");
        Assert.False(tb.Status is "rendered" or "cached", tb.Status + ": " + tb.Message);
    }

    [Fact]
    public async Task A_talkbox_that_is_its_own_voice_is_a_cycle()
    {
        (BuildEngine engine, _) = await RigAsync();
        AmpleDocument doc = Parse(Head + "talkbox tb {\n  from lead.audio -> audio\n  from tb.audio -> modulator\n}\nmaster out {\n  from tb.audio -> audio\n}\n");
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => engine.BuildAsync(doc, new BuildOptions()));
        Assert.Equal("AMP5250", e.DiagnosticCode);
    }

    [Fact]
    public void The_planner_takes_a_talkbox_with_its_carrier_as_the_audio_and_its_modulator_as_the_voice()
    {
        // since #2379 Pulse plays a talkbox with its twin (PulseTalkBoxTwinTests); the planner no longer refuses it
        BlockNode block = Parse(Head + "talkbox tb {\n  from lead.audio -> audio\n  from vox.audio -> modulator\n}\n").Blocks.Single(b => b.Name == "tb");
        Assert.Equal("lead", Ample.Engine.Segments.SegmentPlanner.Input(block).Block);
    }
}
