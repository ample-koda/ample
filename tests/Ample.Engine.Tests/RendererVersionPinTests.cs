using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// A take is found by its plan id, and the plan id holds the renderer's id and version but no hash of its code. A renderer whose output
/// changes without a new version therefore plays its old takes. This test pins, per effect renderer and probe, the version and a hash of
/// the output on a fixed signal; an output that changes under the same version fails and names the renderer.
/// Update the pins after raising a version: set AMPLE_UPDATE_RENDERER_PINS=1 and run this test once.
/// </summary>
[Trait("Category", "Engine")]
public sealed class RendererVersionPinTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;

    // extra probes per block type: the default block is always probed, these reach the other laws
    private static readonly Dictionary<string, (string Name, string Lines, bool Keyed)[]> Extra = new(StringComparer.Ordinal)
    {
        ["compressor"] =
        [
            ("nectar", "  threshold -20 dB\n  mode nectar\n", false),
            ("reduction-db", "  threshold -20 dB\n  reduction db\n", false),
            ("knee", "  threshold -20 dB\n  knee 6 dB\n", false),
            ("keyed", "  threshold -20 dB\n", true),
        ],
        ["eq"] = [("bands", "  low 6 dB\n  mid -4 dB\n  high 3 dB\n", false)],
        ["peq"] = [("bands", "  band2_gain 6 dB\n  band3_gain -6 dB\n", false)],
        ["limiter"] = [("ceiling", "  ceiling -12 dB\n", false)],
        ["deesser"] = [("low", "  frequency 300 Hz\n  threshold -40 dB\n", false)],
        ["pitch"] = [("up", "  semitones 3\n", false)],
        ["stretch"] = [("faster", "  speed 120\n", false)],
        ["pan"] = [("right", "  pan 40\n", false)],
        ["width"] = [("wide", "  width 160\n", false)],
        ["shift"] = [("beat", "  beats 1\n", false)],
    };

    // lines every probe of a block type needs (a file of the probe project)
    private static readonly Dictionary<string, string> Base = new(StringComparer.Ordinal)
    {
        ["convolution"] = "  file \"probe.wav\"\n",
        ["ambience"] = "  file \"probe.wav\"\n",
    };

    // effect renderers that cannot be probed on a plain signal, with the reason
    private static readonly Dictionary<string, string> NotProbed = new(StringComparer.Ordinal);

    private static short[] Signal(double hz, double swell, int phase) =>
        [.. Enumerable.Range(0, 2 * Bar).Select(i => (short)Math.Round(14000 * Math.Abs(Math.Sin(Math.PI * (i + phase) / (Rate * swell))) * Math.Sin(2 * Math.PI * hz * (i + phase) / Rate)))];

    // a project folder with one recording: a decaying noise burst made by a fixed formula (an impulse for convolution, a sound for ambience)
    private static readonly Lazy<string> ProbeProject = new(() =>
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-renderer-pins");
        Directory.CreateDirectory(root);
        uint state = 12345;
        short[] burst = new short[Rate / 4];
        for (int i = 0; i < burst.Length; i++)
        {
            state = (state * 1664525) + 1013904223;
            burst[i] = (short)(((int)(state >> 17) - 16384) >> (i * 8 / burst.Length));
        }

        File.WriteAllBytes(Path.Combine(root, "probe.wav"), Wav.Encode(burst, Rate));
        return root;
    });

    private static string PinFile([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "renderer-pins.tsv");

    private static IEnumerable<IBlockRenderer> Effects() => AudioEffects.All.Concat(ExtraEffects.All);

    private static async Task<string> HashAsync(IBlockRenderer renderer, string lines, bool keyed, bool stereo)
    {
        string body = Base.GetValueOrDefault(renderer.BlockType, string.Empty) + lines;
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\n" + renderer.BlockType + " c {\n" + body + "}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "c");
        short[] left = Signal(220, 0.25, 0);
        byte[] input = stereo ? StereoWav.Encode(new StereoBuffer(left, Signal(330, 0.3, 4000)), Rate) : Wav.Encode(left, Rate);
        Dictionary<string, byte[]> inputs = new() { ["in"] = input };
        if (keyed) inputs["key"] = Wav.Encode(Signal(90, 0.4, 0), Rate);
        if (renderer.BlockType == "talkbox") inputs["modulator"] = Wav.Encode(Signal(140, 0.15, 0), Rate);
        if (renderer.BlockType == "vocoder")
        {
            inputs["modulator"] = Wav.Encode(Signal(140, 0.15, 0), Rate);
            inputs["carrier"] = input;
        }

        RenderRequest request = new(block, EngineRig.Spec.Templates[renderer.BlockType], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 7, ProbeProject.Value);
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (RenderOutput output in outputs.OrderBy(o => o.Role, StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(output.Role));
            hash.AppendData(output.Data);
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..20].ToLowerInvariant();
    }

    private static async Task<List<(string Type, string Probe, string Version, string Hash)>> MeasureAsync()
    {
        List<(string, string, string, string)> rows = [];
        foreach (IBlockRenderer renderer in Effects().Where(r => !NotProbed.ContainsKey(r.BlockType)))
        {
            List<(string Name, string Lines, bool Keyed)> probes = [("default", string.Empty, false), .. Extra.GetValueOrDefault(renderer.BlockType) ?? []];
            foreach ((string name, string lines, bool keyed) in probes)
            {
                foreach (bool stereo in new[] { false, true })
                {
                    string hash;
                    try
                    {
                        hash = await HashAsync(renderer, lines, keyed, stereo);
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        throw new InvalidOperationException($"{renderer.BlockType} ({name}) cannot be probed: {e.Message} Give it a probe that works, or add it to NotProbed with the reason.", e);
                    }

                    rows.Add((renderer.BlockType, name + (stereo ? "/stereo" : "/mono"), renderer.Version, hash));
                }
            }
        }

        return rows;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_effect_whose_output_changed_has_a_new_version()
    {
        List<(string Type, string Probe, string Version, string Hash)> now = await MeasureAsync();
        string table = string.Join('\n', now.Select(r => $"{r.Type}\t{r.Probe}\t{r.Version}\t{r.Hash}")) + "\n";
        if (Environment.GetEnvironmentVariable("AMPLE_UPDATE_RENDERER_PINS") == "1")
        {
            // the platform the pins were made on (#2519): the arm64 workflow checks them against another processor
            File.WriteAllText(PinFile(), $"# made on {System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}\n" + table);
            return;
        }

        Dictionary<(string, string), (string Version, string Hash)> pinned = File.ReadAllLines(PinFile())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split('\t'))
            .ToDictionary(p => (p[0], p[1]), p => (p[2], p[3]));
        List<string> problems = [];
        foreach ((string type, string probe, string version, string hash) in now)
        {
            if (!pinned.TryGetValue((type, probe), out (string Version, string Hash) pin))
                problems.Add($"{type} ({probe}): no pin; set AMPLE_UPDATE_RENDERER_PINS=1 and run this test once");
            else if (pin.Version == version && pin.Hash != hash)
                problems.Add($"builtin.{type} ({probe}): the output changed under version {version}; raise its version, then update the pins");
            else if (pin.Version != version)
                problems.Add($"{type} ({probe}): version {pin.Version} -> {version}; update the pins (AMPLE_UPDATE_RENDERER_PINS=1)");
        }

        foreach ((string type, string probe) in pinned.Keys.Except(now.Select(r => (r.Type, r.Probe))))
            problems.Add($"{type} ({probe}): pinned but not probed any more; update the pins");
        Assert.True(problems.Count == 0, string.Join('\n', problems));
    }

    [Fact]
    public void Every_effect_renderer_is_probed_or_says_why_not()
    {
        string[] missing = [.. NotProbed.Keys.Except(Effects().Select(r => r.BlockType))];
        Assert.True(missing.Length == 0, "not an effect any more: " + string.Join(", ", missing));
    }

    // #2047 changed the law of `mode nectar` under compressor version 8: a take made then has the plan of version 8 and must not be found again
    [Fact]
    public async Task A_nectar_compressor_take_of_version_8_is_not_reused()
    {
        const string Song = "composition \"demo\" { ample 1  tempo 120  master-seed 7 }\nmidi-clip chords at 1 for 1 {\n  chords Am\n}\n"
            + "bass bass at 1 for 1 {\n  from chords.notes -> notes\n}\ncompressor squash {\n  from bass.audio -> in\n  threshold -20 dB\n  mode nectar\n}\n";
        using EngineRig r = await EngineRig.CreateAsync();
        BuildReport report = await r.Engine.BuildAsync(EngineRig.Parse(Song), new BuildOptions());
        string take = report.Blocks.Single(b => b.Block == "squash").TakeId ?? throw new InvalidOperationException("no take for squash");
        StoredPlan stored = r.Bank.GetPlan(r.Bank.GetTake(take).PlanId);
        string version = stored.Plan.PluginVersion.Split('/')[0];
        PlanRecord old = stored.Plan with { PluginVersion = "8" + stored.Plan.PluginVersion[version.Length..] };
        Assert.True(int.Parse(version, CultureInfo.InvariantCulture) > 8, $"compressor version {version}");
        Assert.NotEqual(PlanCanonical.PlanId(old), stored.PlanId);
    }
}
