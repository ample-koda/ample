using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The flute presets and options of ample 3 through the renderer: touching notes (legato) from C4 to C6. Each pin is the first 16 hex digits of the
/// SHA-256 of the 16-bit samples (seed 7); the JS twin (web/lib/test/flute-presets.test.mjs) pins the same numbers, so both give the same samples.
/// </summary>
public sealed class PhysicalFlutePresetPinTests : IDisposable
{
    private const int Rate = 44100;
    private const int Bar = 2 * Rate;
    private static readonly int[] Pitches = [60, 64, 67, 72, 76, 79, 84, 72];

    // every flute option of ample 3 at a value that is not its default
    private const string Options =
        "jet 150 %|jet-reflection 30 %|end-reflection 70 %|breath-sustain 60 %|legato on|voices 1|glide 20 ms|breath-attack 30 ms|noise-delay 50 ms|noise-fade 200 ms";

    /// <summary>The cases: the lines of the block, and the pin.</summary>
    public static TheoryData<string, string> Cases() => new()
    {
        { "preset velvet|high-notes ample-legacy-v0.3.2", "da83a17a472f005b" },
        { "preset velvet-pure|high-notes ample-legacy-v0.3.2", "823bdedbed449872" },
        { "preset crystal", "d25d86b855ecf4ab" },
        { Options, "79c1fb973b119524" },
    };

    private readonly string folder = Directory.CreateTempSubdirectory("ample-flute-pin-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_presets_and_options_play_their_pinned_samples(string lines, string pin) =>
        Assert.Equal((lines, pin), (lines, await PinAsync(lines)));

    private async Task<string> PinAsync(string lines)
    {
        string song = "composition \"t\" { ample 3  tempo 120  master-seed 7 }\n\nphysical b {\n  model flute\n"
            + string.Concat(lines.Split('|').Select(l => $"  {l}\n")) + "}\n";
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "b");
        string notes = "{\"notes\":[" + string.Join(",", Pitches.Select((p, i) =>
            $"{{\"bar\":{(i / 4) + 1},\"pitch\":{p},\"beat\":{i % 4},\"beats\":1,\"velocity\":96}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates["physical"], Rate, Bar, 1, 3, Enumerable.Range(1, 3).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, folder)
        {
            AmpleVersion = 3,
        };
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "physical");
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        short[] left = ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer.Left;
        byte[] bytes = new byte[left.Length * 2];
        Buffer.BlockCopy(left, 0, bytes, 0, bytes.Length);
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("the pins are of little-endian samples");
        return Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];
    }
}
