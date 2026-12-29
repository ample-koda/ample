using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The filter block gives the bytes it gave before its coefficients were kept from one sample to the next (plan D step 10, the filter memo): every case
/// filters an input of short bursts with silence between them (so the cutoff holds for thousands of samples and the state decays into subnormals), in
/// 16 bits (ample 1) and in float (ample 4), mono and stereo; its output is pinned by a hash recorded with the code before the change. A new case is
/// recorded with <c>AMPLE_PIN_RECORD=&lt;file&gt;</c> on the commit before the change.
/// </summary>
public sealed class FilterCoefficientPinTests
{
    private const int Rate = 44100, Bars = 3, Frames = Bars * Rate;

    private static readonly (string Name, string Body)[] Cases =
    [
        ("low-24", "  type lowpass\n  slope 24\n  cutoff 1800 Hz\n"),
        ("high-resonant", "  type highpass\n  resonance 30 %\n  cutoff 900 Hz\n"),
        ("band", "  type bandpass\n  resonance 50 %\n  cutoff 1200.5 Hz\n"),
        ("notch", "  type notch\n  resonance 40 %\n  cutoff 2500 Hz\n"),
        ("low-24-curve", "  type lowpass\n  slope 24\n  cutoff auto(1:220, 2:4000, 2.5:300, 3:18000)\n"),
        ("low-12-curve", "  type lowpass\n  cutoff auto(1:220, 2:4000, 2.5:300, 3:18000)\n"),
        ("high-12-curve", "  type highpass\n  cutoff auto(1:20, 3:8000)\n"),
        ("resonance-curve", "  type lowpass\n  resonance auto(1:0, 3:80)\n  cutoff auto(1:500, 3:3000)\n"),
        ("resonance-curve-fixed-cutoff", "  type bandpass\n  resonance auto(1:10, 2:90, 3:10)\n  cutoff 700 Hz\n"),
        ("high-36-curve", "  type highpass\n  slope 36\n  cutoff auto(1:20, 3:20000)\n"),
        ("lfo", "  type lowpass\n  slope 48\n  resonance 22 %\n  cutoff 700 Hz\n  lfo_rate 1/1\n  lfo_depth 2 oct\n"),
        ("lfo-square", "  type lowpass\n  resonance 10 %\n  cutoff 400 Hz\n  lfo_rate 1/1\n  lfo_depth 3 oct\n  lfo_shape square\n"),
        ("two-clean", "  model clean\n  type lowpass\n  cutoff auto(1:300, 3:5000)\n"),
        ("two-clean-fixed", "  model clean\n  type highpass\n  resonance 35 %\n  cutoff 650 Hz\n"),
    ];

    // recorded on 17dc1428f (before the change) with AMPLE_PIN_RECORD
    // The float ones were recorded again when the sign of a zero stopped to count: the code with and without Vanishing gave the same 56.
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["band/16-bit"] = "AE1B555B086BD5403901EA89 16-bit stereo",
        ["band/16-bit-mono"] = "E59C4D98E751AEF6E1F45C38 16-bit mono",
        ["band/float"] = "354DF644CE3F1997C50A3F44 float stereo",
        ["band/float-mono"] = "0E7DCDC72D13AE41A5CE1BCD float mono",
        ["high-12-curve/16-bit"] = "4ACD3A80500A0799BBFE6BEA 16-bit stereo",
        ["high-12-curve/16-bit-mono"] = "3465AD36A942F60A01E6F6BE 16-bit mono",
        ["high-12-curve/float"] = "0CA863900F17D3E3AA94325A float stereo",
        ["high-12-curve/float-mono"] = "DC54A0E093296F385A91E60A float mono",
        ["high-36-curve/16-bit"] = "6390B3529F15A4F01259E735 16-bit stereo",
        ["high-36-curve/16-bit-mono"] = "F1FEA4CE0E379A392EEFA3CD 16-bit mono",
        ["high-36-curve/float"] = "541B26AA9CFB80E2E48260C8 float stereo",
        ["high-36-curve/float-mono"] = "80D3C379A31F30F251DDA5B4 float mono",
        ["high-resonant/16-bit"] = "FEE055F546EF1BA733D592D3 16-bit stereo",
        ["high-resonant/16-bit-mono"] = "A06C58A0412A587C2762E9F6 16-bit mono",
        ["high-resonant/float"] = "347373DEBC729E1494917CA5 float stereo",
        ["high-resonant/float-mono"] = "8BE778CC1D949D8A24634B26 float mono",
        ["lfo-square/16-bit"] = "DE356F7E15B665C1228F6EA1 16-bit stereo",
        ["lfo-square/16-bit-mono"] = "3D40C798F6CB15308A7C3FD2 16-bit mono",
        ["lfo-square/float"] = "E19DF7FAE99FFBCB36327ED0 float stereo",
        ["lfo-square/float-mono"] = "DA0180A3332083CDA1D6A278 float mono",
        ["lfo/16-bit"] = "AB640C8EFCBAAD9658E47E62 16-bit stereo",
        ["lfo/16-bit-mono"] = "47B4474EC8EFF5570E01F504 16-bit mono",
        ["lfo/float"] = "B4C56D4303176760D0D343CD float stereo",
        ["lfo/float-mono"] = "02E009C2860D87D59E5F0825 float mono",
        ["low-12-curve/16-bit"] = "26CB0BC9881E82745CEAC303 16-bit stereo",
        ["low-12-curve/16-bit-mono"] = "8EB61D841928EB2D9ADB9630 16-bit mono",
        ["low-12-curve/float"] = "19CA18C5B9B7218AAD702F5C float stereo",
        ["low-12-curve/float-mono"] = "D6FA4E505694769465C00B04 float mono",
        ["low-24-curve/16-bit"] = "032965DCA9D117DC2B5AD03F 16-bit stereo",
        ["low-24-curve/16-bit-mono"] = "1024C13A5C1E7DF32B10640C 16-bit mono",
        ["low-24-curve/float"] = "52F6C0B94E57045EB3A94518 float stereo",
        ["low-24-curve/float-mono"] = "5A30452EF92DCB0E47A98D70 float mono",
        ["low-24/16-bit"] = "8C3066FF08147C9BF6934CFB 16-bit stereo",
        ["low-24/16-bit-mono"] = "EEFF1DE6E89BCAE5615D510E 16-bit mono",
        ["low-24/float"] = "1CC2287EED3D91CF7DED3FAE float stereo",
        ["low-24/float-mono"] = "2586B207ACFCF751E9CA9A16 float mono",
        ["notch/16-bit"] = "AA782C3FDCD6891EDCDE6162 16-bit stereo",
        ["notch/16-bit-mono"] = "92064E2F184BB9F28B2BB126 16-bit mono",
        ["notch/float"] = "BEA5DCFD8E2769FF196B2DC7 float stereo",
        ["notch/float-mono"] = "B809A5137CA09BDD40F22C81 float mono",
        ["resonance-curve-fixed-cutoff/16-bit"] = "9FACD43E39C958DD1C4EEDC2 16-bit stereo",
        ["resonance-curve-fixed-cutoff/16-bit-mono"] = "DED5226F4860F34E0E7FAB66 16-bit mono",
        ["resonance-curve-fixed-cutoff/float"] = "02148331F0D9E9898DE99485 float stereo",
        ["resonance-curve-fixed-cutoff/float-mono"] = "87654EF533214DCBD7ECF1C9 float mono",
        ["resonance-curve/16-bit"] = "77B13947D2D4C06CC3E22551 16-bit stereo",
        ["resonance-curve/16-bit-mono"] = "CBC1A789ED7690BFCC66CBB6 16-bit mono",
        ["resonance-curve/float"] = "FCA029E616A70BDCB0D10C0C float stereo",
        ["resonance-curve/float-mono"] = "C3D5AC5AA6D0FA0F0639E66B float mono",
        ["two-clean-fixed/16-bit"] = "94D6EB84496B39795C2F8865 16-bit stereo",
        ["two-clean-fixed/16-bit-mono"] = "A2694B4CB0BC33E538942651 16-bit mono",
        ["two-clean-fixed/float"] = "C8448A10A1DD57B0DAB7EDFB float stereo",
        ["two-clean-fixed/float-mono"] = "6B1D89A29A97D10C33162956 float mono",
        ["two-clean/16-bit"] = "82950F2F2325FCB7A5732C9F 16-bit stereo",
        ["two-clean/16-bit-mono"] = "CDA5412AD35F0F9D7AA8DB6E 16-bit mono",
        ["two-clean/float"] = "4D17599A47A771F16F107A00 float stereo",
        ["two-clean/float-mono"] = "44F4DD65708014F6B4F7E567 float mono",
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
        double tone = 0.35 * Math.Sin((2 * Math.PI * (220.7 + (side * 1.3)) * i / Rate) + side); // sample-math-ok: test input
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

    // A filter that has rung out stops at 0 and no longer at the smallest number on either side of it, so in silence a zero can have another sign. That is the same
    // sample; every other bit still counts. The samples stand at the end of the take, four bytes each.
    private static byte[] WithoutSignOfZero(byte[] take)
    {
        byte[] copy = [.. take];
        for (int at = copy.Length - 4; at >= 44; at -= 4)
        {
            if (copy[at + 3] == 0x80 && copy[at] == 0 && copy[at + 1] == 0 && copy[at + 2] == 0) copy[at + 3] = 0;
        }

        return copy;
    }

    private static async Task<string> HashAsync(string body, bool floats, bool stereo)
    {
        string song = "composition \"x\" { ample " + (floats ? "4" : "1") + "  tempo 120  master-seed 7 }\n\nfilter b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        RenderRequest request = new(block, EngineRig.Spec.Templates["filter"], Rate, Rate, 1, Bars, new HashSet<int> { 1, 2, 3 },
            new Dictionary<string, byte[]> { ["in"] = Input(stereo, floats) }, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = floats ? 4 : 1,
            FloatTakes = floats,
            FloatAll = floats,
        };
        try
        {
            IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "filter").RenderAsync(request, CancellationToken.None);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            foreach (RenderOutput output in outputs)
            {
                hash.AppendData(System.Text.Encoding.UTF8.GetBytes(output.Role + ":" + output.Data.Length + ":"));
                hash.AppendData(FloatTake.Is(output.Data) ? WithoutSignOfZero(output.Data) : output.Data);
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
    public async Task A_filter_gives_the_bytes_it_gave_before_its_coefficients_were_kept(string id)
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
