using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The float paths of the effects give the bytes they gave before their whole-song copies were taken out (plan D step 10): every case renders a block on a
/// float take, mono and stereo, and its outputs are pinned by a hash recorded with the code before the change (commit bad35238b). A case that changes here
/// changed the sound; a new case is recorded with <c>AMPLE_PIN_RECORD=&lt;file&gt;</c> on the commit before the change.
/// </summary>
public sealed class FloatPathPinTests
{
    private const int Rate = 44100, Frames = 3 * Rate;

    private static readonly (string Name, string Type, string Body)[] Cases =
    [
        ("stretch-curve", "stretch", "  speed auto(0s:100, 2s:150)\n"),
        ("pitch-curve", "pitch", "  semitones auto(0s:0, 2s:3)\n  method wsola\n"),
        ("pitch-repsycho", "pitch", "  semitones -5\n  method repsycho\n"),
        ("bitcrusher", "bitcrusher", "  bits 6\n  downsample 4\n  mix 75 %\n"),
        ("bitcrusher-curves", "bitcrusher", "  bits auto(1:4, 2:12)\n  downsample 4\n  mix auto(1:20, 2:90)\n"),
        ("eq", "eq", "  low 4 dB\n  mid -2 dB\n  high 3 dB\n  low_hz 250 Hz\n  high_hz 3000 Hz\n"),
        ("eq-curve", "eq", "  low auto(0s:-6, 2s:6)\n  mid -2 dB\n  high 3 dB\n"),
        ("width", "width", "  width 150\n"),
        ("width-curve", "width", "  width auto(0s:50, 2s:180)\n"),
        ("duck", "duck", "  depth 12 dB\n  release 160 ms\n  pattern x...x...x...x...\n"),
        ("pan", "pan", "  pan -18\n"),
        ("pan-curve", "pan", "  pan auto(0s:-50, 2s:50)\n"),
        ("scratch", "scratch", "  pattern x...b...f...r...\n  depth 120 ms\n  mix 65%\n"),
        ("send", "send", "  levels -6 -12\n"),
        ("fade", "fade", "  direction in\n  start 1 bar\n  length 1 bar\n  shape equal\n"),
        ("crossfade", "crossfade", "  start 1 bar\n  length 2 bars\n  shape equal\n"),
        ("filter-lfo", "filter", "  type lowpass\n  cutoff 800 Hz\n  lfo_rate 1/8\n  lfo_depth 3 oct\n  lfo_shape triangle\n"),
        ("filter-resonant", "filter", "  type lowpass\n  cutoff auto(0s:300, 2s:3000)\n  resonance 40\n"),
        ("compressor-key", "compressor", "  threshold -24 dB\n  ratio 5\n  attack 5 ms\n  release 100 ms\n"),
        ("compressor-sections", "compressor", "  threshold -18 dB\n  ratio 4\n  curve { type clean }\n"),
        ("delay-sections", "delay", "  time 10 ms\n  feedback 50 %\n  mix 100 %\n  echo { mode stereo  left 10 ms  right 25 ms  count 2 }\n"),
        ("deesser", "deesser", "  frequency 5000 Hz\n  threshold -30 dB\n  ratio 6\n"),
        ("deesser-curve", "deesser", "  frequency 5000 Hz\n  threshold auto(0s:-40, 2s:-20)\n  ratio 6\n"),
        ("deesser-mda", "deesser", "  model mda\n"),
        ("reverb", "reverb", "  mix 40 %\n"),
        ("distortion-mix-curve", "distortion", "  drive 18 dB\n  mix auto(0s:10, 2s:90)\n  curves ample-legacy-v0.3.0\n"),
        ("distortion-mix-follow", "distortion", "  drive 18 dB\n  mix auto(0s:10, 2s:90)\n"),
        ("distortion-model-ample-curve", "distortion", "  drive 18 dB\n  mix auto(0s:10, 2s:90)\n  curves ample-legacy-v0.3.0\n  saturation { model ample }\n"),
        ("distortion-model-ample-follow", "distortion", "  drive 18 dB\n  mix auto(0s:10, 2s:90)\n  saturation { model ample }\n"),
        ("reverb-mix-curve", "reverb", "  size 70\n  decay 60\n  mix auto(1:10, 2:90)\n"),
        ("reverb-size-curve", "reverb", "  size auto(0s:20, 2s:95)\n  decay auto(0s:30, 2s:90)\n  mix 50 %\n  curves ample-legacy-v0.3.0\n"),
        ("delay-curves", "delay", "  time auto(0s:80, 2s:300)\n  feedback auto(0s:20, 2s:70)\n  mix 50 %\n  curves ample-legacy-v0.3.0\n"),
        ("reverb-size-follow", "reverb", "  size auto(0s:20, 2s:95)\n  decay auto(0s:30, 2s:90)\n  mix 50 %\n"),
        ("delay-curves-follow", "delay", "  time auto(0s:80, 2s:300)\n  feedback auto(0s:20, 2s:70)\n  mix 50 %\n"),
        ("reverb-dry", "reverb", "  size 100\n  decay 95\n  mix 0 %\n"),
        ("delay-mix-curve", "delay", "  time 1/8\n  feedback 40 %\n  mix auto(1:10, 2:90)\n"),
        ("chorus-mix-curve", "chorus", "  mix auto(1:20, 2:80)\n"),
        ("flanger-mix-curve", "flanger", "  mix auto(1:30, 2:70)\n"),
        ("phaser-mix-curve", "phaser", "  mix auto(1:30, 2:70)\n"),
        ("chorus", "chorus", "  mix 50 %\n"),
        ("delay", "delay", "  time 1/8\n  feedback 40 %\n  mix 30 %\n"),
        ("autotune", "autotune", "  key \"A minor\"\n  method spectral\n  speed 20 ms\n  amount 100%\n"),
        ("chop", "chop", "  slices 0 0.7 1.4 2.1\n  pattern \"1 3 - 2 4*2 - 3 1\"\n  step 1\n"),
        ("granular", "granular", "  grain 120 ms\n  density 40 /s\n  scatter 60 %\n  pitch 2 st\n"),
        ("ringmod", "ringmod", "  preset robot\n"),
        ("peq", "peq", "  band1_type lowshelf\n  band1_hz 90 Hz\n  band1_gain -4 dB\n  band2_hz 400 Hz\n  band2_gain -6 dB\n  band2_q 2\n"),
        ("peq-curve", "peq", "  band1_hz auto(1:200, 2:800)\n  band1_gain 6 dB\n"),
        ("rewind", "rewind", "  events \"at 1.25bars scratch 300ms back 0.5s\"\n  sound spin\n  brake 200 ms\n"),
        ("vocoder", "vocoder", "  bands 24\n  sibilance 35 %\n"),
    ];

    // recorded on bad35238b (before the change) with AMPLE_PIN_RECORD; the reverb-* cases on 95fa4b1a4 and the *-mix-curve cases on 7be20de4c
    // (before the copies of the reverb and of the mix curve went, step 10 piece 2)
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["bitcrusher-curves/mono"] = "4D36772671D0A99A6A16CE8D float",
        ["bitcrusher-curves/stereo"] = "8CEB2C3A43770BE534FB5AB0 float",
        ["bitcrusher/mono"] = "29B8E4670EBFC2B8CB5FE120 float",
        ["bitcrusher/stereo"] = "852E7F441118C362349F0C6A float",
        ["chorus-mix-curve/mono"] = "F5FB67ECCB13701FB4B73B71 float",
        ["chorus-mix-curve/stereo"] = "A4C67F0AFD627373A06B892B float",
        ["chorus/mono"] = "D3833B51EA38DF1F8CADFC96 float",
        ["chorus/stereo"] = "9E08F67ED1C8EB7B1B46030F float",
        ["compressor-key/mono"] = "F31E3A5553851DF9DD915A19 float",
        ["compressor-key/stereo"] = "40293D2FF753E5F98664BA92 float",
        ["compressor-sections/mono"] = "3D1C65F7C901C2C0AB930183 float",
        ["compressor-sections/stereo"] = "C4795FCAFC159D9A217643BB float",
        ["crossfade/mono"] = "D6A889E5C3BFC684FAE8D6BC float",
        ["crossfade/stereo"] = "819AF1649BF855E06C859BE6 float",
        ["deesser-curve/mono"] = "E8D2E006AFEEF791DCD9A082 float",
        ["deesser-curve/stereo"] = "95BAFBCB8F48F72EA3BD0B70 float",
        ["deesser-mda/mono"] = "13E9A77AE53A7A698479BECB float",
        ["deesser-mda/stereo"] = "FE28D25ED37519C42E8B5152 float",
        ["deesser/mono"] = "FB5BE298D9CC8D7D808CEF9B float",
        ["deesser/stereo"] = "5851A3E7157F496C53969838 float",
        // recorded on 62576ff2e (origin/main of 2026-12-20, before the float path followed the room curves) without the curves line: the same bytes as a
        // delay with time 250 ms and feedback 35 % (the defaults), as reverb-size-curve is the reverb with size 50 and decay 60
        ["delay-curves/mono"] = "BC03A6951C95292D7873C960 float",
        ["delay-curves/stereo"] = "BDC815E87663DA336FCDC6A4 float",
        // recorded on the change that made the float path follow the room curves (ample 4): the new sound
        ["delay-curves-follow/mono"] = "A67BC90415CAFB00A815B1A6 float",
        ["delay-curves-follow/stereo"] = "268E30E88E729A717FEC6858 float",
        ["reverb-size-follow/mono"] = "C82CE050F2A91DB015A3E71B float",
        ["reverb-size-follow/stereo"] = "01D9FFEFA92269CA0B2091C9 float",
        ["delay-mix-curve/mono"] = "CD08FC36C5585C04B0C72902 float",
        ["delay-mix-curve/stereo"] = "95E7EAEC38F608CEDF7E0032 float",
        ["delay-sections/mono"] = "A551A2C737AE3FA425704A30 float",
        ["delay-sections/stereo"] = "12D37D7A78D4303ED7BCABC4 float",
        ["delay/mono"] = "EBF586FF88A722E803A4AA52 float",
        ["delay/stereo"] = "D5B173D64EDED09EF961EC90 float",
        ["autotune/mono"] = "297DF098A68E46AB0185593F float",
        ["autotune/stereo"] = "E3B53E8D8EFF39B1D3575D90 float",
        ["chop/mono"] = "B50974CEDABAFFBAAD2CFF42 float",
        ["chop/stereo"] = "34155528F0B3E107AA34C5C9 float",
        ["flanger-mix-curve/mono"] = "51E159657C10009E0EAFE975 float",
        ["flanger-mix-curve/stereo"] = "171097CD9F9F26FA4B510E8D float",
        ["granular/mono"] = "6EC2BA9F0B1D6D321EB16C41 float",
        ["granular/stereo"] = "0A1801528B1B81BB77D75A25 float",
        ["peq-curve/mono"] = "44659DF9E29BF15313F3F28A float",
        ["peq-curve/stereo"] = "C34362722B2B7071554F9C7D float",
        ["peq/mono"] = "AF0DC2A3221A904F0D72CDC7 float",
        ["peq/stereo"] = "015835D1BA1C735DFB9AA958 float",
        ["phaser-mix-curve/mono"] = "B3ED2B827CC15BA5AC1DF8FE float",
        ["phaser-mix-curve/stereo"] = "620F0CE76BEDFF54CA6DDBED float",
        ["rewind/mono"] = "24A8D607D0013D08DB3C0FD7 float",
        ["rewind/stereo"] = "9FD4E94F6F0A3484B90F8836 float",
        ["ringmod/mono"] = "E37B829026ABBC8C35BD0C11 float",
        ["ringmod/stereo"] = "98B92178B58DA82652D11BD2 float",
        ["vocoder/mono"] = "5870551F12576CEA76FD31D3 float",
        ["vocoder/stereo"] = "0BB8F9312F26F46884B9B2B8 float",
        ["duck/mono"] = "D1378A54DDDAB9057DA33402 float",
        ["duck/stereo"] = "40C68E67C44BAF3FCAE1C495 float",
        ["eq-curve/mono"] = "2EFDF967033229B8B826C88F float",
        ["eq-curve/stereo"] = "56B0544317F83568AB15873B float",
        ["eq/mono"] = "F6963FC5B80DADBBCCCA2ED9 float",
        ["eq/stereo"] = "24026F6D65BAAB5791133210 float",
        ["fade/mono"] = "6ABDBBAB0F4B386DAFA1BD1F float",
        ["fade/stereo"] = "52671474BDFD3E95ADC78103 float",
        ["filter-lfo/mono"] = "A8180D8809E16A0D29A92100 float",
        ["filter-lfo/stereo"] = "A073C51D57E19FB8B92B42A9 float",
        ["filter-resonant/mono"] = "5B156479F002F65FEC350E4A float",
        ["filter-resonant/stereo"] = "2A494ADBEEEF6FD0E07508B0 float",
        ["pan-curve/mono"] = "1A8BF25AE8A7B86FBC4D5BA1 float",
        ["pan-curve/stereo"] = "F1FCE51CAA2D6DD68AB89EF4 float",
        ["pan/mono"] = "4E717DEB238A48817681F676 float",
        ["pan/stereo"] = "362653578E15BE66D02259CD float",
        ["pitch-curve/mono"] = "29A0DBAD7EE6A25138E92489 float",
        ["pitch-curve/stereo"] = "A59D56AE2EA5270935BDF083 float",
        ["pitch-repsycho/mono"] = "EE8088A48B54E51764BBE49B float",
        ["pitch-repsycho/stereo"] = "2C97C8ED85662ACE08DDF3B3 float",
        ["reverb-dry/mono"] = "83E332DC1AB6E5DA9AE59426 float",
        ["reverb-dry/stereo"] = "E8B9B3985EF49307AB431922 float",
        // recorded on main 501b05d24 without the curves line: the same bytes as drive 18 dB with mix 100 % (the mix curve was not heard on a float take)
        ["distortion-mix-curve/mono"] = "805BE3736F3B4CFF327E5595 float",
        ["distortion-mix-curve/stereo"] = "D3974DF2334FF4CC9C62654E float",
        ["distortion-mix-follow/mono"] = "6C35FE0AA935900F60B18176 float",
        ["distortion-mix-follow/stereo"] = "D38620A1B8079C900800A063 float",
        // saturation { model ample } runs the plain options: the same bytes as the distortion without sections, with and without the word
        ["distortion-model-ample-curve/mono"] = "805BE3736F3B4CFF327E5595 float",
        ["distortion-model-ample-curve/stereo"] = "D3974DF2334FF4CC9C62654E float",
        ["distortion-model-ample-follow/mono"] = "6C35FE0AA935900F60B18176 float",
        ["distortion-model-ample-follow/stereo"] = "D38620A1B8079C900800A063 float",
        ["reverb-mix-curve/mono"] = "2F9E52C80C8F436B6888DB4B float",
        ["reverb-mix-curve/stereo"] = "4CAAF7DF67F18D257C04F732 float",
        ["reverb-size-curve/mono"] = "7972CC1AE83AAB97692DB9C8 float",
        ["reverb-size-curve/stereo"] = "38737A9410ADFFC8A67768DE float",
        ["reverb/mono"] = "CA08230C3C38D4942F65EF9C float",
        ["reverb/stereo"] = "C510FA1EB46E877223DEAB07 float",
        ["scratch/mono"] = "41D415118A361500CDEE11D0 float",
        ["scratch/stereo"] = "81F0D40C874E168B63D272B6 float",
        ["send/mono"] = "B6B138278FBC4E6BD1E665B8 float",
        ["send/stereo"] = "F2AEC2C1B37154A1D6F22226 float",
        ["stretch-curve/mono"] = "7D600EF4952211D75D98AD3D float",
        ["stretch-curve/stereo"] = "A8918AE2479E049F79279763 float",
        ["width-curve/mono"] = "74044D0E2918ED4E1D8642BD float",
        ["width-curve/stereo"] = "0732F33E5BA925BB70B474D9 float",
        ["width/mono"] = "74044D0E2918ED4E1D8642BD float",
        ["width/stereo"] = "376E0D77B5EFD4039E9126C5 float",
    };

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach ((string name, _, _) in Cases)
        {
            data.Add(name + "/stereo");
            data.Add(name + "/mono");
        }

        return data;
    }

    // a sine with a slow swell and a high tone (the de-esser has work), far from any 16-bit step, and a different one on the right
    private static float[] Input(double hz, double phase) => [.. Enumerable.Range(0, Frames).Select(i => Sample(hz, phase, i))];

    private static float Sample(double hz, double phase, int i)
    {
        double low = 0.4 * Math.Sin((2 * Math.PI * hz * i / Rate) + phase) * (0.5 + (0.5 * i / Frames)); // sample-math-ok: test input
        double high = 0.2 * Math.Sin((2 * Math.PI * 6300.7 * i / Rate) + phase); // sample-math-ok: test input
        return (float)(low + high + 3e-6);
    }

    private static async Task<string> HashAsync(string name, string type, string body, bool stereo)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\n" + type + " b {\n" + body + "}\n\nmaster out {\n  from b.audio -> audio\n}\n";
        BlockNode block;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "b");
        TemplateSpec spec = EngineRig.Spec.Templates[type];
        byte[] main = FloatTake.Encode(Input(220.3, 0), stereo ? Input(220.3, 1) : null, Rate);
        byte[] key = FloatTake.Encode(Input(331.7, 2), stereo ? Input(331.7, 3) : null, Rate);
        RenderRequest request = new(block, spec, Rate, Frames, 1, 1, new HashSet<int> { 1 }, FloatEveryEffectTests.Inputs(spec, main, key), 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = 4,
            FloatTakes = true,
            FloatAll = true,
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

            return Convert.ToHexString(hash.GetHashAndReset())[..24] + (FloatTake.Is(outputs[0].Data) ? " float" : " 16-bit");
        }
        catch (AmpleException e)
        {
            return "error " + e.DiagnosticCode;
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Speed", "Slow")]
    public async Task A_float_path_gives_the_bytes_it_gave_before_its_copies_were_taken_out(string id)
    {
        string name = id[..id.IndexOf('/', StringComparison.Ordinal)];
        (_, string type, string body) = Cases.Single(c => c.Name == name);
        string got = await HashAsync(name, type, body, id.EndsWith("/stereo", StringComparison.Ordinal));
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
