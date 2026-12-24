using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The compressor laws (a knee, nectar, a reduction in dB) give the bytes they gave before their threshold was kept from one sample to the next (plan D
/// step 10, the filter memo): fixed thresholds and threshold curves, over an input of bursts with silence between them, in 16 bits (ample 1) and in float
/// (ample 4), mono and stereo, pinned by a hash recorded with the code before the change (<c>AMPLE_PIN_RECORD=&lt;file&gt;</c>).
/// </summary>
public sealed class CompressorThresholdPinTests
{
    private const int Rate = 44100, Bars = 3, Frames = Bars * Rate;

    private static readonly (string Name, string Body)[] Cases =
    [
        ("db", "  reduction db\n  threshold -24 dB\n"),
        ("nectar", "  mode nectar\n  threshold -20 dB\n"),
        ("knee", "  knee 6 dB\n  threshold -18 dB\n  ratio 6\n"),
        ("db-curve", "  reduction db\n  threshold auto(1:-30, 2:-12, 3:-24)\n"),
        ("knee-curve", "  knee 3 dB\n  threshold auto(1:-40, 3:-6)\n"),
        ("nectar-curve", "  mode nectar\n  threshold auto(1:-10, 2.5:-36)\n  ratio 8\n"),
    ];

    // recorded on 17dc1428f (before the change) with AMPLE_PIN_RECORD
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["db-curve/16-bit"] = "0B6F772071F67492FFF6499F 16-bit stereo",
        ["db-curve/16-bit-mono"] = "80F65A07373D2EBD6678BD31 16-bit mono",
        ["db-curve/float"] = "052BEC7535482E68EEBF5524 float stereo",
        ["db-curve/float-mono"] = "E3B5BAFBCB6C34A24F9F8279 float mono",
        ["db/16-bit"] = "885B26F8570F77713149D85B 16-bit stereo",
        ["db/16-bit-mono"] = "402B536DAA01412EBD12933D 16-bit mono",
        ["db/float"] = "AD800E46F573B27B985DE497 float stereo",
        ["db/float-mono"] = "C16BEBD126485C2C07A58FF8 float mono",
        ["knee-curve/16-bit"] = "9599245D1B34F51486D3942B 16-bit stereo",
        ["knee-curve/16-bit-mono"] = "FB1C89C80E5F828C6FBE66C1 16-bit mono",
        ["knee-curve/float"] = "A3B69C4CA7C069489A7A2BDD float stereo",
        ["knee-curve/float-mono"] = "3BC562E54A0F9D27536C64EB float mono",
        ["knee/16-bit"] = "7F3243F433511CE1BBBB93FC 16-bit stereo",
        ["knee/16-bit-mono"] = "EB580198581129F4316AB02A 16-bit mono",
        ["knee/float"] = "9DAD260231D2EAD80D72A80B float stereo",
        ["knee/float-mono"] = "071392C837248C3D67332161 float mono",
        ["nectar-curve/16-bit"] = "C8E0ACC84F4AF194ECCC71A5 16-bit stereo",
        ["nectar-curve/16-bit-mono"] = "BE95CECA19E13A0E8FF83F01 16-bit mono",
        ["nectar-curve/float"] = "67A2BD2E739CDD5B6F9B192E float stereo",
        ["nectar-curve/float-mono"] = "29A7BC0381A7F677A8DB8181 float mono",
        ["nectar/16-bit"] = "234CD9E368B3B1C3208B339A 16-bit stereo",
        ["nectar/16-bit-mono"] = "0B79C519BE28EFCBECB44CF8 16-bit mono",
        ["nectar/float"] = "B419B2B7022B505CDC9D0628 float stereo",
        ["nectar/float-mono"] = "DE66AB6A9364E6902E843D1A float mono",
    };

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach ((string name, _) in Cases)
        {
            data.Add(name + "/16-bit");
            data.Add(name + "/16-bit-mono");
            data.Add(name + "/float");
            data.Add(name + "/float-mono");
        }

        return data;
    }

    // bursts of a tenth of a second every half second, a tone and a little noise, silence between them
    private static double Sample(int side, int i)
    {
        if (i % (Rate / 2) >= Rate / 10) return 0;
        double tone = 0.7 * Math.Sin((2 * Math.PI * (220.7 + (side * 1.3)) * i / Rate) + side); // sample-math-ok: test input
        double noise = (((i * 7919L) + (side * 104729L)) % 2003 / 2003.0) - 0.5;
        return tone + (0.1 * noise);
    }

    private static byte[] Input(bool stereo, bool floats)
    {
        if (floats)
        {
            float[] left = [.. Enumerable.Range(0, Frames).Select(i => (float)Sample(0, i))];
            return FloatTake.Encode(left, stereo ? [.. Enumerable.Range(0, Frames).Select(i => (float)Sample(1, i))] : null, Rate);
        }

        short[] l = [.. Enumerable.Range(0, Frames).Select(i => (short)Math.Round(Sample(0, i) * 32767))];
        if (!stereo) return Wav.Encode(l, Rate);
        short[] r = [.. Enumerable.Range(0, Frames).Select(i => (short)Math.Round(Sample(1, i) * 32767))];
        return StereoWav.Encode(new StereoBuffer(l, r), Rate);
    }

    private static async Task<string> HashAsync(string body, bool floats, bool stereo)
    {
        string song = "composition \"x\" { ample " + (floats ? "4" : "1") + "  tempo 120  master-seed 7 }\n\ncompressor b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates["compressor"], Rate, Rate, 1, Bars, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]> { ["in"] = Input(stereo, floats) }, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = floats ? 4 : 1,
            FloatTakes = floats,
            FloatAll = floats,
        };
        try
        {
            IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "compressor").RenderAsync(request, CancellationToken.None);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (RenderOutput output in outputs)
            {
                hash.AppendData(System.Text.Encoding.UTF8.GetBytes(output.Role + ":" + output.Data.Length + ":"));
                hash.AppendData(output.Data);
            }

            string kind = FloatTake.Is(outputs[0].Data) ? " float" : " 16-bit";
            return Convert.ToHexString(hash.GetHashAndReset())[..24] + kind + (ChannelAudio.IsStereo(outputs[0].Data) ? " stereo" : " mono");
        }
        catch (AmpleException e)
        {
            return "error " + e.DiagnosticCode;
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task A_compressor_law_gives_the_bytes_it_gave_before_its_threshold_was_kept(string id)
    {
        string name = id[..id.IndexOf('/', StringComparison.Ordinal)];
        string body = Cases.Single(c => c.Name == name).Body;
        string got = await HashAsync(body, id.Contains("/float", StringComparison.Ordinal), !id.EndsWith("-mono", StringComparison.Ordinal));
        if (Environment.GetEnvironmentVariable("AMPLE_PIN_RECORD") is { Length: > 0 } record)
        {
            lock (Cases) File.AppendAllText(record, $"        [\"{id}\"] = \"{got}\",\n");
            return;
        }

        Assert.True(Pinned.ContainsKey(id), id + " is not pinned: " + got);
        Assert.Equal(Pinned[id], got);
        Assert.DoesNotContain("error", got, StringComparison.Ordinal);
    }
}
