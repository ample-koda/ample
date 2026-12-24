using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The swing of a sequencer (<see cref="SequencerSwing"/>): the shared cases, and what a take does with it. The browser twin reads the same cases (sequencer-swing.test.mjs).</summary>
[Trait("Category", "Sequencer")]
public sealed class SequencerSwingTests
{
    private const int PerBar = 88200;   // 44100 Hz, 120 BPM: a sixteenth is 5512.5 frames

    private const string Notes = "sequencer 1\nchannel lead notes wave=square\npattern p bars=1\n  lead 1:0.25:0.25:60:100\nplaylist\n  clip p track=1 at=1 for=1\n";

    private static JsonElement Corpus()
    {
        using JsonDocument json = JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "sequencer-swing", "cases.json")));
        return json.RootElement.Clone();
    }

    private static async Task<short[]> Mix(string sequence, string line = "")
    {
        string song = "composition \"t\" { ample 4  tempo 120  master-seed 7 }\n\nsequencer s at 1 for 1 {\n" + line + "  sequence {\n"
            + string.Join('\n', sequence.TrimEnd('\n').Split('\n').Select(l => "    " + l)) + "\n  }\n}\n";
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "s"), EngineRig.Spec.Templates["sequencer"], 44100, PerBar, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]>(), 7, Path.GetTempPath())
        { AmpleVersion = 4, BeatsPerBar = 4 };
        IReadOnlyList<RenderOutput> made = await BuiltInRenderers.All.First(r => r.BlockType == "sequencer").RenderAsync(request, CancellationToken.None);
        return ChannelAudio.Decode(made.First(o => o.Role == "mix").Data).Buffer.Left;
    }

    private static int First(short[] samples) => Array.FindIndex(samples, s => s != 0);

    [Fact]
    public void The_block_and_the_channel_give_the_amount_of_the_shared_cases()
    {
        foreach (JsonElement c in Corpus().GetProperty("amounts").EnumerateArray())
        {
            int? wanted = c[2].ValueKind == JsonValueKind.Null ? null : c[2].GetInt32();
            Assert.Equal(wanted, SequencerSwing.Of(c[0].GetString(), c[1].GetString()));
        }
    }

    [Fact]
    public void A_note_goes_where_the_shared_case_says()
    {
        foreach (JsonElement c in Corpus().GetProperty("notes").EnumerateArray())
        {
            int at = c.GetProperty("at").GetInt32(), length = c.GetProperty("length").GetInt32();
            StructuredMidiNote note = new(1, at, length, 60, 100, StructuredMidiNotes.MicrobeatsPerBeat, at, length, 0, 0, 0, c.GetProperty("tied").GetBoolean() ? 1 : -1);
            StructuredMidiNote made = SequencerSwing.Note(note, c.GetProperty("swing").GetInt32(), c.GetProperty("bar").GetInt64());
            Assert.Equal((c.GetProperty("to")[0].GetInt32(), c.GetProperty("to")[1].GetInt32()), (made.BeatMicrobeats, made.LengthMicrobeats));
        }
    }

    [Fact]
    public async Task A_note_on_an_odd_sixteenth_comes_later_and_a_channel_can_say_otherwise()
    {
        int straight = First(await Mix(Notes)), later = First(await Mix(Notes, "  swing 40%\n"));
        Assert.InRange(later - straight, 2204, 2206);   // 40 % of 5512.5 frames
        Assert.Equal(straight, First(await Mix(Notes.Replace("wave=square", "wave=square swing=0", StringComparison.Ordinal), "  swing 40%\n")));
        Assert.Equal(later, First(await Mix(Notes.Replace("wave=square", "wave=square swing=40", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task Without_the_word_or_with_zero_the_take_has_the_same_bytes()
    {
        short[] plain = await Mix(Notes);
        Assert.Equal(plain, await Mix(Notes, "  swing 0%\n"));
        string even = Notes.Replace("1:0.25:", "1:0.5:", StringComparison.Ordinal);   // an even step never moves
        Assert.Equal(await Mix(even), await Mix(even, "  swing 60%\n"));
    }

    [Fact]
    public async Task A_channel_that_says_no_number_stops_the_block() =>
        Assert.Equal("AMP5351", (await Assert.ThrowsAsync<AmpleException>(() => Mix(Notes.Replace("wave=square", "wave=square swing=much", StringComparison.Ordinal)))).DiagnosticCode);
}
