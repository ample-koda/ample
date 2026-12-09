using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The 1.x compressor and chorus (a block without sections) must render the same bytes after the 2.0 work (plan instrument-depth M13).</summary>
public sealed class EffectsOnePinTests
{
    private const int Rate = 8000;
    private const int Frames = 2 * Rate;

    // integers only: a saw of 100 Hz with a swell, plus noise from a fixed linear congruential generator
    private static (short[] Left, short[] Right) Signal(int seed)
    {
        short[] left = new short[Frames], right = new short[Frames];
        uint state = (uint)seed;
        for (int i = 0; i < Frames; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            int noise = (int)(state >> 20) - 2048;
            int saw = ((i % 80) * 400) - 16000;
            int swell = 1 + ((i / 2000) % 4);
            left[i] = (short)Math.Clamp((saw * swell / 3) + noise, short.MinValue, short.MaxValue);
            right[i] = (short)Math.Clamp((-saw * swell / 4) + (noise / 2), short.MinValue, short.MaxValue);
        }

        return (left, right);
    }

    private static async Task<string> Hash(string type, string body, bool key)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " d {\n" + body + "}\n\nmaster out {\n  from d.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "d");
        (short[] l, short[] r) = Signal(5);
        Dictionary<string, byte[]> inputs = new() { ["in"] = StereoWav.Encode(new StereoBuffer(l, r), Rate) };
        if (key)
        {
            (short[] kl, short[] kr) = Signal(11);
            inputs["key"] = StereoWav.Encode(new StereoBuffer(kr, kl), Rate);
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Frames, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        byte[] audio = (await BuiltInRenderers.All.First(x => x.BlockType == type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data;
        return Convert.ToHexString(SHA256.HashData(audio));
    }

    public static TheoryData<string, string, bool, string> Cases => new()
    {
                { "compressor", "  threshold -30 dB\n  ratio 4\n  attack 5 ms\n  release 80 ms\n  makeup 3 dB\n", false, "FC4ED2148879AD957C25FB0B80E4087EC21B667412909955D15132B67A970FE9" },
        { "compressor", "  threshold -24 dB\n  ratio 8\n  attack 2 ms\n  release 200 ms\n  keyFilter 300 Hz\n", true, "BAC9E9B56674DAAB53F361AAF327BF6C0215FC6AC7378A30F1110C5A393FA0B6" },
        { "compressor", "  threshold -20 dB\n  ratio 3\n  envelope legacy\n", false, "089F2237CF2944C47E3A8BE5ED3C5367EE8565C0A51DC848C69E97C098DC89EF" },
        { "chorus", "  depth 5 ms\n  period 1500 ms\n  mix 50 %\n", false, "C70506C37A17368D10694C701BF62E58FB0768B8239785717470993295E2AC42" },
        { "chorus", "  depth 12 ms\n  period 400 ms\n  mix 80 %\n", false, "6807FED3A5F3E1741DDCA14CE859E4AB8AFBF2E95844C16DD9B73A0D4B1CF743" },
        { "eq", "  low 6 dB\n  mid -4 dB\n  high 3 dB\n  low_hz 200 Hz\n  high_hz 2500 Hz\n", false, "E9EBEA6211C62B23DD342E550AE6B8C0EE31612F9ECF4307F5592708F154871B" },
        { "eq", "  low -5 dB\n  mid 3 dB\n  high -2 dB\n  rounding legacy\n", false, "C7CB48C2952FF407240CAE65CDB31D7E448F0D6840FF78EFC9144E65FE23986C" },
        { "peq", "  band1_type lowcut\n  band1_hz 90 Hz\n  band2_gain 5 dB\n  band2_q 2\n  band3_type notch\n  band3_hz 1000 Hz\n"
            + "  band4_type highshelf\n  band4_gain -6 dB\n  band5_gain 4 dB\n  band6_type highcut\n  band6_hz 9000 Hz\n", false, "2AB6263E248718316D7BA03F32F332B0805754752C1300372EFCB9F6B1698A77" },
        { "peq", "  band2_gain auto(1:-6, 2:6)\n  band3_hz auto(1:300, 2:3000)\n"
            + "  band3_gain 3 dB\n  band4_gain 3 dB\n  band4_enabled off\n  band5_gain -4 dB\n", false, "20C8F246A262C7A98F587A13105EA2B64482D81B903E6078149D9742FD177E20" },
        { "limiter", "  ceiling -12 dB\n  release 100 ms\n  lookahead 5 ms\n", false, "942AD06BFE8D1C36B13B38FB2D56E71DF47155A33A4424FDED993A150117BC8A" },
        { "limiter", "  ceiling -6 dB\n  release 30 ms\n  lookahead 2 ms\n  channels mono\n", false, "4C7BDFDCEDDEA2FECCE4C75BD75889028A6C1204A3D4BC09CCF14CBBEA5970EB" },
        { "gate", "  threshold -12 dB\n  attack 2 ms\n  hold 10 ms\n  release 30 ms\n", false, "632BBFB7C89663711AB4B240F41BABEDEF5D5ED1EF5F19B29F941D8887E9F104" },
        { "gate", "  threshold -20 dB\n  hold 0 ms\n  release 5 ms\n  channels mono\n  envelope legacy\n", false, "5730293F5165F5B5ACC8662B4B4256DA6065657B8CF0613DC89216D1E502C943" },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_block_without_sections_renders_the_same_bytes(string type, string body, bool key, string expected)
    {
        string hash = await Hash(type, body, key);
        Assert.True(expected == hash, $"{type} {body.Replace("\n", "|", StringComparison.Ordinal)} -> {hash}");
    }
}
