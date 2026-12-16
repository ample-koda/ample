using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The marbles MIDI effect: the shared corpus with the browser twin (spec-tests/marbles/notes-cases.json, made by tools/gen-marbles-corpus.mjs),
/// the seed, a range against the whole song, the chords of a clip as windows, and a whole song through the check.
/// </summary>
[Trait("Category", "MidiEffects")]
public sealed class MarblesNotesTests : IDisposable
{
    private static readonly int[] RootsOfC = [60, 72, 84];
    private static readonly int[] RootsOfLowC = [36, 48, 60];
    private readonly string folder = Directory.CreateTempSubdirectory("ample-marbles-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
    }

    private async Task<JsonArray> RunAsync(
        Dictionary<string, string> parameters, ulong seed, JsonObject? input, int firstBar, int bars, double beatsPerBar = 4)
    {
        BlockNode block = new() { Type = "marbles", Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        Dictionary<string, byte[]> inputs = [];
        if (input is not null) inputs["notes"] = Encoding.UTF8.GetBytes(input.ToJsonString());
        RenderRequest request = new(
            block, EngineRig.Spec.Templates["marbles"], 44100, 44100, firstBar, bars, new HashSet<int>(Enumerable.Range(firstBar, bars)), inputs, seed, folder)
        {
            BeatsPerBar = beatsPerBar,
        };
        IReadOnlyList<RenderOutput> outputs = await MidiEffects.All.Single(r => r.BlockType == "marbles").RenderAsync(request, CancellationToken.None);
        return JsonNode.Parse(outputs.Single(o => o.Role == "notes").Data)!["notes"]!.AsArray();
    }

    public static TheoryData<int> CorpusCases()
    {
        TheoryData<int> data = [];
        for (int i = 0; i < Corpus().GetProperty("cases").GetArrayLength(); i++) data.Add(i);
        return data;
    }

    [Theory]
    [MemberData(nameof(CorpusCases))]
    public async Task The_build_gives_the_notes_of_the_browser_twin(int index)
    {
        JsonElement c = Corpus().GetProperty("cases")[index];
        Dictionary<string, string> parameters = c.GetProperty("params").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        JsonObject? input = c.GetProperty("input").ValueKind == JsonValueKind.Null ? null : JsonNode.Parse(c.GetProperty("input").GetRawText())!.AsObject();
        JsonArray notes = await RunAsync(
            parameters, ulong.Parse(c.GetProperty("seed").GetString()!, System.Globalization.CultureInfo.InvariantCulture), input,
            c.GetProperty("firstBar").GetInt32(), c.GetProperty("bars").GetInt32(), c.GetProperty("barBeats").GetDouble());
        JsonElement expected = c.GetProperty("expected");
        Assert.Equal(expected.GetArrayLength(), notes.Count);
        for (int i = 0; i < notes.Count; i++)
        {
            JsonElement e = expected[i];
            JsonObject n = notes[i]!.AsObject();
            foreach (string key in new[] { "bar", "pitch", "beat", "beats", "velocity" })
            {
                Assert.True(e.GetProperty(key).GetDecimal() == n[key]!.GetValue<decimal>(), $"case {index} note {i} {key}: {n[key]}, the twin {e.GetProperty(key)}");
            }
        }
    }

    [Fact]
    public async Task The_same_seed_gives_the_same_notes_and_another_seed_others()
    {
        Dictionary<string, string> p = new() { ["spread"] = "40", ["steps"] = "80" };
        string a = (await RunAsync(p, 11, null, 1, 4)).ToJsonString(), b = (await RunAsync(p, 11, null, 1, 4)).ToJsonString();
        string other = (await RunAsync(p, 12, null, 1, 4)).ToJsonString();
        Assert.Equal(a, b);
        Assert.NotEqual(a, other);
        Assert.NotEqual("[]", a);
    }

    [Fact]
    public async Task A_range_gives_the_notes_of_those_bars_of_the_whole_song()
    {
        Dictionary<string, string> p = new() { ["model"] = "clusters", ["jitter"] = "40", ["t-bias"] = "75", ["voices"] = "all", ["deja-vu"] = "60" };
        JsonArray whole = await RunAsync(p, 99, null, 1, 12);
        JsonArray range = await RunAsync(p, 99, null, 7, 3);
        string[] fromWhole = [.. whole.Where(n => n!["bar"]!.GetValue<int>() is >= 7 and <= 9).Select(n => n!.ToJsonString())];
        Assert.NotEmpty(fromWhole);
        Assert.Equal(fromWhole, range.Select(n => n!.ToJsonString()));
    }

    [Fact]
    public async Task Each_chord_is_a_window_rooted_at_its_lowest_note()
    {
        JsonObject input = new()
        {
            ["notes"] = new JsonArray(
                new JsonObject { ["bar"] = 1, ["beat"] = 0, ["beats"] = 4, ["pitch"] = 67, ["velocity"] = 90 },
                new JsonObject { ["bar"] = 1, ["beat"] = 0, ["beats"] = 4, ["pitch"] = 60, ["velocity"] = 90 },
                new JsonObject { ["bar"] = 3, ["beat"] = 0, ["beats"] = 4, ["pitch"] = 36, ["velocity"] = 90 }),
        };
        Dictionary<string, string> p = new() { ["voices"] = "t2", ["steps"] = "100", ["range"] = "narrow" };
        JsonArray notes = await RunAsync(p, 4, input, 1, 4);
        Assert.NotEmpty(notes);
        Assert.All(notes, n => Assert.True(n!["bar"]!.GetValue<int>() is 1 or 3, "a note outside the chords"));
        // steps 100: only the root degree, so every note is the root of its window or an octave of it (narrow: up to two octaves)
        Assert.All(notes.Where(n => n!["bar"]!.GetValue<int>() == 1), n => Assert.Contains(n!["pitch"]!.GetValue<int>(), RootsOfC));
        Assert.All(notes.Where(n => n!["bar"]!.GetValue<int>() == 3), n => Assert.Contains(n!["pitch"]!.GetValue<int>(), RootsOfLowC));
        Assert.Equal(16, notes.Count);   // t2 is every 1/8 step of the two bars
    }

    [Fact]
    public async Task Off_without_notes_plays_nothing_and_notes_stay_inside_a_bar_of_seven_eighths()
    {
        Assert.Empty(await RunAsync(new() { ["enabled"] = "off" }, 1, null, 1, 2));
        JsonArray notes = await RunAsync(new() { ["voices"] = "all", ["rate"] = "1/16", ["jitter"] = "70" }, 1, null, 1, 4, 3.5);
        Assert.NotEmpty(notes);
        Assert.All(notes, n => Assert.True(n!["beat"]!.GetValue<decimal>() < 3.5m && n["bar"]!.GetValue<int>() is >= 1 and <= 4));
    }

    [Fact]
    public void The_template_example_and_a_marbles_song_pass_the_check()
    {
        string example = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec", "templates", "marbles.json"), Encoding.UTF8))
            .RootElement.GetProperty("example").GetString()!;
        Assert.DoesNotContain(Parser.Parse(example, EngineRig.Spec).Diagnostics, d => d.Severity == Severity.Error);
        string bad = example.Replace("model coin", "model coins", StringComparison.Ordinal);
        Assert.Contains(Parser.Parse(bad, EngineRig.Spec).Diagnostics, d => d.Code == "AMP2104");
    }

    private static JsonElement Corpus() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "marbles", "notes-cases.json"), Encoding.UTF8)).RootElement.Clone();

    private static string Root()
    {
        string? root = global::Ample.Testing.RepoRoot.FolderOrNull;
        return root ?? throw new DirectoryNotFoundException("spec-tests");
    }
}
