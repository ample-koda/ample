using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A <c>drums</c> block can take a .ampledrum file as its kit (NT9 follow-up): the voices of the file are the voices of the kit, with the same seeds
/// and the same sound as a drum-voice block with them.
/// </summary>
public sealed class DrumsAmpledrumKitTests : IDisposable
{
    private const int Rate = 16000;
    private const string Voices = "voice kick { preset 808-kick  decay 300ms }\nvoice snare { preset 909-snare  noise-decay 160ms }\nvoice hat { preset 808-hat }\n";
    private const string Pattern = "kick:x...x...x...x... snare:....x.......x... hat:x.x.x.x.x.x.x.x.";
    private readonly string root = Directory.CreateTempSubdirectory("ample-ampledrum-").FullName;

    public DrumsAmpledrumKitTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "drums"));
        File.WriteAllText(Path.Combine(root, "drums", "kit.ampledrum"), Voices);
    }

    public void Dispose() => Directory.Delete(root, true);

    private static BlockNode First(string song, string name)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song).Blocks.Single(b => b.Name == name);
    }

    private static string Song(string block) => "composition \"s\" { ample 1  tempo 120  master-seed 1 }\n\n" + block + "\n";

    private async Task<short[]> RenderAsync(BlockNode block, IBlockRenderer renderer)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates[block.Type], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 1, root);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples;
    }

    [Fact]
    public async Task The_kit_file_sounds_like_a_drum_voice_block_with_the_same_voices()
    {
        BlockNode drums = First(Song("drums beat {\n  kit drums/kit.ampledrum\n  pattern " + Pattern + "\n}"), "beat");
        BlockNode voice = First(Song("drum-voice beat {\n  file drums/kit.ampledrum\n  pattern " + Pattern + "\n}"), "beat");
        short[] fromKit = await RenderAsync(drums, BuiltInRenderers.All.Single(r => r.BlockType == "drums"));
        short[] fromVoices = await RenderAsync(voice, BuiltInRenderers.All.Single(r => r.BlockType == "drum-voice"));
        Assert.Contains(fromKit, s => s != 0);
        Assert.Equal(fromVoices, fromKit);
    }

    [Fact]
    public async Task A_path_out_of_the_project_is_refused()
    {
        foreach (string bad in new[] { "../outside.ampledrum", "drums/../../outside.ampledrum" })
        {
            BlockNode drums = First(Song("drums beat {\n  kit " + bad + "\n  pattern " + Pattern + "\n}"), "beat");
            await Assert.ThrowsAnyAsync<Ample.Core.Abstractions.AmpleException>(() => RenderAsync(drums, BuiltInRenderers.All.Single(r => r.BlockType == "drums")));
        }
    }

    [Fact]
    public async Task A_change_of_the_file_makes_a_new_take_of_the_drums_block()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string file = Path.Combine(rig.ProjectRoot, "drums", "kit.ampledrum");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Voices);
        async Task<string> Take()
        {
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = EngineRig.Parse(Song("drums beat at 1 for 1 {\n  kit drums/kit.ampledrum\n  pattern " + Pattern + "\n}"));
            return (await rig.Engine.BuildAsync(doc)).Blocks.Single(b => b.Block == "beat").TakeId!;
        }

        string first = await Take();
        Assert.Equal(first, await Take());
        File.WriteAllText(file, Voices.Replace("decay 300ms", "decay 500ms", StringComparison.Ordinal));
        Assert.NotEqual(first, await Take());
    }

    [Fact]
    public void The_check_knows_the_voices_of_the_file()
    {
        IReadOnlyList<Diagnostic> found = Parser.Parse(Song("drums beat {\n  kit drums/kit.ampledrum\n  pattern tom:x... kick:x...\n}"), EngineRig.Spec,
            new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(root, blocks, lines) }).Diagnostics;
        Diagnostic error = Assert.Single(found, d => d.Code == "AMP2088");
        Assert.Contains("tom", error.Message, StringComparison.Ordinal);
    }
}
