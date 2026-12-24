using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The mixer and the bus give the bytes they gave before their whole-song copies were taken out (plan D step 10, piece 2b): every case mixes four inputs of
/// different kinds and lengths, one of them placed later and one earlier, in 16 bits (ample 1) and in float (ample 4), and its output is pinned by a hash
/// recorded with the code before the change. A case that changes here changed the sound; a new case is recorded with <c>AMPLE_PIN_RECORD=&lt;file&gt;</c>
/// on the commit before the change.
/// </summary>
public sealed class MixerPinTests
{
    private const int Rate = 44100, Bars = 3, Frames = Bars * Rate;

    private static readonly (string Name, string Type, string Body)[] Cases =
    [
        ("mixer", "mixer", "  gains \"0 -3 -6.5 2\"\n"),
        ("mixer-pan", "mixer", "  gains \"0 -3 0 -1\"\n  pan \"l 12 -20 r\"\n"),
        ("mixer-loud", "mixer", "  gains \"12 12 9 6\"\n"),
        ("mixer-channels-mono", "mixer", "  gains \"0 -2 -4 0\"\n  pan \"l c r c\"\n  channels mono\n"),
        ("mixer-channels-stereo", "mixer", "  gains \"-1 -2 -3 -4\"\n  channels stereo\n"),
        ("mixer-mutes-solos", "mixer", "  gains \"0 0 0 0\"\n  mutes \"off on off off\"\n  solos \"on on off on\"\n"),
        ("mixer-fader", "mixer", "  gains \"0 -3 -6 0\"\n  fader 70 %\n"),
        ("mixer-fader-curve", "mixer", "  gains \"0 -3 -6 0\"\n  fader auto(1:20, 3:100)\n"),
        ("bus", "bus", "  gains \"0 -3 -6.5 2\"\n  gain -4 dB\n"),
        ("bus-curve", "bus", "  gains \"0 -3 -6 0\"\n  gain auto(1:-12, 3:0)\n  fader 80 %\n"),
        ("bus-mute", "bus", "  gains \"0 0 0 0\"\n  mute on\n"),
    ];

    // inputs: which are stereo, their lengths and where they are placed (a placement in samples from the start of the mix)
    private static readonly (bool Stereo, int Frames, long Offset)[] Shapes =
    [
        (false, Frames, 0),
        (true, Frames - 5000, 3000),
        (true, Frames, -7000),
        (false, Frames / 2, 0),
    ];

    // recorded on 389d7b98a (before the change) with AMPLE_PIN_RECORD
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["bus-curve/16-bit"] = "048168CFDB5748E7762FECF3 16-bit stereo",
        ["bus-curve/16-bit-mono"] = "46B79E23A49F0790FAC4BCCD 16-bit mono",
        ["bus-curve/float"] = "F8850C494D4816A771435C21 float stereo",
        ["bus-curve/float-mono"] = "B4A17098EA1B2769149CBC0F float mono",
        ["bus-mute/16-bit"] = "372EF478DD115B0383F996FD 16-bit stereo",
        ["bus-mute/16-bit-mono"] = "1C96FB00E8BC43A58B0E93C1 16-bit mono",
        ["bus-mute/float"] = "E9AB022AC837F58F36467E8E float stereo",
        ["bus-mute/float-mono"] = "9494EC0FACE1CCF205977CFD float mono",
        ["bus/16-bit"] = "AA0EAEC47217E42261305DAD 16-bit stereo",
        ["bus/16-bit-mono"] = "A748BD23194301710E09B891 16-bit mono",
        ["bus/float"] = "A5978A1C1C1957EB479FD294 float stereo",
        ["bus/float-mono"] = "5425973B725B561EA033E932 float mono",
        ["mixer-channels-mono/16-bit"] = "7E6B49124235E01F7B5113E2 16-bit mono",
        ["mixer-channels-mono/16-bit-mono"] = "13E69F8E3BAC3E0AE23454E2 16-bit mono",
        ["mixer-channels-mono/float"] = "BBC9B0FA38B368A28144DF19 float mono",
        ["mixer-channels-mono/float-mono"] = "D5959EB74234AF2BD1B570D4 float mono",
        ["mixer-channels-stereo/16-bit"] = "2D017C0E5FBB5DE389C5AF4E 16-bit stereo",
        ["mixer-channels-stereo/16-bit-mono"] = "F583CBBE02D5CBD67A67A613 16-bit stereo",
        ["mixer-channels-stereo/float"] = "100427BACB3C6BF0C1E7946C float stereo",
        ["mixer-channels-stereo/float-mono"] = "473EE1DCA4267E1429DA21FC float stereo",
        ["mixer-fader-curve/16-bit"] = "B40F9AED15F829B5E3E9D3F8 16-bit stereo",
        ["mixer-fader-curve/16-bit-mono"] = "37F66AFF6E1180EA79DFB891 16-bit mono",
        ["mixer-fader-curve/float"] = "D9D11C14615768D0D79BDDBD float stereo",
        ["mixer-fader-curve/float-mono"] = "A8BF5008D84AADC8104A1E02 float mono",
        ["mixer-fader/16-bit"] = "CFAC1746F8AEFC2994CAC2A6 16-bit stereo",
        ["mixer-fader/16-bit-mono"] = "D61F733EAC61BD41D1EA34FA 16-bit mono",
        ["mixer-fader/float"] = "6D0800A511EC13CE2F59A7E5 float stereo",
        ["mixer-fader/float-mono"] = "6D30786C200F42DD6FE7AC0D float mono",
        ["mixer-loud/16-bit"] = "1123E4865B1B5CBB3D0DF00F 16-bit stereo",
        ["mixer-loud/16-bit-mono"] = "6DED15E8B4B6BAB693F587AD 16-bit mono",
        ["mixer-loud/float"] = "A1FD47CEC8CB63145C6BEC49 float stereo",
        ["mixer-loud/float-mono"] = "ECF51859E8B692C48CF5B331 float mono",
        ["mixer-mutes-solos/16-bit"] = "5F1C9808360C857BCF40DF21 16-bit stereo",
        ["mixer-mutes-solos/16-bit-mono"] = "248C05DF0DE7F79970088FC1 16-bit mono",
        ["mixer-mutes-solos/float"] = "F0C22876C5FD68A3265D085E float stereo",
        ["mixer-mutes-solos/float-mono"] = "47B125041DC30823E799D91B float mono",
        ["mixer-pan/16-bit"] = "985865E19BE66183112C7F48 16-bit stereo",
        ["mixer-pan/16-bit-mono"] = "22E551E17B70287844611944 16-bit stereo",
        ["mixer-pan/float"] = "363D916A30BEFFD81FFF19DE float stereo",
        ["mixer-pan/float-mono"] = "50218663F3DFA7124060A82B float stereo",
        ["mixer/16-bit"] = "2A9072E6161EFD460ED53AD6 16-bit stereo",
        ["mixer/16-bit-mono"] = "DC82A7B3E91DCBE6C26F5136 16-bit mono",
        ["mixer/float"] = "B8702C9F73DD6893E92E674D float stereo",
        ["mixer/float-mono"] = "3F51A8E5FD6C02D76D0E185A float mono",
    };

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach ((string name, _, _) in Cases)
        {
            data.Add(name + "/16-bit");
            data.Add(name + "/16-bit-mono");
            data.Add(name + "/float");
            data.Add(name + "/float-mono");
        }

        return data;
    }

    private static double Sample(int k, int side, int i)
    {
        double hz = 110.3 * (k + 1) + (side * 3.1);
        return 0.3 * Math.Sin((2 * Math.PI * hz * i / Rate) + k + side) * (0.4 + (0.6 * i / Frames)); // sample-math-ok: test input
    }

    private static byte[] Input(int k, bool stereo, int frames, bool floats)
    {
        if (floats)
        {
            float[] left = [.. Enumerable.Range(0, frames).Select(i => (float)Sample(k, 0, i))];
            return FloatTake.Encode(left, stereo ? [.. Enumerable.Range(0, frames).Select(i => (float)Sample(k, 1, i))] : null, Rate);
        }

        short[] l = [.. Enumerable.Range(0, frames).Select(i => (short)Math.Round(Sample(k, 0, i) * 32767))];
        if (!stereo) return Wav.Encode(l, Rate);
        short[] r = [.. Enumerable.Range(0, frames).Select(i => (short)Math.Round(Sample(k, 1, i) * 32767))];
        return StereoWav.Encode(new StereoBuffer(l, r), Rate);
    }

    private static async Task<string> HashAsync(string type, string body, bool floats, bool allMono)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        Dictionary<string, byte[]> inputs = [];
        Dictionary<string, InputPlacement> placements = [];
        for (int k = 0; k < Shapes.Length; k++)
        {
            inputs["in" + (k + 1)] = Input(k, Shapes[k].Stereo && !allMono, Shapes[k].Frames, floats);
            if (Shapes[k].Offset != 0) placements["in" + (k + 1)] = new InputPlacement(Shapes[k].Offset);
        }

        RenderRequest request = new(block, spec, Rate, Rate, 1, Bars, new HashSet<int> { 1, 2, 3 }, inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            Placements = placements,
            AmpleVersion = floats ? 4 : 1,
            FloatTakes = floats,
            FloatAll = floats,
        };
        try
        {
            IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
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
    public async Task A_mix_gives_the_bytes_it_gave_before_its_copies_were_taken_out(string id)
    {
        string name = id[..id.IndexOf('/', StringComparison.Ordinal)];
        (_, string type, string body) = Cases.Single(c => c.Name == name);
        string got = await HashAsync(type, body, id.Contains("/float", StringComparison.Ordinal), id.EndsWith("-mono", StringComparison.Ordinal));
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
