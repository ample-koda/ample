using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

[Trait("Category", "MidiEffects")]
public sealed class MidiEffectsTests : IDisposable
{
    private static readonly int[] TransposedPitches = [127, 14];
    private static readonly int[] InvertedPitches = [72, 64, 67];
    private static readonly int[] ArpeggioPitches = [60, 64, 67, 64];
    private readonly string folder = Directory.CreateTempSubdirectory("ample-midi-fx-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(folder, true); }
        catch (IOException) { }
    }

    private async Task<(JsonObject Result, byte[] Bytes)> RunAsync(
        string type, JsonObject input, Dictionary<string, string> parameters, ulong seed, double beatsPerBar = 4, int version = AmpleVersions.Current)
    {
        BlockNode block = new() { Type = type, Name = "fx" };
        foreach ((string name, string value) in parameters) block.Parameters.Add(new Parameter(name, value, 0));
        byte[] bytes = Encoding.UTF8.GetBytes(input.ToJsonString());
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], 44100, 44100, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["notes"] = bytes }, seed, folder)
        {
            BeatsPerBar = beatsPerBar,
            AmpleVersion = version,
        };
        IReadOnlyList<RenderOutput> outputs = await MidiEffects.All.Single(renderer => renderer.BlockType == type).RenderAsync(request, CancellationToken.None);
        byte[] output = outputs.Single(item => item.Role == "notes").Data;
        return (JsonNode.Parse(output)!.AsObject(), output);
    }

    private static JsonObject Note(int bar, decimal beat, decimal beats, int pitch, int velocity = 96) => new() { ["bar"] = bar, ["beat"] = beat, ["beats"] = beats, ["pitch"] = pitch, ["velocity"] = velocity };

    [Fact]
    public async Task Transpose_clamps_pitch_and_bypass_returns_the_original_bytes()
    {
        JsonObject input = new() { ["notes"] = new JsonArray(Note(1, 0, 1, 126), Note(1, 1, 1, 2)) };
        JsonObject moved = (await RunAsync("transpose", input, new() { ["semitones"] = "12" }, 1)).Result;
        Assert.Equal(TransposedPitches, moved["notes"]!.AsArray().Select(note => (int)note!["pitch"]!));
        (JsonObject _, byte[] original) = await RunAsync("transpose", input, new() { ["enabled"] = "off", ["semitones"] = "12" }, 1);
        Assert.Equal(Encoding.UTF8.GetBytes(input.ToJsonString()), original);
    }

    [Fact]
    public async Task Chord_applies_inversion_and_preserves_note_timing_and_velocity()
    {
        JsonObject input = new() { ["notes"] = new JsonArray(Note(1, 0.5m, 1, 60, 88)) };
        JsonObject output = (await RunAsync("chord", input, new() { ["type"] = "major", ["inversion"] = "1" }, 1)).Result;
        Assert.Equal(InvertedPitches, output["notes"]!.AsArray().Select(note => (int)note!["pitch"]!));
        Assert.All(output["notes"]!.AsArray(), note => { Assert.Equal(0.5m, (decimal)note!["beat"]!); Assert.Equal(88, (int)note["velocity"]!); });
    }

    [Fact]
    public async Task Quantize_uses_decimal_grid_rounding_for_starts_and_lengths()
    {
        JsonObject input = new() { ["notes"] = new JsonArray(Note(1, 0.13m, 0.7m, 60)) };
        JsonObject output = (await RunAsync("quantize", input, new() { ["grid"] = "1/16", ["strength"] = "100", ["lengths"] = "on" }, 1)).Result;
        Assert.Equal(0.25m, (decimal)output["notes"]![0]!["beat"]!);
        Assert.Equal(0.75m, (decimal)output["notes"]![0]!["beats"]!);
    }

    // a moved note stays inside the song's bar; meter ample-legacy-v0.1.32 (written by the migration of an ample 1 song) keeps four beats, as 0.1.32 did
    [Fact]
    public async Task Quantize_and_humanize_keep_a_note_inside_the_song_bar_or_four_beats_with_the_legacy_meter()
    {
        JsonObject Late() => new() { ["notes"] = new JsonArray(Note(1, 5.98m, 0.5m, 60)) };
        decimal Beat(JsonObject o) => (decimal)o["notes"]![0]!["beat"]!;
        Assert.Equal(5.999m, Beat((await RunAsync("quantize", Late(), new() { ["grid"] = "1/4" }, 1, 6)).Result));
        Assert.Equal(3.999m, Beat((await RunAsync("quantize", Late(), new() { ["grid"] = "1/4", ["meter"] = "ample-legacy-v0.1.32" }, 1, 6)).Result));
        Assert.Equal(3.999m, Beat((await RunAsync("quantize", Late(), new() { ["grid"] = "1/4" }, 1)).Result));
        Assert.True(Beat((await RunAsync("midi-humanize", Late(), new() { ["timing"] = "0" }, 1, 6)).Result) > 5.9m);
        Assert.Equal(3.99m, Beat((await RunAsync("midi-humanize", Late(), new() { ["timing"] = "0", ["meter"] = "ample-legacy-v0.1.32" }, 1, 6)).Result));
        Assert.Equal(3.999m, Beat((await RunAsync("quantize", Late(), new() { ["grid"] = "1/4" }, 1, 6, version: 1)).Result));   // the song's version alone
        Assert.Equal(3.99m, Beat((await RunAsync("midi-humanize", Late(), new() { ["timing"] = "0" }, 1, 6, version: 1)).Result));
        BlockNode upgraded = AmpleVersions.UpgradeBlock(new BlockNode { Type = "quantize", Name = "q" }, 1);
        Assert.Equal("ample-legacy-v0.1.32", upgraded.Parameters.Single(p => p.Name == "meter").Value);
    }

    [Fact]
    public async Task Humanize_is_repeatable_for_the_same_effective_seed()
    {
        JsonObject input = new() { ["notes"] = new JsonArray(Note(1, 0.5m, 0.5m, 60), Note(1, 1.5m, 0.5m, 64), Note(2, 0.5m, 0.5m, 67)) };
        Dictionary<string, string> parameters = new() { ["velocity"] = "12", ["timing"] = "35" };
        (_, byte[] first) = await RunAsync("midi-humanize", input, parameters, 42);
        (_, byte[] again) = await RunAsync("midi-humanize", input, parameters, 42);
        (_, byte[] differentSeed) = await RunAsync("midi-humanize", input, parameters, 43);
        Assert.Equal(first, again);
        Assert.NotEqual(first, differentSeed);
    }

    // the same notes and expectations as web/lib/test/clientside-midi-strum.test.mjs: the two must give the same strum
    private static JsonObject StrumInput() => new()
    {
        ["notes"] = new JsonArray(Note(1, 0, 2, 64), Note(1, 0, 2, 48), Note(1, 0, 2, 55), Note(1, 0, 2, 60), Note(1, 2, 1, 52), Note(1, 2, 1, 57), Note(2, 1, 1, 60)),
    };

    private static readonly (int Pitch, decimal Beat, decimal Beats)[] StrumExpected =
    [
        (64, 0.09m, 1.91m), (48, 0m, 2m), (55, 0.03m, 1.97m), (60, 0.06m, 1.94m), (52, 2.09m, 0.91m), (57, 2m, 1m), (60, 1m, 1m),
    ];

    [Fact]
    public async Task Strum_spreads_the_notes_of_a_chord_and_alternate_swaps_at_the_next_chord()
    {
        JsonObject output = (await RunAsync("strum", StrumInput(), new() { ["spread"] = "90", ["direction"] = "alternate" }, 1)).Result;
        Assert.Equal(StrumExpected, output["notes"]!.AsArray().Select(n => ((int)n!["pitch"]!, (decimal)n["beat"]!, (decimal)n["beats"]!)));
    }

    [Fact]
    public async Task A_strummed_note_keeps_to_the_meter_and_moves_into_the_next_bar_past_the_bar_line()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec-tests"))) dir = Path.GetDirectoryName(dir);
        JsonNode table = JsonNode.Parse(File.ReadAllText(Path.Combine(dir ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "strum", "meters.json")))!;
        foreach (JsonNode? c in table["cases"]!.AsArray())
        {
            JsonArray notes = [.. c!["notes"]!.AsArray().Select(n => (JsonNode)Note((int)n![1]!, (decimal)n[2]!, (decimal)n[3]!, (int)n[0]!))];
            JsonObject output = (await RunAsync("strum", new JsonObject { ["notes"] = notes }, new() { ["spread"] = "120", ["direction"] = "down" }, 1, (double)c["beatsPerBar"]!)).Result;
            Assert.Equal(
                c["expected"]!.AsArray().Select(e => ((int)e![0]!, (int)e[1]!, (decimal)e[2]!, (decimal)e[3]!)),
                output["notes"]!.AsArray().Select(n => ((int)n!["pitch"]!, (int)n["bar"]!, (decimal)n["beat"]!, (decimal)n["beats"]!)));
        }
    }

    [Fact]
    public async Task With_ties_join_a_tied_chain_is_one_note_for_the_strum_and_restrike_stays_as_it_was()
    {
        // spec-tests/strum/ties.json, the block cases (web/lib/test/clientside-midi-strum.test.mjs runs the same)
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec-tests"))) dir = Path.GetDirectoryName(dir);
        string file = Path.Combine(dir ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "strum", "ties.json");
        JsonNode table = JsonNode.Parse(File.ReadAllText(file))!;
        static bool Tied(JsonArray row) => row.Count > 4 && (int)row[4]! == 1;
        static JsonNode ToNote(JsonArray n)
        {
            JsonObject note = Note((int)n[1]!, (decimal)n[2]!, (decimal)n[3]!, (int)n[0]!, 100);
            if (Tied(n)) note["tie"] = true;
            return note;
        }

        static string Row(int pitch, int bar, decimal beat, decimal beats, bool tie) => $"{pitch} {bar} {beat} {beats}{(tie ? " tie" : "")}";
        foreach (JsonNode? c in table["block"]!.AsArray())
        {
            foreach (string ties in new[] { "join", "restrike" })
            {
                JsonArray notes = [.. c!["notes"]!.AsArray().Select(n => ToNote(n!.AsArray()))];
                Dictionary<string, string> parameters = new() { ["spread"] = (string)c["spread"]!, ["direction"] = "down", ["ties"] = ties };
                JsonObject output = (await RunAsync("strum", new JsonObject { ["notes"] = notes }, parameters, 1, (double)c["beatsPerBar"]!)).Result;
                Assert.Equal(
                    c[ties]!.AsArray().Select(e => Row((int)e![0]!, (int)e[1]!, (decimal)e[2]!, (decimal)e[3]!, Tied(e.AsArray()))),
                    output["notes"]!.AsArray().Select(n => Row(
                        (int)n!["pitch"]!, (int)n["bar"]!, (decimal)n["beat"]!, (decimal)n["beats"]!, n["tie"] is JsonValue t && (bool)t)));
            }
        }
    }

    [Fact]
    public async Task Strum_is_loose_only_when_asked_repeatable_for_a_seed_and_bypass_returns_the_original_bytes()
    {
        Dictionary<string, string> exact = new() { ["spread"] = "90" };
        Dictionary<string, string> loose = new() { ["spread"] = "90", ["loose"] = "on" };
        (_, byte[] a) = await RunAsync("strum", StrumInput(), exact, 1);
        (_, byte[] b) = await RunAsync("strum", StrumInput(), exact, 2);
        Assert.Equal(a, b);
        (_, byte[] c) = await RunAsync("strum", StrumInput(), loose, 1);
        (_, byte[] d) = await RunAsync("strum", StrumInput(), loose, 1);
        (_, byte[] e) = await RunAsync("strum", StrumInput(), loose, 2);
        Assert.Equal(c, d);
        Assert.NotEqual(c, e);
        (_, byte[] off) = await RunAsync("strum", StrumInput(), new() { ["enabled"] = "off" }, 1);
        Assert.Equal(Encoding.UTF8.GetBytes(StrumInput().ToJsonString()), off);
    }

    [Fact]
    public async Task Arpeggiator_schedules_an_updown_run_and_random_mode_is_seeded()
    {
        JsonObject input = new() { ["notes"] = new JsonArray(Note(1, 0, 1, 60), Note(1, 0, 1, 64), Note(1, 0, 1, 67)) };
        JsonObject updown = (await RunAsync("arpeggiator", input, new() { ["rate"] = "1/16", ["pattern"] = "updown", ["octaves"] = "1", ["gate"] = "80" }, 1)).Result;
        Assert.Equal(ArpeggioPitches, updown["notes"]!.AsArray().Select(note => (int)note!["pitch"]!));
        Dictionary<string, string> random = new() { ["rate"] = "1/16", ["pattern"] = "random", ["octaves"] = "2", ["gate"] = "80" };
        (_, byte[] first) = await RunAsync("arpeggiator", input, random, 42);
        (_, byte[] again) = await RunAsync("arpeggiator", input, random, 42);
        Assert.Equal(first, again);
    }
}
