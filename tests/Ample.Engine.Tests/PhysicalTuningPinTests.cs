using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The tuning of the physical block (PhysicalTuning): an ample 1 or 2 block plays the lengths of STK exactly as 0.2.2 did, an ample 3 block plays the exact
/// tuning, and the JS twin (web/lib/test/physical-tuning.test.mjs) gives the same samples. Each pin is the first 16 hex digits of the SHA-256 of the 16-bit
/// samples of the model's tuning case (seed 7). The legacy pins were made with the code before the exact tuning (test/pitched-tuning, 8ed774d6d); the
/// JS test pins the same numbers.
/// </summary>
public sealed class PhysicalTuningPinTests : IDisposable
{
    private const int Rate = 44100;
    private const int Bar = 2 * Rate;

    /// <summary>The samples of 0.2.2 (STK's lengths).</summary>
    internal static readonly Dictionary<string, string> LegacyPins = new(StringComparer.Ordinal)
    {
        ["stifkarp"] = "53db623c879c04a0",
        ["flute"] = "15b3bc5796ec96ec",
        ["saxofony"] = "154fa3f9367ad0ad",
        ["blowhole"] = "9a1949ea9e4a37fb",
        ["bowed"] = "3d30ecb7b0cb5873",
        ["plucked"] = "405b3d64638d6a23",
        ["sitar"] = "2aa171b58bf2184a",
        ["mandolin"] = "a6853496e8d74a59",
        ["guitar"] = "8fee31bd7469f30d",
        ["percflut"] = "b22e32e3c9de5bdf",
    };

    /// <summary>The samples of the exact tuning (ample 3).</summary>
    internal static readonly Dictionary<string, string> ExactPins = new(StringComparer.Ordinal)
    {
        ["stifkarp"] = "ca8593d886579987",
        ["flute"] = "106cceaa6afe9354",
        ["saxofony"] = "78f5944d4ec8b53c",
        ["blowhole"] = "4acdbe980ad22352",
        ["bowed"] = "55e281e8003196fb",
        ["plucked"] = "d9a474c719ceb13e",
        ["sitar"] = "4042634f6a66380c",
        ["mandolin"] = "3a5729bf6110c6a5",
        ["guitar"] = "b1ec4968e78aaaa9",
        ["percflut"] = "82b094bbc1f9dc2f",
    };

    private static readonly int[] Wide = [36, 48, 60, 72, 84];
    private static readonly int[] Mid = [48, 55, 60, 69, 76];
    private static readonly int[] Flute = [55, 60, 69, 76, 84];

    private readonly string folder = Directory.CreateTempSubdirectory("ample-tuning-pin-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    private static int[] NotesOf(string model) =>
        model is "sitar" or "plucked" or "mandolin" or "guitar" or "stifkarp" ? Wide : model == "flute" ? Flute : Mid;

    private async Task<string> PinAsync(string model, int version, string? tuning)
    {
        int[] pitches = NotesOf(model);
        string song = $"composition \"t\" {{ ample {version}  tempo 120  master-seed 7 }}\n\nphysical b {{\n  model {model}\n"
            + (tuning is null ? string.Empty : $"  tuning {tuning}\n") + "}\n";
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "b");
        string notes = "{\"notes\":[" + string.Join(",", pitches.Select((p, i) =>
            $"{{\"bar\":{i + 1},\"pitch\":{p},\"beat\":0,\"beats\":3,\"velocity\":100}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates["physical"], Rate, Bar, 1, pitches.Length, Enumerable.Range(1, pitches.Length).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, folder)
        {
            AmpleVersion = version,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "physical");
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        short[] left = ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer.Left;
        byte[] bytes = new byte[left.Length * 2];
        Buffer.BlockCopy(left, 0, bytes, 0, bytes.Length);
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("the pins are of little-endian samples");
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
    }

    [Fact]
    public void The_pins_cover_every_model_the_tuning_changes()
    {
        Assert.Equal(PhysicalTuning.Models.Order(StringComparer.Ordinal), LegacyPins.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(PhysicalTuning.Models.Order(StringComparer.Ordinal), ExactPins.Keys.Order(StringComparer.Ordinal));
        Assert.All(PhysicalTuning.Models, m => Assert.NotEqual(LegacyPins[m], ExactPins[m]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Trait("Speed", "Slow")]
    public async Task An_old_song_plays_the_samples_of_0_2_2(int version)
    {
        foreach (string model in PhysicalTuning.Models) Assert.Equal((model, LegacyPins[model]), (model, await PinAsync(model, version, null)));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_ample_3_block_with_the_legacy_word_plays_the_samples_of_0_2_2_and_one_without_plays_the_exact_tuning()
    {
        foreach (string model in PhysicalTuning.Models)
        {
            Assert.Equal((model, LegacyPins[model]), (model, await PinAsync(model, 3, PhysicalTuning.Legacy)));
            Assert.Equal((model, ExactPins[model]), (model, await PinAsync(model, 3, null)));
            Assert.Equal((model, ExactPins[model]), (model, await PinAsync(model, 2, PhysicalTuning.Exact)));
        }
    }
}
