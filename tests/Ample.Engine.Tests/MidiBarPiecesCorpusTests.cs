using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The notes the midi block gives for the notes of a MIDI file (#1830; in other meters and in ample 2, #2554): the corpus spec-tests/midi-bar-pieces/cases.json, which
/// web/lib/test/midi-bar-pieces.test.mjs reads for the browser (midiSourceEvents and splitAtBars).</summary>
[Trait("Category", "Midi")]
public sealed class MidiBarPiecesCorpusTests
{
    [Fact]
    public async Task The_midi_block_gives_the_pieces_the_corpus_lists()
    {
        string? repo = global::Ample.Testing.RepoRoot.FolderOrNull;
        string file = Path.Combine(repo ?? throw new DirectoryNotFoundException("spec-tests"), "spec-tests", "midi-bar-pieces", "cases.json");
        using JsonDocument corpus = JsonDocument.Parse(await File.ReadAllTextAsync(file));
        string root = Path.Combine(Path.GetTempPath(), "ample-midi-pieces-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        List<string> wrong = [];
        try
        {
            foreach (JsonElement c in corpus.RootElement.GetProperty("cases").EnumerateArray())
            {
                int ppq = c.GetProperty("ppq").GetInt32(), bars = c.GetProperty("bars").GetInt32();
                double beatsPerBar = c.TryGetProperty("beatsPerBar", out JsonElement meter) ? meter.GetDouble() : 4;
                int ample = c.TryGetProperty("ample", out JsonElement version) ? version.GetInt32() : AmpleVersions.Current;
                int samplesPerBar = checked((int)(beatsPerBar * 22_050));   // 120 BPM at 44.1 kHz
                List<SmfEvent> events = [];
                foreach (JsonElement n in c.GetProperty("notes").EnumerateArray())
                {
                    int[] v = [.. n.EnumerateArray().Select(x => x.GetInt32())];
                    events.Add(new SmfEvent(v[0], SmfEventKind.NoteOn, 0, v[2], v[3], null, []));
                    events.Add(new SmfEvent(v[1], SmfEventKind.NoteOff, 0, v[2], 0, null, []));
                }
                events = [.. events.OrderBy(e => e.Tick).ThenBy(e => e.Kind == SmfEventKind.NoteOn ? 1 : 0)];
                events.Add(new SmfEvent(events[^1].Tick, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
                await File.WriteAllBytesAsync(Path.Combine(root, "case.mid"), SmfWriter.Write(new SmfFile(0, ppq, [new SmfTrack(events)]), SmfLimits.Standard));
                BlockNode block = new() { Type = "midi", Name = "source" };
                block.Parameters.Add(new Parameter("file", "case.mid", 0));
                block.Parameters.Add(new Parameter("track", "0", 0));
                HashSet<int> active = [.. Enumerable.Range(1, bars)];
                RenderRequest request = new(block, EngineRig.Spec.Templates["midi"], 44_100, samplesPerBar, 1, bars, active, new Dictionary<string, byte[]>(), 0, root, null, null)
                {
                    BeatsPerBar = beatsPerBar,
                    AmpleVersion = ample,
                };
                IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.Single(r => r.BlockType == "midi").RenderAsync(request, CancellationToken.None);
                using JsonDocument output = JsonDocument.Parse(outputs.Single(o => o.Role == "notes").Data);
                JsonArray got = [.. output.RootElement.GetProperty("notes").EnumerateArray().Select(n => (JsonNode)new JsonArray(
                    n.GetProperty("bar").GetInt32(), n.GetProperty("beat").GetDouble(), n.GetProperty("beats").GetDouble(), n.GetProperty("pitch").GetInt32(),
                    n.TryGetProperty("tie", out JsonElement tie) && tie.GetBoolean()))];
                JsonArray want = [.. c.GetProperty("pieces").EnumerateArray().Select(p => (JsonNode)new JsonArray(
                    p[0].GetInt32(), p[1].GetDouble(), p[2].GetDouble(), p[3].GetInt32(), p[4].GetBoolean()))];
                if (!JsonNode.DeepEquals(want, got)) wrong.Add(c.GetProperty("id").GetString() + ": " + got.ToJsonString());
            }
        }
        finally { Directory.Delete(root, true); }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
