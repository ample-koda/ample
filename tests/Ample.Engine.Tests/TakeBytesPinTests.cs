using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The effects whose whole-song copies go (MEM-3) give the bytes they gave before, in ample 1 (16-bit), ample 2 (the float mix into the 16-bit master) and
/// ample 4 (float), mono and stereo. Each row renders takes of 1, 7, 219, 65,534 and 120,003 frames with loud, quiet and silent parts, so a look-ahead or an echo
/// longer than the take is in it, and its outputs are pinned by one hash recorded before the first of those changes (<c>AMPLE_PIN_RECORD=&lt;file&gt;</c>).
/// <see cref="FloatPathPinTests"/> pins the same for one length and the float takes of ample 4.
/// </summary>
public sealed class TakeBytesPinTests
{
    private const int Rate = 44100;

    private static readonly (string Name, string Type, string Body)[] Cases =
    [
        ("limiter", "limiter", "  ceiling -6 dB\n"),
        ("limiter-long", "limiter", "  ceiling -12 dB\n  lookahead 20 ms\n  release 1000 ms\n"),
        ("limiter-curve", "limiter", "  ceiling -6 dB\n  release auto(0s:20, 2s:900)\n"),
        ("limiter-key", "limiter", "  ceiling -6 dB\n"),
        ("master", "master", "  limiter -3 dB\n"),
        ("master-slice", "master", "  slice_from 1\n  slice_to 1\n"),
        ("normalize", "normalize", "  mode loudness\n  loudness -9\n  limit on\n"),
        ("reverse", "reverse", string.Empty),
        ("delay-short", "delay", "  time 1 ms\n  feedback 90 %\n"),
        ("delay", "delay", "  time 250 ms\n  feedback 35 %\n"),
        ("delay-long", "delay", "  time 2000 ms\n  feedback 90 %\n  mix 100 %\n"),
        ("delay-mix-curve", "delay", "  time 1/8\n  feedback 40 %\n  mix auto(1:10, 2:90)\n"),
        ("delay-curves", "delay", "  time auto(0s:80, 2s:300)\n  feedback auto(0s:20, 2s:70)\n  mix 50 %\n"),
        ("reverb", "reverb", "  size 70\n  decay 60\n  mix 40 %\n"),
        ("reverb-big", "reverb", "  size 100\n  decay 95\n  mix 100 %\n"),
        ("reverb-legacy", "reverb", "  rounding legacy\n"),
        ("reverb-mix-curve", "reverb", "  size 70\n  decay 60\n  mix auto(1:10, 2:90)\n"),
        ("reverb-size-curve", "reverb", "  size auto(0s:20, 2s:95)\n  decay auto(0s:30, 2s:90)\n  mix 50 %\n"),
        ("distortion", "distortion", "  drive 18 dB\n"),
        ("distortion-hard", "distortion", "  drive 18 dB\n  type hard\n  tone 3000 Hz\n"),
        ("distortion-curve", "distortion", "  drive auto(1:3, 2:24)\n  tone auto(1:900, 2:9000)\n"),
        ("distortion-mix-curve", "distortion", "  drive 18 dB\n  mix auto(0s:10, 2s:90)\n"),
        ("filter", "filter", "  cutoff 900 Hz\n"),
        ("filter-high", "filter", "  type highpass\n  cutoff 900 Hz\n"),
        ("flanger", "flanger", string.Empty),
        ("flanger-curve", "flanger", "  depth auto(1:1, 2:3)\n  feedback auto(1:10, 2:80)\n"),
        ("flanger-mix-curve", "flanger", "  mix auto(1:30, 2:70)\n"),
        ("phaser", "phaser", string.Empty),
        ("phaser-mix-curve", "phaser", "  mix auto(1:30, 2:70)\n"),
        ("chorus", "chorus", "  mix 50 %\n"),
        ("chorus-curve", "chorus", "  depth auto(1:2, 2:12)\n"),
        ("chorus-mix-curve", "chorus", "  mix auto(1:20, 2:80)\n"),
        ("gate", "gate", "  threshold -20 dB\n"),
        ("gate-key", "gate", "  threshold -20 dB\n"),
        ("compressor", "compressor", "  threshold -24 dB\n  ratio 5\n"),
        ("compressor-key", "compressor", "  threshold -24 dB\n  ratio 5\n"),
        ("compressor-curve", "compressor", "  threshold auto(1:-30, 2:-10)\n  ratio auto(1:2, 2:8)\n  attack auto(1:2, 2:80)\n"),
        ("eq", "eq", "  low 4 dB\n  mid -2 dB\n  high 3 dB\n"),
        ("eq-curve", "eq", "  low auto(0s:-6, 2s:6)\n  mid -2 dB\n"),
        ("bitcrusher", "bitcrusher", "  bits 6\n  downsample 4\n  mix 75 %\n"),
        ("pitch", "pitch", "  semitones 3\n"),
        ("width", "width", "  width 150\n"),
    ];

    private static readonly (string Name, int Ample, bool Floats, bool Stereo)[] Forms =
    [
        ("1 mono", 1, false, false), ("1 stereo", 1, false, true), ("2 stereo", 2, true, true), ("4 mono", 4, true, false), ("4 stereo", 4, true, true),
        ("4 of 16-bit", 4, false, true),
    ];

    // recorded on the commit before the first change of MEM-3 with AMPLE_PIN_RECORD
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["bitcrusher"] =
            "1 mono 9A6D2073BF429679, 1 stereo A7E357E7BC446AD7, 2 stereo 08F1F75F7A4FB740, "
            + "4 mono FE6D70DEF4171D2A, 4 stereo F664A94933A75CE7, 4 of 16-bit 9FFF97E5238801C0",
        ["chorus"] =
            "1 mono B458BB2894B63A95, 1 stereo 5112332E3852FDAC, 2 stereo 12C8D84DDF16DA09, "
            + "4 mono DD17C1C7CD08C054, 4 stereo 4E7FCFFC905F53BB, 4 of 16-bit BC22FB4ACB2E3C5E",
        ["chorus-curve"] =
            "1 mono 81671550F7536D90, 1 stereo E53BD6D25E4E5E60, 2 stereo 4F9A354D51F3DDE0, "
            + "4 mono 8C3899C013F88D49, 4 stereo F4053A01BC535F8D, 4 of 16-bit 7DC0527E22077FC0",
        ["chorus-mix-curve"] =
            "1 mono B4A518E909273DEA, 1 stereo 9432354498AAD6BE, 2 stereo 0544FA58B4E877F6, "
            + "4 mono 49DEAC0597233E0A, 4 stereo 650144F8BED6F7D6, 4 of 16-bit 46CCCF54BBA97493",
        ["compressor"] =
            "1 mono 3151DBA120E898CA, 1 stereo AF18147418BBFB47, 2 stereo 59B876E22D9B539D, "
            + "4 mono E5B05047CC4F9CCC, 4 stereo 70FF03C256AAF623, 4 of 16-bit E70CEF98EE17ACE0",
        ["compressor-curve"] =
            "1 mono 93FA38683D38E028, 1 stereo 91622A7B4A01238C, 2 stereo 8D4783A7720F8F5A, "
            + "4 mono A58DB7F2F9216C7D, 4 stereo 17ECD23D06E85805, 4 of 16-bit 839A7259EB004C6D",
        ["compressor-key"] =
            "1 mono 3830DD312D6D25C8, 1 stereo 8629C604907A1213, 2 stereo FC6C680519AE8802, "
            + "4 mono 0D5D002F220527DA, 4 stereo 64DAEDA19A1C4E79, 4 of 16-bit 92EC1BE045B76AB5",
        ["delay"] =
            "1 mono 25C4C3D3B573CBD0, 1 stereo 392A1EEB9916CB2F, 2 stereo D8172A5CFFF157E4, "
            + "4 mono ACD2AEAF12549241, 4 stereo CB8D58C91D039FEC, 4 of 16-bit E2F51F276FDAB467",
        ["delay-curves"] =
            "1 mono 3477F7314067581C, 1 stereo C2EE647F5BF2F7B9, 2 stereo 9F5FB1AF52466E06, "
            + "4 mono FD00AEFF3F4FB35A, 4 stereo CA1CDF2FD3FD1AE8, 4 of 16-bit 3B96E1F102D8168C",
        ["delay-long"] =
            "1 mono 05EBE67FB7F99F6A, 1 stereo B74FD55E782CD424, 2 stereo 71D7CB1A80AD0DC9, "
            + "4 mono 326FDEB41B30BD14, 4 stereo B4CC51B88341373F, 4 of 16-bit 3D569291FEDA7D06",
        ["delay-mix-curve"] =
            "1 mono B6B07FE3D26AB3FA, 1 stereo 0A213C878A510597, 2 stereo 36F2E140B8B67FFA, "
            + "4 mono EC197F340D97ED60, 4 stereo 151BF59BB50448B8, 4 of 16-bit EAD4855F1F2F4626",
        ["delay-short"] =
            "1 mono 6CFDF137251530B7, 1 stereo FDAE489B9607C64F, 2 stereo 065C0ACD6AEDFAD5, "
            + "4 mono AAC121CF8668D16E, 4 stereo 959DF010C5AF0D00, 4 of 16-bit D8A4710DCBE73C01",
        ["distortion"] =
            "1 mono 8B21C27A0194C0BA, 1 stereo 9CC14A0E1A4FDE91, 2 stereo A3F83C1FA81050B3, "
            + "4 mono 06BE59848F20FE59, 4 stereo E41E7CC8CDA508FB, 4 of 16-bit 1CBEFC2FADA2362E",
        ["distortion-curve"] =
            "1 mono E2AC1152AADC74B8, 1 stereo 64EFBCD7F425AEC8, 2 stereo 4D1006FA712948A3, "
            + "4 mono E65B09E2BC20262D, 4 stereo 1DD2F28A7CDB2E2D, 4 of 16-bit 0B6CF9ED11C97F80",
        ["distortion-hard"] =
            "1 mono 4113F1738948EB9A, 1 stereo 3B6122F3E83B0888, 2 stereo 5C0F6EAFE7AC9A51, "
            + "4 mono 06AC57688040B43B, 4 stereo 1F56B0A51434413D, 4 of 16-bit 35BCB5D38F246BFA",
        ["distortion-mix-curve"] =
            "1 mono 98A6E7D72CCB3678, 1 stereo B0779D92C446664F, 2 stereo 080F2D646A4BA46C, "
            + "4 mono 52FD4096EB99003E, 4 stereo 265C60D5B113632C, 4 of 16-bit 8B9D7A843384327E",
        ["eq"] =
            "1 mono 2D6F6F05A601D571, 1 stereo E22780BAF0269E07, 2 stereo 8AEE7F55502FCB9A, "
            + "4 mono 1CF6B2707ED736AB, 4 stereo 27E64E75D3617F68, 4 of 16-bit 93BEF5B5DF262A7F",
        ["eq-curve"] =
            "1 mono ADBE86CC4D3BFBE1, 1 stereo 22AF15C159D695E6, 2 stereo D1F459CAF07FFB48, "
            + "4 mono AB93FAEC6BE5920E, 4 stereo 99F69EE5C182C21A, 4 of 16-bit ACE2939801926228",
        ["filter"] =
            "1 mono B4CEFF1292F0CC3F, 1 stereo 1527D19565F9027F, 2 stereo BAA13423FA543FC1, "
            + "4 mono FFED7FF8F15F197A, 4 stereo B41D3F8CC732BB06, 4 of 16-bit A20D405894E92C9D",
        ["filter-high"] =
            "1 mono 8A21BE8FA406712B, 1 stereo E8796C8FA05CF7E1, 2 stereo 46C631CB07C61FA7, "
            + "4 mono A7CAEC70B0E94C21, 4 stereo 8462353EFD956F7A, 4 of 16-bit 2EAB0BB0189313B9",
        ["flanger"] =
            "1 mono 95C31C5C9F6F9D44, 1 stereo D6ED02EF40BE2291, 2 stereo 55E956987D3BBDB5, "
            + "4 mono 030ADC098D109CEA, 4 stereo CFD1EB387104E2F8, 4 of 16-bit 198F637FCBE21F57",
        ["flanger-curve"] =
            "1 mono 200F08BF64B1FB37, 1 stereo 19D240A4426127B4, 2 stereo DC4FE50DF7B2C0BF, "
            + "4 mono 3F30428BC9F07D2A, 4 stereo D6A2BB227F7CDD9E, 4 of 16-bit 551CD5DEC178EA52",
        ["flanger-mix-curve"] =
            "1 mono 97CEF372F013F885, 1 stereo 334458840A60E7BF, 2 stereo D0AFE919C853914A, "
            + "4 mono 63BAF9CDC1304131, 4 stereo 18E6E107F401E3A9, 4 of 16-bit F5054EEB2A0F2449",
        ["gate"] =
            "1 mono C7756813EB5595F5, 1 stereo 89C7C792C025B2AA, 2 stereo D9A5E3DA5504E91A, "
            + "4 mono A37E15E6CC8B2629, 4 stereo ED7F9387FED1C4E4, 4 of 16-bit E7C421E3866ABFC4",
        ["gate-key"] =
            "1 mono 5415E74FE7D2AD31, 1 stereo AE08CBC431DD3200, 2 stereo 8603B45C2BD0122D, "
            + "4 mono 601895C8440B79AE, 4 stereo 81612CC9438C9847, 4 of 16-bit 33CA19BA4BA7C5B5",
        ["limiter"] =
            "1 mono BC7A0B316FF84DEB, 1 stereo E00DFC76354D8DFE, 2 stereo CA3E86699EE5FEFC, "
            + "4 mono FF3E3925477A57E6, 4 stereo F7DE3F9A8EE51563, 4 of 16-bit 1AECC3E5F8E6B4B5",
        ["limiter-curve"] =
            "1 mono 157752526AC2447B, 1 stereo A6C3E0B7AB8636D7, 2 stereo EA33AF76BF239C9A, "
            + "4 mono D08FA1559547A8E0, 4 stereo A93961DD91E638CF, 4 of 16-bit E539CB01317E1811",
        ["limiter-key"] =
            "1 mono 5D690F23CEF822C6, 1 stereo 85FDDDDE6A346ECD, 2 stereo 91C1CDA279B8C5AA, "
            + "4 mono 0446C8088B87138D, 4 stereo D18723082B479D1D, 4 of 16-bit 758B0C1B99FBA1AA",
        ["limiter-long"] =
            "1 mono B504E2C25E71134A, 1 stereo 597889E205D9F3C0, 2 stereo 4BCFD4E2F5545A59, "
            + "4 mono 8F30F3515FB22B55, 4 stereo 807435CBF0987DDD, 4 of 16-bit 880537E2ADE9C598",
        ["master"] =
            "1 mono C0F003C17C2B0561, 1 stereo 457ECF788F0866CA, 2 stereo 5ABC072063A68545, "
            + "4 mono E810154035106634, 4 stereo 1E73A5F5AF64AE1F, 4 of 16-bit DE9810841E5AF527",
        ["master-slice"] =
            "1 mono 4F6930DA00BD2B21, 1 stereo 937BC4E9137FB680, 2 stereo 67F8B4E59F4FD7EE, "
            + "4 mono D218191B62570F3D, 4 stereo 4432BC5ADBB4E8C8, 4 of 16-bit 07424BA60C314F31",
        ["normalize"] =
            "1 mono E466F9962A79619C, 1 stereo F1011AF0F73A5B18, 2 stereo D2FC34E964F5992D, "
            + "4 mono 656B5869AEDC9F44, 4 stereo CDBAFC8A8A06EA45, 4 of 16-bit 1BA168E872D4D1AF",
        ["phaser"] =
            "1 mono 46FF4D10EF71E9B7, 1 stereo 4034F4E6EF920AF0, 2 stereo 4D62D1C0CF33E337, "
            + "4 mono 520D384E73B0978D, 4 stereo 54C9A4C80898538C, 4 of 16-bit EF1FB640D0D04CD5",
        ["phaser-mix-curve"] =
            "1 mono 8444528EA60EF9EB, 1 stereo 3CA24DA7A85A75F7, 2 stereo 49158A2E07E4F6E4, "
            + "4 mono 753767011BCC33A5, 4 stereo FA0F7625C151B4E7, 4 of 16-bit 822E1066ABBCEE70",
        ["pitch"] =
            "1 mono E27CD161DD4A0FD9, 1 stereo FF00A55A06E6C8A5, 2 stereo DCB8366068A6BE92, "
            + "4 mono 83946FAE619E436D, 4 stereo DEF42D749394F8B3, 4 of 16-bit AA8FF08AA5ED01AC",
        ["reverb"] =
            "1 mono AA91FEFEB47E49F0, 1 stereo DA85437E4A6D5FF2, 2 stereo 2A9B3E299E616CD9, "
            + "4 mono A473C01BD1D18B73, 4 stereo 71570D4F337FBC1C, 4 of 16-bit D2BFA61CE81B1ECB",
        ["reverb-big"] =
            "1 mono 02D458934030C8E3, 1 stereo A0A4BFCF6AE01358, 2 stereo 44B69E87C5186768, "
            + "4 mono CD71B669CD0E5AE0, 4 stereo EA2F9CA86E439B42, 4 of 16-bit DEBEE4984087D97D",
        ["reverb-legacy"] =
            "1 mono 470E1B973D548A43, 1 stereo 23D434048CB6B00A, 2 stereo 42C9234774942CA3, "
            + "4 mono C525FC35A9C4C24A, 4 stereo 29F834DDE64EED26, 4 of 16-bit 4DECCBB78FEFA770",
        ["reverb-mix-curve"] =
            "1 mono 9D2760DEFC6374B0, 1 stereo A8C9CA70199F96C1, 2 stereo E0C715C71984DE7F, "
            + "4 mono A0A1794156703745, 4 stereo 6C6BB9C94068EC65, 4 of 16-bit 7B9B23B997175F3C",
        ["reverb-size-curve"] =
            "1 mono 92F753A4AE5F712F, 1 stereo AA189F5635518343, 2 stereo CA1164DDB6B8DBF0, "
            + "4 mono B5F3FE9B7EDE2B6F, 4 stereo FEFBAD037E099FAA, 4 of 16-bit BE966D5CEA8FC11A",
        ["reverse"] =
            "1 mono F73836994D016220, 1 stereo 463575D50F0D411F, 2 stereo 848904B6C3A0C02A, "
            + "4 mono A04AA9C29DEEF67D, 4 stereo 4DEAD9743DD2CBEE, 4 of 16-bit 66CA278FDF157D34",
        ["width"] =
            "1 mono 9879DEF485A6BE46, 1 stereo B6F1A7BA136BF30C, 2 stereo D4D0D108CCFF7B22, "
            + "4 mono F38D22440CC52E65, 4 stereo 3134127535F9612A, 4 of 16-bit 0B56C23DC90585C0",
    };

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach ((string name, _, _) in Cases) data.Add(name);
        return data;
    }

    // loud, quiet, silent and (in a float take) over full scale, in turns; the same numbers on every machine: no sine, a triangle and a fixed noise
    private static float[] Sound(int length, int seed, float loudest)
    {
        uint state = (uint)(seed * 7919) + 1;
        float[] x = new float[length];
        for (int i = 0; i < length; i++)
        {
            state = (state * 1664525) + 1013904223;
            float noise = ((state >> 8) / 8388608f) - 1;
            int period = 97 + (seed * 13) + (i / 20000), phase = i % period;
            float wave = (4f * Math.Abs(phase - (period / 2)) / period) - 1;
            float level = (i / 9000 % 7) switch { 0 => 0.9f, 1 => 0.2f, 2 => 0f, 3 => 0.003f, 4 => loudest, 5 => 0.5f, _ => 0.05f };
            x[i] = level * ((0.7f * wave) + (0.3f * noise));
        }

        return x;
    }

    private static byte[] Take(int length, int seed, bool stereo, bool floats)
    {
        float[] l = Sound(length, seed, floats ? 1.8f : 1f), r = Sound(length, seed + 5, floats ? 1.6f : 1f);
        if (floats) return FloatTake.Encode(l, stereo ? r : null, Rate);
        static short[] Whole(float[] x) => [.. x.Select(v => (short)Math.Clamp(Math.Round(v * 32768.0), short.MinValue, short.MaxValue))];
        return stereo ? StereoWav.Encode(new StereoBuffer(Whole(l), Whole(r)), Rate) : Wav.Encode(Whole(l), Rate);
    }

    private static async Task<string> HashAsync(string name, string type, string body, (string Name, int Ample, bool Floats, bool Stereo) form)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        IBlockRenderer renderer = BuiltInRenderers.All.Single(r => r.BlockType == type);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach ((int bars, int perBar) in new[] { (1, 1), (1, 7), (1, 219), (2, 32767), (3, 40001) })
        {
            Dictionary<string, byte[]> inputs = FloatEveryEffectTests.Inputs(
                spec, Take(bars * perBar, 1, form.Stereo, form.Floats), Take(bars * perBar, 2, !form.Stereo, form.Floats));
            if (!name.EndsWith("-key", StringComparison.Ordinal)) inputs.Remove("key");
            RenderRequest request = new(block, spec, Rate, perBar, 1, bars, new HashSet<int>(Enumerable.Range(1, bars)), inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
            {
                AmpleVersion = form.Ample,
                FloatTakes = form.Ample > 1,
                FloatAll = form.Ample > 2,
            };
            foreach (RenderOutput output in await renderer.RenderAsync(request, CancellationToken.None))
            {
                hash.AppendData(System.Text.Encoding.UTF8.GetBytes(output.Role + ":" + output.Data.Length + ":"));
                hash.AppendData(output.Data);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..16];
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Speed", "Slow")]
    public async Task An_effect_gives_the_bytes_it_gave_before_its_whole_song_copies_went(string name)
    {
        (_, string type, string body) = Cases.Single(c => c.Name == name);
        List<string> hashes = [];
        foreach (var form in Forms) hashes.Add(form.Name + " " + await HashAsync(name, type, body, form));
        string got = string.Join(", ", hashes);
        if (Environment.GetEnvironmentVariable("AMPLE_PIN_RECORD") is { Length: > 0 } record)
        {
            lock (Cases) File.AppendAllText(record, $"        [\"{name}\"] = \"{got}\",\n");
            return;
        }

        Assert.True(Pinned.ContainsKey(name), name + " is not pinned: " + got);
        Assert.Equal(Pinned[name], got);
    }
}
