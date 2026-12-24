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
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["band/16-bit"] = "AE1B555B086BD5403901EA89 16-bit stereo",
        ["band/16-bit-mono"] = "E59C4D98E751AEF6E1F45C38 16-bit mono",
        ["band/float"] = "548686C3DEFE85D1D40E80CA float stereo",
        ["band/float-mono"] = "70506C3996E5706C7E38CBB0 float mono",
        ["high-12-curve/16-bit"] = "4ACD3A80500A0799BBFE6BEA 16-bit stereo",
        ["high-12-curve/16-bit-mono"] = "3465AD36A942F60A01E6F6BE 16-bit mono",
        ["high-12-curve/float"] = "276F8D8E17EF60F2863AED36 float stereo",
        ["high-12-curve/float-mono"] = "C784E68BC5FF4844EB6812F5 float mono",
        ["high-36-curve/16-bit"] = "6390B3529F15A4F01259E735 16-bit stereo",
        ["high-36-curve/16-bit-mono"] = "F1FEA4CE0E379A392EEFA3CD 16-bit mono",
        ["high-36-curve/float"] = "80B49F8557F083CE1865E4E2 float stereo",
        ["high-36-curve/float-mono"] = "209A68D2ED567426A59CC34B float mono",
        ["high-resonant/16-bit"] = "FEE055F546EF1BA733D592D3 16-bit stereo",
        ["high-resonant/16-bit-mono"] = "A06C58A0412A587C2762E9F6 16-bit mono",
        ["high-resonant/float"] = "CDA9CB26828FFF63E8F987B5 float stereo",
        ["high-resonant/float-mono"] = "0507CEEA60CD36EBFAB6359F float mono",
        ["lfo-square/16-bit"] = "DE356F7E15B665C1228F6EA1 16-bit stereo",
        ["lfo-square/16-bit-mono"] = "3D40C798F6CB15308A7C3FD2 16-bit mono",
        ["lfo-square/float"] = "92BEC885E89E21200C9FC402 float stereo",
        ["lfo-square/float-mono"] = "2BCB3A4EC763D341DB893742 float mono",
        ["lfo/16-bit"] = "AB640C8EFCBAAD9658E47E62 16-bit stereo",
        ["lfo/16-bit-mono"] = "47B4474EC8EFF5570E01F504 16-bit mono",
        ["lfo/float"] = "A2B25069167B7EA7F6FCB366 float stereo",
        ["lfo/float-mono"] = "584E60B1F944F2A8F98A538C float mono",
        ["low-12-curve/16-bit"] = "26CB0BC9881E82745CEAC303 16-bit stereo",
        ["low-12-curve/16-bit-mono"] = "8EB61D841928EB2D9ADB9630 16-bit mono",
        ["low-12-curve/float"] = "88A8677B340D398FA05E013D float stereo",
        ["low-12-curve/float-mono"] = "4996B0A4B61F956C39334255 float mono",
        ["low-24-curve/16-bit"] = "032965DCA9D117DC2B5AD03F 16-bit stereo",
        ["low-24-curve/16-bit-mono"] = "1024C13A5C1E7DF32B10640C 16-bit mono",
        ["low-24-curve/float"] = "1AA3492D4A3FF6FF5EAD168E float stereo",
        ["low-24-curve/float-mono"] = "D3CAA238E29365A723C47B39 float mono",
        ["low-24/16-bit"] = "8C3066FF08147C9BF6934CFB 16-bit stereo",
        ["low-24/16-bit-mono"] = "EEFF1DE6E89BCAE5615D510E 16-bit mono",
        ["low-24/float"] = "8904AED0829B91BBC17F9966 float stereo",
        ["low-24/float-mono"] = "F0CF9A369F3A39C20D36FE26 float mono",
        ["notch/16-bit"] = "AA782C3FDCD6891EDCDE6162 16-bit stereo",
        ["notch/16-bit-mono"] = "92064E2F184BB9F28B2BB126 16-bit mono",
        ["notch/float"] = "E6D34066062449A532A13897 float stereo",
        ["notch/float-mono"] = "0BAE689425C09BEDD1E15FEE float mono",
        ["resonance-curve-fixed-cutoff/16-bit"] = "9FACD43E39C958DD1C4EEDC2 16-bit stereo",
        ["resonance-curve-fixed-cutoff/16-bit-mono"] = "DED5226F4860F34E0E7FAB66 16-bit mono",
        ["resonance-curve-fixed-cutoff/float"] = "181504D0B71613D83A805202 float stereo",
        ["resonance-curve-fixed-cutoff/float-mono"] = "4C9E11D89C79E59F519938BE float mono",
        ["resonance-curve/16-bit"] = "77B13947D2D4C06CC3E22551 16-bit stereo",
        ["resonance-curve/16-bit-mono"] = "CBC1A789ED7690BFCC66CBB6 16-bit mono",
        ["resonance-curve/float"] = "983D83D277204FC8CC2814A9 float stereo",
        ["resonance-curve/float-mono"] = "68DD0A59B618A1AF64F9830C float mono",
        ["two-clean-fixed/16-bit"] = "94D6EB84496B39795C2F8865 16-bit stereo",
        ["two-clean-fixed/16-bit-mono"] = "A2694B4CB0BC33E538942651 16-bit mono",
        ["two-clean-fixed/float"] = "5291A39688B9C75988865A99 float stereo",
        ["two-clean-fixed/float-mono"] = "0689FD56A309DC28D4D1E3B2 float mono",
        ["two-clean/16-bit"] = "82950F2F2325FCB7A5732C9F 16-bit stereo",
        ["two-clean/16-bit-mono"] = "CDA5412AD35F0F9D7AA8DB6E 16-bit mono",
        ["two-clean/float"] = "DC04DEE3A67CE74A0FA70FA9 float stereo",
        ["two-clean/float-mono"] = "5E8DB92F6333077903803412 float mono",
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
