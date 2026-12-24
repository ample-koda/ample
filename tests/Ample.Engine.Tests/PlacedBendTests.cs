using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Where <c>placements restart</c> (<see cref="ClipPlaces"/>) and the one glide of a bent note over a bar line (<see cref="TiedBends"/>) meet: the notes a midi-clip gives to its
/// instrument, and the bend that <see cref="PitchBend"/> makes of them. A piece keeps the part of the glide that it has in the pattern, so a glide stops where its placement ends
/// and begins again in the next. The cases are spec-tests/nectar/placed-bends.json, which web/lib/test/placed-bends.test.mjs reads too.
/// </summary>
public sealed class PlacedBendTests
{
    private const int Beat = 1000;   // samples in a beat

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach (JsonNode? one in Cases()) data.Add(one!["name"]!.GetValue<string>());
        return data;
    }

    private static JsonArray Cases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "placed-bends.json")))!["cases"]!.AsArray();

    private static string Song(int version, JsonNode one, string line = "")
    {
        string header = "at " + string.Join(", ", one["parts"]!.AsArray().Select(p => string.Create(CultureInfo.InvariantCulture, $"{p![0]!.GetValue<int>()} for {p[1]!.GetValue<int>()}")));
        string placements = one["placements"] is JsonValue word ? "  placements " + word.GetValue<string>() + "\n" : string.Empty;
        string bend = one["bend"] is JsonValue curve ? $"  bend \"{curve.GetValue<string>()}\"\n" : string.Empty;
        return $"composition \"p\" {{ ample {version}{(version >= 3 ? "  takes 16" : string.Empty)}  tempo 120  master-seed 1 }}\n\n"
            + $"midi-clip clip {header} {{\n{line}{placements}{bend}  notes \"{one["notes"]!.GetValue<string>()}\"\n}}\n";
    }

    // the notes of the clip as its renderer writes them for the whole song
    private static async Task<byte[]> Notes(string song)
    {
        BlockNode block = AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "clip");
        int bars = block.Parts.Max(p => p.At + p.Length) - 1;
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, 1, bars,
            block.Parts.SelectMany(p => Enumerable.Range(p.At, p.Length)).ToHashSet(), new Dictionary<string, byte[]>(), 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "notes").Data;
    }

    private static double CentsAt(double[]? curve, double beat) => curve is null ? 0 : curve[(int)(beat * Beat)] * 100;

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_bend_of_a_placed_clip_is_what_the_case_says_in_both_readings(string name)
    {
        JsonNode one = Cases().First(c => c!["name"]!.GetValue<string>() == name)!;
        foreach ((string reading, string song) in new[]
        {
            ("joined", Song(4, one)), ("legacy", Song(3, one)), ("legacy", Song(4, one, "  bends ample-legacy-v0.3.1\n")),
        })
        {
            double[]? curve = PitchBend.Curve(await Notes(song), 1, 4 * Beat, 48000, 24 * Beat);
            foreach (JsonNode? place in one[reading]!.AsArray())
            {
                double beat = place![0]!.GetValue<double>(), cents = place[1]!.GetValue<double>();
                Assert.True(Math.Abs(CentsAt(curve, beat) - cents) < 0.001, $"{name}, {reading}, beat {beat}: {CentsAt(curve, beat)}, not {cents}");
            }
        }
    }

    [Fact]
    public async Task Every_placement_writes_the_part_of_the_glide_that_its_pieces_have_in_the_pattern()
    {
        JsonNode one = Cases()[0]!;
        JsonArray notes = JsonNode.Parse(await Notes(Song(4, one)))!["notes"]!.AsArray();
        // two pieces in the placements of two bars, the first piece only in the placement of one bar: five pieces, and the cut one says that it ends half way
        Assert.Equal(5, notes.Count);
        JsonNode cut = notes.Single(n => n!["bar"]!.GetValue<int>() == 3)!;
        Assert.Equal(0m, cut[PitchBend.FromKey]!.GetValue<decimal>());
        Assert.Equal(0.5m, cut[PitchBend.ToKey]!.GetValue<decimal>());
        Assert.Equal([1, 2, 3, 4, 5], notes.Select(n => n!["bar"]!.GetValue<int>()).Order());
    }
}
