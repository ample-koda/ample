using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The bytes of the blocks that got a live twin in the spectral and joining work (W24, W28, W29): convolution, vocoder, crossfade, region-merge and cut.
/// The digests were taken with the code before the twins, so the shared per-sample and per-block functions keep Build exactly as it was.
/// </summary>
[Trait("Category", "Effects")]
public sealed class SpectralFingerprintTests : IDisposable
{
    private const int Rate = 16000;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-spectral-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    [Theory]
    [InlineData("on", "0", false, "-")]
    [InlineData("off", "35", true, "-")]
    [InlineData("on", "0", true, "long")]
    public async Task Convolution_bytes_stay_those_of_the_code_before_the_live_twin(string normalize, string predelay, bool stereo, string ir)
    {
        short[] impulse = Noise(ir == "long" ? 9000 : 2500, 9000, 3);
        for (int i = 0; i < impulse.Length; i++) impulse[i] = (short)(impulse[i] * (impulse.Length - i) / impulse.Length);
        await File.WriteAllBytesAsync(Path.Combine(folder, "ir.wav"), Wav.Encode(impulse, Rate));
        byte[] input = Input(stereo, Rate * 2);
        Dictionary<string, string> parameters = new()
        {
            ["file"] = "ir.wav",
            ["mix"] = "45",
            ["level"] = "-2",
            ["normalize"] = normalize,
            ["predelay"] = predelay,
        };
        byte[] output = (await RenderAsync(ExtraEffects.All, "convolution", parameters, new() { ["in"] = input })).Single(o => o.Role == "out").Data;
        Check(Hash(output), "convolution", normalize, predelay, stereo, ir);
    }

    [Theory]
    [InlineData(false, false, "0")]
    [InlineData(true, true, "3")]
    [InlineData(false, true, "-5")]
    public async Task Vocoder_bytes_stay_those_of_the_code_before_the_live_twin(bool stereoVoice, bool stereoCarrier, string shift)
    {
        Dictionary<string, string> parameters = new()
        {
            ["bands"] = "16",
            ["shift"] = shift,
            ["mix"] = "80",
            ["sibilance"] = "50",
            ["gain"] = "-3",
        };
        Dictionary<string, byte[]> inputs = new() { ["modulator"] = Input(stereoVoice, Rate * 2, 11), ["carrier"] = Input(stereoCarrier, (Rate * 2) - 700, 23) };
        byte[] output = (await RenderAsync(ExtraEffects.All, "vocoder", parameters, inputs, seed: 77)).Single(o => o.Role == "out").Data;
        Check(Hash(output), "vocoder", stereoVoice, stereoCarrier, shift);
    }

    [Theory]
    [InlineData("1.5", "1", "equal", true)]
    [InlineData("0.5s", "0.4s", "lin", false)]
    public async Task Crossfade_bytes_stay_those_of_the_code_before_the_live_twin(string start, string length, string shape, bool both)
    {
        Dictionary<string, byte[]> inputs = new() { ["a"] = Input(true, Rate * 4, 5) };
        if (both) inputs["b"] = Input(false, Rate * 3, 9);
        Dictionary<string, string> parameters = new() { ["start"] = start, ["length"] = length, ["shape"] = shape };
        byte[] output = (await RenderAsync(BuiltInRenderers.All, "crossfade", parameters, inputs, bars: 2)).Single(o => o.Role == "out").Data;
        Check(Hash(output), "crossfade", start, length, shape, both);
    }

    [Fact]
    public async Task Region_merge_bytes_stay_those_of_the_code_before_the_live_twin()
    {
        Dictionary<string, byte[]> inputs = new() { ["body"] = Input(true, Rate * 2, 5, 30000), ["region"] = Input(false, Rate, 9, 20000) };
        byte[] output = (await RenderAsync(BuiltInRenderers.All, "region-merge", [], inputs)).Single(o => o.Role == "out").Data;
        Check(Hash(output), "region-merge");
    }

    [Theory]
    [InlineData("0.25s", "1.5s", "", "off")]
    [InlineData("", "", "0.8s", "off")]
    [InlineData("0.1s", "0.6s", "", "on")]
    public async Task Cut_bytes_stay_those_of_the_code_before_the_live_twin(string start, string end, string first, string loop)
    {
        Dictionary<string, string> parameters = new() { ["loop"] = loop };
        if (start.Length > 0) parameters["start"] = start;
        if (end.Length > 0) parameters["end"] = end;
        if (first.Length > 0) parameters["first"] = first;
        byte[] output = (await RenderAsync(BuiltInRenderers.All, "cut", parameters, new() { ["in"] = Input(true, Rate * 2, 3) })).Single(o => o.Role == "out").Data;
        Check(Hash(output), "cut", start, end, first, loop);
    }

    // the digests taken with the code before the live twins (2026-11-26)
    private static void Check(string hash, params object[] key)
    {
        string name = string.Join('|', key.Select(k => k.ToString()));
        Assert.True(Digests.TryGetValue(name, out string? digest), $"no digest for {name}: {hash}");
        Assert.True(digest == hash, $"{name} gives {hash}, the code before gave {digest}");
    }

    private static readonly Dictionary<string, string> Digests = new(StringComparer.Ordinal)
    {
        // the convolution pins are taken again after #2048: at 16 kHz the response is made unit energy at 44100 and resampled,
        // so a take at another rate keeps the build's wet level
        ["convolution|off|35|True|-"] = "8EFECE5534B0A1536BCB3A55F2C16FAB0B34169BDA75D7FA395DA5148C7AEECE",
        ["convolution|on|0|False|-"] = "D2C3CFD741A8D87ABA9BCDBB799F17B862FAA864381804A30B389E6A6EA04AC0",
        ["convolution|on|0|True|long"] = "0FC7530986EF5A806BC963D2E75851335693A64FE0D01736109F4F0D88D20DE3",
        ["crossfade|0.5s|0.4s|lin|False"] = "73D441F52FE75953C865C5F797E25DEDC7D295D25151381F3C485C445C3E544A",
        ["crossfade|1.5|1|equal|True"] = "20842495EB83A39D07BAE435CEBA802CC733436E608B40E6108B3628E6F44A1B",
        ["cut|0.1s|0.6s||on"] = "11A2F838834D9964D206CD10DD6F568A06D21CAC4F4BE5A7E0B9158C612175E4",
        ["cut|0.25s|1.5s||off"] = "687A9C93EBD36C751ECD38EE484A81462712688E8F8D4147ECA153AE2AD7B131",
        ["cut|||0.8s|off"] = "65F56977C94C4DD35683D55F9DCB9F676988E6F0FDD19DB605962FEBC2A67ABE",
        ["region-merge"] = "BFB67C93E4BCCAE804592EE338E0B3BD0C541C2B5F49391CBB946FFA20928149",
        // vocoder version 2 (2026-12-02): the hiss of the s sounds, opened by an unvoiced detector and put on the level of the carrier (the sibilance fix), gives new bytes
        ["vocoder|False|False|0"] = "7C89D98984D0DF97C24CACE35D42D428FB74ED6B4D2948EFA2728CB8362AF450",
        ["vocoder|False|True|-5"] = "D22CB22E6D2A7869F9E0B4FC9315672BD16B933B684345A579AD2F6AE9932CBE",
        ["vocoder|True|True|3"] = "98A41EF3BF8CAD2C8734ACED807987C01229ED9E529D4E00EDE0F8D58BB7BC29",
    };

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private async Task<IReadOnlyList<RenderOutput>> RenderAsync(
        IReadOnlyList<IBlockRenderer> renderers, string type, Dictionary<string, string> parameters, Dictionary<string, byte[]> inputs, ulong seed = 1, int bars = 1)
    {
        BlockNode block = new() { Type = type, Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate, 1, bars, new HashSet<int> { 1 }, inputs, seed, folder);
        return await renderers.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
    }

    private static byte[] Input(bool stereo, int length, int seed = 1, int amplitude = 12000)
    {
        short[] left = Noise(length, amplitude / 3, seed), right = Noise(length, amplitude / 3, seed + 100);
        for (int i = 0; i < length; i++)
        {
            int tone = (int)(amplitude * 2 / 3 * Math.Sin(i * 0.031 * (1 + (i / 4000 % 3))));
            left[i] = (short)Math.Clamp(left[i] + tone, short.MinValue, short.MaxValue);
            right[i] = (short)Math.Clamp(right[i] - (tone / 2), short.MinValue, short.MaxValue);
        }

        return stereo ? StereoWav.Encode(new StereoBuffer(left, right), Rate) : Wav.Encode(left, Rate);
    }

    private static short[] Noise(int length, int amplitude, int seed)
    {
        short[] x = new short[length];
        uint state = (uint)seed;
        for (int i = 0; i < length; i++)
        {
            state = (state * 1664525) + 1013904223;
            x[i] = (short)(((int)(state >> 16) % (2 * amplitude + 1)) - amplitude);
        }

        return x;
    }
}
