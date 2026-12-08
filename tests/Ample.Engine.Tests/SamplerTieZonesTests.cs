using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A note tied over a bar line is one note for the zones of an SFZ set too: the round robin and the random pick choose once, the first piece keeps its
/// expression when a held note is lengthened, and a release region sounds once for a note however many attack layers answered it. The expected sound is
/// always the same note written whole in one bar (no tie), never the twin.
/// </summary>
public sealed class SamplerTieZonesTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    // two different sounds, quiet enough that several of them add up without clipping
    private static short[] Sound(int seed) => [.. Enumerable.Range(0, Bar * 3 / 2).Select(i => (short)(((i * (37 + seed) % 4000) - 2000) * 2))];

    private static async Task<short[]> Render(string sfz, object[] notes, string mode = "hold")
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-tie-zones-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "a.wav"), Wav.Encode(Sound(0), Rate));
            await File.WriteAllBytesAsync(Path.Combine(root, "b.wav"), Wav.Encode(Sound(11), Rate));
            await File.WriteAllBytesAsync(Path.Combine(root, "r.wav"), Wav.Encode([.. Sound(23).Take(Rate / 4)], Rate));
            await File.WriteAllTextAsync(Path.Combine(root, "set.sfz"), sfz);
            string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nsampler lead {\n  mode " + mode + "\n  sfz { file set.sfz }\n}\n";
            BlockNode block;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static readonly object[] Whole = [new { bar = 1, beat = 2, beats = 4, pitch = 60, velocity = 100 }];
    private static readonly object[] Tied = [new { bar = 1, beat = 2, beats = 2, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0, beats = 2, pitch = 60, velocity = 100, tie = true }];

    [Theory]
    [InlineData("hold")]
    [InlineData("oneshot")]
    public async Task A_round_robin_does_not_give_the_second_piece_of_a_tied_note_its_own_turn(string mode)
    {
        const string sfz = "<region> sample=a.wav key=60 seq_length=2 seq_position=1\n<region> sample=b.wav key=60 seq_length=2 seq_position=2\n";
        Assert.Equal(await Render(sfz, Whole, mode), await Render(sfz, Tied, mode));
    }

    [Theory]
    [InlineData("hold")]
    [InlineData("oneshot")]
    public async Task A_random_pick_is_made_once_for_a_tied_note(string mode)
    {
        const string sfz = "<region> sample=a.wav key=60 lorand=0 hirand=0.5\n<region> sample=b.wav key=60 lorand=0.5 hirand=1\n";
        // the pick of a note is seeded by its place in the list: a whole note at place 0 against the first piece at place 0
        Assert.Equal(await Render(sfz, Whole, mode), await Render(sfz, Tied, mode));
    }

    [Fact]
    public async Task A_release_region_sounds_once_for_a_note_that_two_attack_layers_answer()
    {
        const string one = "<region> sample=a.wav key=60\n", two = one + "<region> sample=b.wav key=60\n", release = "<region> sample=r.wav key=60 trigger=release\n";
        short[] tail = Difference(await Render(one + release, Whole), await Render(one, Whole));
        Assert.Contains(tail, x => x != 0);
        Assert.Equal(tail, Difference(await Render(two + release, Whole), await Render(two, Whole)));
        Assert.Equal(tail, Difference(await Render(two + release, Tied), await Render(two, Tied)));
    }

    [Fact]
    public async Task A_held_tied_note_keeps_the_curve_of_its_first_piece_when_it_is_lengthened()
    {
        const string sfz = "<region> sample=a.wav key=60\n";
        var curves = new { pitch = "auto(0:0,3:300)" };
        object[] whole = [new { bar = 1, beat = 2, beats = 4, pitch = 60, velocity = 100, curves }];
        object[] tied = [new { bar = 1, beat = 2, beats = 2, pitch = 60, velocity = 100, curves }, new { bar = 2, beat = 0, beats = 2, pitch = 60, velocity = 100, tie = true }];
        short[] bent = await Render(sfz, whole);
        Assert.NotEqual(await Render(sfz, Whole), bent);   // the curve is heard
        Assert.Equal(bent, await Render(sfz, tied));
    }

    private static short[] Difference(short[] a, short[] b) => [.. a.Zip(b, (x, y) => (short)(x - y))];
}
