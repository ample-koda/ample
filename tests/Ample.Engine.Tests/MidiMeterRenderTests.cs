using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Core.Tests.Instruments;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The bar of MIDI notes outside 4/4 (#2554, MidiMeter): the midi block's note output and the notes a gm plays count in bars of the song's meter from ample 3
/// on and in bars of four quarters in ample 2; the midi block's own audio and every 4/4 song stay as they were; AMP5289 compares the tempo with the meter.
/// </summary>
[Trait("Category", "Midi")]
public sealed class MidiMeterRenderTests : IDisposable
{
    private const int Rate = 44_100;
    private const int Quarter = 22_050;   // 120 BPM
    private readonly string folder = Directory.CreateTempSubdirectory("ample-midi-meter-").FullName;

    public MidiMeterRenderTests()
    {
        string pack = Path.Combine(folder, "audio-packs", "licensed", "musescore-general");
        Directory.CreateDirectory(pack);
        File.WriteAllBytes(Path.Combine(pack, "MuseScore_General.sf2"), Sf2Songs.Rich());
        File.WriteAllBytes(Path.Combine(folder, "rich.sf2"), Sf2Songs.Rich());
    }

    public void Dispose() => Directory.Delete(folder, true);

    private static int SamplesPerBar(double beatsPerBar) => checked((int)(beatsPerBar * Quarter));

    private RenderRequest Gm(string parameters, string notes, double beatsPerBar, int ample, int bars = 2)
    {
        BlockNode block = Sf2VoiceTests.Block("gm", "file rich.sf2|limiter off" + parameters);
        return new RenderRequest(block, EngineRig.Spec.Templates["gm"], Rate, SamplesPerBar(beatsPerBar), 1, bars, new HashSet<int>(Enumerable.Range(1, bars)),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, folder) with
        { BeatsPerBar = beatsPerBar, AmpleVersion = ample };
    }

    private static async Task<short[]> Audio(RenderRequest request) =>
        Wav.Decode((await BuiltInRenderers.All.First(r => r.BlockType == request.Block.Type).RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;

    private static int Onset(short[] samples, int channels) => Array.FindIndex(samples, s => s != 0) / channels;

    // the frames before a note at the very start of the take is heard: the voice's own delay (the SoundFont's delay generators, -12000 timecents,
    // about 1 ms), which is not the meter's business; a place in the bar is measured from it
    private async Task<int> VoiceDelay(double beatsPerBar, int ample, int bars = 1)
    {
        const string first = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":0.5,\"velocity\":100}]}";
        short[] audio = await Audio(Gm(string.Empty, first, beatsPerBar, ample, bars));
        int delay = Onset(audio, audio.Length / (bars * SamplesPerBar(beatsPerBar)));
        Assert.InRange(delay, 0, Rate / 100);   // a few milliseconds at most: a wrong place in the bar is thousands of frames
        return delay;
    }

    private const string BeatTwo = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":2,\"beats\":0.5,\"velocity\":100}]}";

    [Theory]
    [InlineData(3.0, 3, 2 * Quarter)]           // ample 3: beat 2 of a 3/4 bar is the third quarter
    [InlineData(3.0, 2, 3 * Quarter * 2 / 4)]   // ample 2: two quarters of a bar of four, squeezed into the 3/4 bar (1.5 quarters)
    [InlineData(5.0, 3, 2 * Quarter)]
    [InlineData(5.0, 2, 5 * Quarter * 2 / 4)]   // 2.5 quarters
    [InlineData(4.0, 3, 2 * Quarter)]
    [InlineData(4.0, 2, 2 * Quarter)]
    public async Task A_gm_plays_beat_2_on_beat_2_of_the_song_from_ample_3_on(double beatsPerBar, int ample, int frame)
    {
        short[] audio = await Audio(Gm(string.Empty, BeatTwo, beatsPerBar, ample, 1));
        Assert.Equal(frame, Onset(audio, audio.Length / SamplesPerBar(beatsPerBar)) - await VoiceDelay(beatsPerBar, ample));
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(5.0)]
    [InlineData(3.5)]
    public async Task The_meter_word_changes_the_take_and_writing_the_default_equals_leaving_it_out(double beatsPerBar)
    {
        short[] plain = await Audio(Gm(string.Empty, BeatTwo, beatsPerBar, 3));
        Assert.Equal(plain, await Audio(Gm("|meter song", BeatTwo, beatsPerBar, 3)));
        Assert.NotEqual(plain, await Audio(Gm("|meter ample-legacy-v0.2.2", BeatTwo, beatsPerBar, 3)));
        // the legacy word plays what an ample 2 block played, and the song word in an ample 2 song what ample 3 plays
        Assert.Equal(await Audio(Gm(string.Empty, BeatTwo, beatsPerBar, 2)), await Audio(Gm("|meter ample-legacy-v0.2.2", BeatTwo, beatsPerBar, 3)));
        Assert.Equal(plain, await Audio(Gm("|meter song", BeatTwo, beatsPerBar, 2)));
    }

    [Fact]
    public async Task In_4_4_the_two_bars_are_the_same_take_bit_for_bit()
    {
        string notes = Sf2VoiceTests.Notes();
        Assert.Equal(await Audio(Gm(string.Empty, notes, 4, 2, 3)), await Audio(Gm(string.Empty, notes, 4, 3, 3)));
    }

    [Fact]
    public async Task A_tick_on_the_fifth_quarter_of_a_5_4_bar_is_played_in_ample_3_and_refused_in_ample_2()
    {
        const string notes = "{\"notes\":[{\"bar\":1,\"pitch\":60,\"tick\":1920,\"ticks\":240,\"ppq\":480,\"velocity\":100}]}";
        short[] audio = await Audio(Gm(string.Empty, notes, 5, 3, 1));
        Assert.Equal(4 * Quarter, Onset(audio, audio.Length / SamplesPerBar(5)) - await VoiceDelay(5, 3));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => Audio(Gm(string.Empty, notes, 5, 2, 1)));
        Assert.Equal("AMP5502", refused.DiagnosticCode);
    }

    [Fact]
    public async Task A_7_8_bar_of_an_odd_ppq_places_a_tick_on_the_half_tick_grid()
    {
        // 97 ticks a quarter, 339.5 ticks a bar: a note at tick 145 of bar 2 starts 3.5 + 145/97 quarters in
        const string notes = "{\"notes\":[{\"bar\":2,\"pitch\":60,\"tick\":145,\"ticks\":194,\"ppq\":97,\"velocity\":100}]}";
        short[] audio = await Audio(Gm(string.Empty, notes, 3.5, 3));
        int spb = SamplesPerBar(3.5);
        Assert.Equal(spb + (int)(145L * 2 * spb / 679), Onset(audio, audio.Length / (2 * spb)) - await VoiceDelay(3.5, 3, 2));
    }

    private static (int Start, int End, int Pitch)[] FileNotes(int ppq) => [(0, ppq, 60), (4 * ppq, 5 * ppq, 62), (5 * ppq, 6 * ppq, 64), (3 * ppq, 6 * ppq, 48)];

    // a MIDI file at 120 BPM with notes on quarters 0, 4 and 5 (RV-1's probe of #2554), and a held note over the bar line of 5/4
    private async Task<RenderRequest> MidiBlock(double beatsPerBar, int ample)
    {
        int ppq = 480;
        List<SmfEvent> events = [];
        foreach ((int start, int end, int pitch) in FileNotes(ppq))
        {
            events.Add(new SmfEvent(start, SmfEventKind.NoteOn, 0, pitch, 100, null, []));
            events.Add(new SmfEvent(end, SmfEventKind.NoteOff, 0, pitch, 0, null, []));
        }
        events = [.. events.OrderBy(e => e.Tick).ThenBy(e => e.Kind == SmfEventKind.NoteOn ? 1 : 0)];
        events.Insert(0, new SmfEvent(0, SmfEventKind.Meta, 0, 0, 0, 0x51, [0x07, 0xA1, 0x20]));   // 500000 us a quarter: 120 BPM
        events.Add(new SmfEvent(events[^1].Tick, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
        await File.WriteAllBytesAsync(Path.Combine(folder, "song.mid"), SmfWriter.Write(new SmfFile(0, ppq, [new SmfTrack(events)]), SmfLimits.Standard));
        BlockNode block = new() { Type = "midi", Name = "source" };
        block.Parameters.Add(new Parameter("file", "song.mid", 0));
        block.Parameters.Add(new Parameter("track", "0", 0));
        return new RenderRequest(block, EngineRig.Spec.Templates["midi"], Rate, SamplesPerBar(beatsPerBar), 1, 3, new HashSet<int> { 1, 2, 3 }, new Dictionary<string, byte[]>(), 0, folder, null, null)
        {
            BeatsPerBar = beatsPerBar,
            AmpleVersion = ample,
        };
    }

    private static async Task<IReadOnlyList<RenderOutput>> Render(RenderRequest request) =>
        await BuiltInRenderers.All.Single(r => r.BlockType == request.Block.Type).RenderAsync(request, CancellationToken.None);

    [Theory]
    [InlineData(5.0, 3, new[] { 0, 3, 4, 5 })]      // each note on its own quarter
    [InlineData(3.0, 3, new[] { 0, 3, 4, 5 })]
    [InlineData(5.0, 2, new[] { 0, 3, 5, 6 })]      // ample 2: a bar of four quarters read as a bar of five, a beat later each bar
    public async Task An_instrument_after_the_notes_of_a_midi_block_plays_each_note_at_its_quarter(double beatsPerBar, int ample, int[] quarters)
    {
        RenderRequest midi = await MidiBlock(beatsPerBar, ample);
        byte[] notes = (await Render(midi)).Single(o => o.Role == "notes").Data;
        RenderRequest synth = midi with { Block = new BlockNode { Type = "synth", Name = "s" }, Inputs = new Dictionary<string, byte[]> { ["notes"] = notes } };
        int[] starts = [.. NoteEvents.Of(synth, 3 * midi.SamplesPerBar).Where(e => e.On).Select(e => e.At).Distinct().Order()];
        Assert.Equal([.. quarters.Select(q => q * Quarter)], starts);
    }

    [Fact]
    public async Task The_held_note_over_a_5_4_bar_line_is_tied_and_the_crossing_warning_uses_the_same_bar()
    {
        IReadOnlyList<RenderOutput> outputs = await Render(await MidiBlock(5, 3));
        using JsonDocument doc = JsonDocument.Parse(outputs.Single(o => o.Role == "notes").Data);
        JsonElement[] held = [.. doc.RootElement.GetProperty("notes").EnumerateArray().Where(n => n.GetProperty("pitch").GetInt32() == 48)];
        Assert.Equal([1, 2], held.Select(n => n.GetProperty("bar").GetInt32()));
        Assert.Equal([3.0, 0.0], held.Select(n => n.GetProperty("beat").GetDouble()));
        Assert.Equal([2.0, 1.0], held.Select(n => n.GetProperty("beats").GetDouble()));
        Assert.True(held[1].GetProperty("tie").GetBoolean());
        Assert.Contains("notes crossing bars", Encoding.UTF8.GetString(outputs.Single(o => o.Role == "warnings").Data), StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_3_4_the_held_note_fills_bar_2_and_crosses_no_bar_line_of_the_song()
    {
        IReadOnlyList<RenderOutput> outputs = await Render(await MidiBlock(3, 3));
        using JsonDocument doc = JsonDocument.Parse(outputs.Single(o => o.Role == "notes").Data);
        JsonElement held = Assert.Single(doc.RootElement.GetProperty("notes").EnumerateArray(), n => n.GetProperty("pitch").GetInt32() == 48);
        Assert.Equal((2, 0.0, 3.0), (held.GetProperty("bar").GetInt32(), held.GetProperty("beat").GetDouble(), held.GetProperty("beats").GetDouble()));
        // in bars of four quarters (ample 2) the same note crosses the line at quarter 4
        Assert.DoesNotContain("notes crossing bars", Encoding.UTF8.GetString(outputs.Single(o => o.Role == "warnings").Data), StringComparison.Ordinal);
        Assert.Contains("notes crossing bars", Encoding.UTF8.GetString((await Render(await MidiBlock(3, 2))).Single(o => o.Role == "warnings").Data), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(5.0)]
    [InlineData(3.5)]
    public async Task The_midi_blocks_own_audio_is_the_same_in_ample_2_and_ample_3(double beatsPerBar)
    {
        byte[] two = (await Render(await MidiBlock(beatsPerBar, 2))).Single(o => o.Role == "audio").Data;
        byte[] three = (await Render(await MidiBlock(beatsPerBar, 3))).Single(o => o.Role == "audio").Data;
        Assert.Equal(two, three);
        Assert.Contains(Wav.Decode(three).Samples, s => s != 0);
    }

    [Theory]
    [InlineData(3.0)]    // 3/4 and 6/8 (three quarters a bar)
    [InlineData(5.0)]
    [InlineData(3.5)]    // 7/8
    public async Task A_matching_tempo_gives_no_AMP5289_in_any_meter_and_another_tempo_names_both(double beatsPerBar)
    {
        string Warnings(IReadOnlyList<RenderOutput> outputs) => Encoding.UTF8.GetString(outputs.Single(o => o.Role == "warnings").Data);
        RenderRequest matching = await MidiBlock(beatsPerBar, 3);
        Assert.DoesNotContain("AMP5289", Warnings(await Render(matching)), StringComparison.Ordinal);
        // the song at 100 BPM: a bar of the meter at 100 BPM, the file still at 120
        RenderRequest slower = matching with { SamplesPerBar = checked((int)(beatsPerBar * 60 * Rate / 100)) };
        Assert.Contains("AMP5289: the project tempo is 100 BPM but the MIDI file is at 120 BPM", Warnings(await Render(slower)), StringComparison.Ordinal);
    }
}
