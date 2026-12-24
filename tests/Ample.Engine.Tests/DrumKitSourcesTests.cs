using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A drums block can take its voices from a drum-voice block (synth:name) or a file (synth:path), and a drum-voice block can start from a kit and override some voices.</summary>
public sealed class DrumKitSourcesTests : IDisposable
{
    private const int Rate = 16000;
    private const string Pattern = "kick:x...x... snare:....x... hat:x.x.x.x.";
    private readonly string root = Directory.CreateTempSubdirectory("ample-kit-sources-").FullName;

    public DrumKitSourcesTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "drums"));
        File.WriteAllText(Path.Combine(root, "drums", "kit.ampledrum"), "voice kick { preset 808-kick  decay 300ms }\nvoice snare { preset 909-snare }\nvoice hat { preset 808-hat }\n");
    }

    public void Dispose() => Directory.Delete(root, true);

    private static string Song(params string[] blocks) => "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n\n" + string.Join("\n\n", blocks) + "\n";

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private async Task<(short[] Samples, string Warnings)> Render(string song, string name)
    {
        AmpleDocument doc = Parse(song);
        BlockNode block = doc.Blocks.Single(b => b.Name == name);
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 1, root)
        {
            Blocks = DrumKitSources.VoiceBlocks(doc.Blocks),
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == block.Type).RenderAsync(request, CancellationToken.None);
        string warnings = outputs.FirstOrDefault(o => o.Role == "warnings") is { } w ? Encoding.UTF8.GetString(w.Data) : string.Empty;
        return (Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples, warnings);
    }

    private static string Voice(string name, string body) => "drum-voice " + name + " {\n" + body + "\n}";

    [Fact]
    public async Task A_drums_block_plays_the_voices_of_a_drum_voice_block_as_it_plays_a_file_of_them()
    {
        string bell = Voice("mine", "  voice kick { preset 808-kick  decay 300ms }\n  voice snare { preset 909-snare }\n  voice hat { preset 808-hat }");
        (short[] block, _) = await Render(Song(bell, "drums d {\n  kit synth:mine\n  pattern " + Pattern + "\n}"), "d");
        (short[] file, _) = await Render(Song("drums d {\n  kit synth:drums/kit.ampledrum\n  pattern " + Pattern + "\n}"), "d");
        (short[] plain, _) = await Render(Song("drums d {\n  kit drums/kit.ampledrum\n  pattern " + Pattern + "\n}"), "d");
        Assert.Contains(block, s => s != 0);
        Assert.Equal(plain, file);
        Assert.Equal(plain, block);
    }

    [Theory]
    [InlineData("ample-circuit")]
    [InlineData("808")]
    [InlineData("909")]
    [InlineData("chip")]
    [Trait("Speed", "Slow")]
    public async Task A_block_that_starts_from_a_built_in_kit_and_changes_nothing_plays_as_that_kit(string kit)
    {
        string drums = "drums d {\n  kit synth:";
        string tail = "\n  pattern " + Pattern + "\n}";
        (short[] direct, _) = await Render(Song("drums d {\n  kit " + kit + tail), "d");
        (short[] viaBlock, _) = await Render(Song(Voice("base", "  kit " + kit), drums + "base" + tail), "d");
        (short[] viaChain, _) = await Render(Song(Voice("base", "  kit " + kit), Voice("next", "  kit synth:base"), drums + "next" + tail), "d");
        Assert.Contains(direct, x => x != 0);
        Assert.Equal(direct, viaBlock);
        Assert.Equal(direct, viaChain);
    }

    [Fact]
    public void The_circuit_kit_has_a_gain_so_the_test_above_can_fail()
    {
        Assert.NotEqual(0, DrumKits.GainOf("ample-circuit"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_drum_voice_block_starts_from_a_kit_and_its_own_voices_override()
    {
        (short[] kit, _) = await Render(Song(Voice("v", "  kit 808\n  pattern " + Pattern)), "v");
        (short[] same, _) = await Render(Song(Voice("v", "  kit 808\n  voice kick { preset 808-kick }\n  voice snare { preset 808-snare }\n  voice hat { preset 808-hat }\n  pattern " + Pattern)), "v");
        (short[] over, _) = await Render(Song(Voice("v", "  kit 808\n  voice snare { preset 909-snare }\n  pattern " + Pattern)), "v");
        Assert.Contains(kit, s => s != 0);
        Assert.Equal(same, kit);   // the voices of the kit are the voices of the preset
        Assert.NotEqual(kit, over);
        (short[] kickOnly, _) = await Render(Song(Voice("v", "  kit 808\n  voice snare { preset 909-snare }\n  pattern kick:x...x...")), "v");
        (short[] kickPlain, _) = await Render(Song(Voice("v", "  kit 808\n  pattern kick:x...x...")), "v");
        Assert.Equal(kickPlain, kickOnly);   // a voice that is not overridden stays as the kit has it
    }

    [Fact]
    public async Task A_drum_voice_block_can_start_from_another_one_and_from_a_file()
    {
        string a = Voice("a", "  voice kick { preset 808-kick  decay 400ms }\n  voice snare { preset 808-snare }");
        string grid = "pattern kick:x...x... snare:....x...";
        string b = Voice("b", "  kit synth:a\n  voice snare { preset 909-snare }\n  " + grid);
        (short[] chained, _) = await Render(Song(a, b, Voice("c", "  kit synth:b\n  " + grid)), "c");
        (short[] direct, _) = await Render(Song(a, Voice("b", "  kit synth:a\n  voice snare { preset 909-snare }\n  pattern kick:x...x... snare:....x...")), "b");
        Assert.Equal(direct, chained);
        (short[] fromFile, _) = await Render(Song(Voice("f", "  kit drums/kit.ampledrum\n  pattern " + Pattern)), "f");
        Assert.Contains(fromFile, s => s != 0);
    }

    [Fact]
    public async Task A_loop_of_kits_is_refused_with_AMP5353()
    {
        string song = Song(Voice("a", "  kit synth:b\n  pattern kick:x..."), Voice("b", "  kit synth:a\n  pattern kick:x..."), Voice("s", "  kit synth:s\n  pattern kick:x..."));
        foreach (string name in new[] { "a", "b", "s" })
        {
            AmpleException loop = await Assert.ThrowsAsync<AmpleException>(async () => await Render(song, name));
            Assert.Equal("AMP5353", loop.DiagnosticCode);
        }
    }

    [Fact]
    public async Task A_chain_longer_than_the_cap_is_refused_with_AMP5354_before_any_voice_is_made()
    {
        List<string> blocks = [];
        for (int i = 0; i < DrumKitSources.MaxDepth + 3; i++) blocks.Add(Voice("v" + i, "  kit synth:v" + (i + 1) + "\n  voice kick { preset 808-kick }\n  pattern kick:x..."));
        blocks.Add(Voice("v" + (DrumKitSources.MaxDepth + 3), "  voice snare { preset 808-snare }\n  pattern snare:x..."));
        AmpleException deep = await Assert.ThrowsAsync<AmpleException>(async () => await Render(Song([.. blocks]), "v0"));
        Assert.Equal("AMP5354", deep.DiagnosticCode);
        (short[] fine, _) = await Render(Song([.. blocks]), "v" + (DrumKitSources.MaxDepth + 2));   // the end of the chain is short enough
        Assert.Contains(fine, s => s != 0);
    }

    [Fact]
    public async Task A_source_that_is_not_found_plays_silence_for_a_drums_block_and_leaves_out_the_voices_of_a_drum_voice_block()
    {
        (short[] drums, string warnings) = await Render(Song("drums d {\n  kit synth:nope\n  pattern " + Pattern + "\n}"), "d");
        Assert.All(drums, s => Assert.Equal(0, s));
        Assert.Contains("AMP1129", warnings, StringComparison.Ordinal);
        (short[] voice, string voiceWarnings) = await Render(Song(Voice("v", "  kit synth:nope\n  voice kick { preset 808-kick }\n  pattern kick:x...x...")), "v");
        Assert.Contains(voice, s => s != 0);
        Assert.Contains("AMP1129", voiceWarnings, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_of_a_block_a_kit_starts_from_makes_a_new_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string> Take(string decay)
        {
            AmpleDocument doc = Parse(Song(Voice("a", "  voice kick { preset 808-kick  decay " + decay + " }"), Voice("b", "  kit synth:a\n  pattern kick:x...")));
            return (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "b").TakeId!;
        }

        string first = await Take("300ms");
        Assert.Equal(first, await Take("300ms"));
        Assert.NotEqual(first, await Take("500ms"));
    }

    [Fact]
    public void Every_source_of_a_broad_kit_is_in_the_plan_however_many_there_are()
    {
        // twelve lanes from twelve drum-voice blocks that do not start from each other: a chain of one each, not a chain of twelve
        IEnumerable<string> voices = Enumerable.Range(1, 12).Select(i => Voice("v" + i, "  kit 808\n  voice kick { preset 808-kick  decay " + (100 + i) + "ms }"));
        string lanes = string.Join("\n", Enumerable.Range(1, 12).Select(i => "  voice k" + i + " { source synth:v" + i + ".kick }"));
        AmpleDocument doc = Parse(Song([.. voices, "drums d {\n  kit 808\n  pattern kick:x...\n" + lanes + "\n}"]));
        IReadOnlyList<(string Label, string Hash)> plan = DrumKitSources.PlanOfSections(doc.Blocks.Single(b => b.Name == "d"), root, doc.Blocks);
        Assert.All(Enumerable.Range(1, 12), i => Assert.Contains(plan, p => p.Label == "block:v" + i));
        Assert.Single(plan, p => p.Label == "kit:808");
    }

    [Fact]
    public void A_chain_as_deep_as_the_limit_is_in_the_plan_and_a_loop_ends()
    {
        IEnumerable<string> chain = Enumerable.Range(1, DrumKitSources.MaxDepth)
            .Select(i => Voice("c" + i, i == DrumKitSources.MaxDepth ? "  kit 909" : "  kit synth:c" + (i + 1)));
        AmpleDocument doc = Parse(Song([.. chain, Voice("x", "  kit synth:y"), Voice("y", "  kit synth:x")]));
        IReadOnlyDictionary<string, BlockNode> blocks = DrumKitSources.VoiceBlocks(doc.Blocks);
        IReadOnlyList<(string Label, string Hash)> plan = DrumKitSources.PlanOf("synth:c1", root, blocks);
        Assert.All(Enumerable.Range(1, DrumKitSources.MaxDepth), i => Assert.Contains(plan, p => p.Label == "block:c" + i));
        Assert.Contains(plan, p => p.Label == "kit:909");
        Assert.Equal(2, DrumKitSources.PlanOf("synth:x", root, blocks).Count);
    }
}

/// <summary>The voice sections of a drums block (<c>voice snare { source 909.snare  gain -6 dB  pan -20 % }</c>) and a synth block played at one note for a lane.</summary>
public sealed class DrumVoiceSectionTests
{
    private const string Head = "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n\n";
    private const string Tail = "\n\nmaster master {\n  from d.audio -> audio\n}\n";

    private static async Task<(short[] Left, short[] Right, string? Warning)> Build(string blocks)
    {
        AmpleDocument doc = Parse(Head + blocks + Tail);   // the gate is per thread: parse before the first await
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult drums = report.Blocks.Single(b => b.Block == "d");
        Assert.Equal("rendered", drums.Status);
        byte[] wav = rig.Master(report);
        if (BitConverter.ToInt16(wav, 22) == 2)
        {
            StereoBuffer both = StereoWav.Decode(wav).Buffer;
            return (both.Left, both.Right, Warnings(rig, drums));
        }

        short[] mono = Wav.Decode(wav).Samples;
        return (mono, mono, Warnings(rig, drums));
    }

    private static async Task<short[]> Take(string blocks, string name)
    {
        AmpleDocument doc = Parse(Head + blocks + "\n\nmaster master {\n  from " + name + ".audio -> audio\n}\n");
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult block = report.Blocks.Single(b => b.Block == name);
        Assert.Equal("rendered", block.Status);
        byte[] wav = rig.Master(report);
        return BitConverter.ToInt16(wav, 22) == 2 ? StereoWav.Decode(wav).Buffer.Left : Wav.Decode(wav).Samples;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_drum_voice_block_of_a_kit_plays_as_loud_as_a_drums_block_of_that_kit()
    {
        const string Lanes = "  kit ample-circuit\n  pattern kick:x...x... snare:....x...\n}";
        short[] drums = await Take("drums d {\n" + Lanes, "d");
        short[] voice = await Take("drum-voice d {\n" + Lanes, "d");
        Assert.Contains(drums, s => s != 0);
        Assert.Equal(drums, voice);
    }

    private static string? Warnings(EngineRig rig, BlockResult block)
    {
        foreach (var data in rig.Bank.GetTake(block.TakeId!).Data)
        {
            if (data.Role != "warnings") continue;
            using Stream stream = rig.Bank.OpenData(data.DataId);
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }

        return null;
    }

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private static long Energy(short[] samples) => samples.Sum(s => (long)s * s);

    [Fact]
    public async Task A_source_on_a_lane_plays_that_sample_and_gain_and_pan_follow_the_section()
    {
        const string lane = "  pattern snare:....x...\n";
        (short[] own, _, _) = await Build("drums d {\n  kit 909\n" + lane + "}");
        (short[] viaSection, _, _) = await Build("drums d {\n  kit 808\n" + lane + "  voice snare { source 909.snare }\n}");
        Assert.Contains(own, s => s != 0);
        Assert.Equal(own, viaSection);
        (short[] quieter, _, _) = await Build("drums d {\n  kit 909\n" + lane + "  voice snare { gain -6 dB }\n}");
        Assert.InRange(Energy(quieter) / (double)Energy(own), 0.2, 0.3);   // -6 dB is a quarter of the energy
        (short[] left, short[] right, _) = await Build("drums d {\n  kit 909\n" + lane + "  voice snare { pan -20 % }\n}");
        Assert.True(Energy(left) > Energy(right));
    }

    [Fact]
    public async Task A_synth_block_plays_at_the_note_and_length_of_the_section()
    {
        const string bell = "synth bell {\n  wave sine\n}\n\n";
        string Drums(string options) => bell + "drums d {\n  kit 808\n  pattern cowbell:x...\n  voice cowbell { source synth:bell  " + options + " }\n}";
        (short[] c5, _, _) = await Build(Drums("note C5  length 300 ms"));
        (short[] c4, _, _) = await Build(Drums("note C4  length 300 ms"));
        (short[] shorter, _, _) = await Build(Drums("note C5  length 100 ms"));
        Assert.Contains(c5, s => s != 0);
        Assert.NotEqual(c5, c4);
        Assert.True(Energy(shorter) < Energy(c5));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_voice_of_a_drum_voice_block_is_taken_with_a_dot_and_a_synth_block_with_a_dot_stays_silent()
    {
        const string mine = "drum-voice mine {\n  voice bell { preset 808-cowbell }\n}\n\n";
        string Drums(string source) => mine + "synth tone {\n  wave sine\n}\n\ndrums d {\n  kit 909\n  pattern bell:x...\n  voice bell { source " + source + " }\n}";
        (short[] whole, _, _) = await Build(Drums("synth:mine"));
        (short[] dotted, _, string? warning) = await Build(Drums("synth:mine.bell"));
        Assert.Contains(whole, s => s != 0);
        Assert.Equal(whole, dotted);
        Assert.True(string.IsNullOrEmpty(warning));   // an empty warnings output means none: the renderers always write one
        (short[] synth, _, string? silent) = await Build(Drums("synth:tone.bell"));
        Assert.All(synth, s => Assert.Equal(0, s));
        Assert.Contains("AMP1129", silent ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_source_that_is_not_found_plays_silence_for_its_lane_with_the_warning()
    {
        (short[] gone, _, string? warning) = await Build("drums d {\n  kit 909\n  pattern snare:x...\n  voice snare { source synth:nope }\n}");
        Assert.All(gone, s => Assert.Equal(0, s));
        Assert.Contains("AMP1129", warning ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_change_of_the_synth_block_makes_a_new_take()
    {
        static string Song(string wave) => Head + "synth bell {\n  wave " + wave + "\n}\n\ndrums d {\n  pattern cowbell:x...\n  voice cowbell { source synth:bell }\n}" + Tail;
        AmpleDocument sine = Parse(Song("sine")), again = Parse(Song("sine")), square = Parse(Song("square"));
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string> Id(AmpleDocument doc) => (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "d").TakeId!;
        string first = await Id(sine);
        Assert.Equal(first, await Id(again));
        Assert.NotEqual(first, await Id(square));
    }

    [Fact]
    public async Task A_change_of_a_sample_the_synth_of_a_lane_plays_makes_a_new_take()
    {
        AmpleDocument doc = Parse(Head + "synth bell {\n  osc 1 { wave sample  sample hit.wav }\n}\n\ndrums d {\n  pattern cowbell:x...\n  voice cowbell { source synth:bell }\n}" + Tail);
        using EngineRig rig = await EngineRig.CreateAsync();
        string hit = Path.Combine(rig.ProjectRoot, "hit.wav");
        await File.WriteAllBytesAsync(hit, Wav.Encode([.. Enumerable.Range(0, 4410).Select(i => (short)(i % 100 * 200))], 44100));
        string first = (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "d").TakeId!;
        await File.WriteAllBytesAsync(hit, Wav.Encode([.. Enumerable.Range(0, 4410).Select(i => (short)(i % 50 * 400))], 44100));
        Assert.NotEqual(first, (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "d").TakeId);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_change_of_a_sample_in_the_folder_a_lane_takes_its_sound_from_makes_a_new_take()
    {
        AmpleDocument doc = Parse(Head + "drums d {\n  kit 808\n  pattern kick:x...\n  voice kick { source samples/kit.kick }\n}" + Tail);
        using EngineRig rig = await EngineRig.CreateAsync();
        string kit = Path.Combine(rig.ProjectRoot, "samples", "kit");
        Directory.CreateDirectory(kit);
        await File.WriteAllBytesAsync(Path.Combine(kit, "kick.wav"), Wav.Encode([1000, -1000, 500], 44100));
        BlockResult built = (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "d");
        Assert.DoesNotContain("AMP1129", Warnings(rig, built) ?? string.Empty, StringComparison.Ordinal);   // the folder is found: the lane plays its kick
        await File.WriteAllBytesAsync(Path.Combine(kit, "kick.wav"), Wav.Encode([2000, -2000, 900], 44100));
        Assert.NotEqual(built.TakeId, (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "d").TakeId);
    }
}
