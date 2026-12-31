using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A drum-voice block plays incoming notes: the General MIDI drum numbers by default or the <c>map</c> (note=voice; ...), together with its pattern or instead of it.</summary>
public sealed class DrumVoiceNotesTests
{
    private const int Rate = 16000;
    private const string Voices = "  voice kick { preset 808-kick  decay 300ms }\n  voice snare { preset 909-snare  noise-decay 160ms }\n  voice hat { preset 808-hat }\n";

    private static string Notes(params (int Bar, double Beat, int Pitch, int Velocity)[] notes) =>
        "{\"notes\":[" + string.Join(',', notes.Select(n => Json(n))) + "]}";

    private static string Json((int Bar, double Beat, int Pitch, int Velocity) n) =>
        $"{{\"bar\":{n.Bar},\"beat\":{n.Beat.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"beats\":0.5,\"pitch\":{n.Pitch},\"velocity\":{n.Velocity}}}";

    private static async Task<short[]> RenderAsync(string body, string? notes)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n" + body + "}\n";
        BlockNode block = AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.Single(b => b.Name == "kit");
        Dictionary<string, byte[]> inputs = [];
        if (notes is not null) inputs["notes"] = Encoding.UTF8.GetBytes(notes);
        RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new DrumVoiceRenderer().RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.Single(o => o.Role == "audio").Data).Samples;
    }

    // the sound of one voice as a note of velocity 127 plays it (the seed of the block 1 and the name of the voice, at the level of an x step)
    private static short[] Sound(string preset, string voice, Func<DrumVoiceSpec, DrumVoiceSpec> change)
    {
        ulong seed = DrumGrid.VoiceKey(null, 1, "drum-voice:" + voice);
        short[] full = [.. DrumVoice.Render(change(DrumVoice.Presets[preset]), 127, Rate, seed).Select(x => FixedAudio.Clip((int)Math.Round(Math.Clamp(x, -1, 1) * 32767)))];
        return [.. full.Select(s => FixedAudio.Clip((int)Math.Round(s * DrumVoiceRenderer.NoteLevel)))];
    }

    [Fact]
    public async Task A_note_plays_the_voice_its_General_MIDI_number_names_at_the_place_of_the_note()
    {
        short[] kick = Sound("808-kick", "kick", v => v with { DecayMs = 300 });
        short[] snare = Sound("909-snare", "snare", v => v with { NoiseDecayMs = 160 });
        const int beat = Rate / 2;   // 120 BPM: a beat is half a second, 8,000 samples at 16 kHz
        short[] got = await RenderAsync(Voices + "  pattern kick:................\n", Notes((1, 0, 36, 127), (1, 1, 38, 127)));
        Assert.Equal(kick.Take(2000), got.Take(2000));
        Assert.Equal(snare.Take(2000), got.Skip(beat).Take(2000));   // the note on beat 2 plays where the beat is
    }

    [Fact]
    public async Task The_map_replaces_the_General_MIDI_number_and_a_softer_note_is_softer()
    {
        short[] snare = Sound("909-snare", "snare", v => v with { NoiseDecayMs = 160 });
        short[] mapped = await RenderAsync(Voices + "  map \"60=snare\"\n  pattern kick:................\n", Notes((1, 0, 60, 127)));
        Assert.Equal(snare.Take(2000), mapped.Take(2000));
        short[] soft = await RenderAsync(Voices + "  map \"60=snare\"\n  pattern kick:................\n", Notes((1, 0, 60, 64)));
        double Peak(short[] s) => s.Take(2000).Max(x => Math.Abs((double)x));
        Assert.InRange(Peak(soft) / Peak(mapped), 0.45, 0.55);
    }

    [Fact]
    public async Task The_warnings_of_the_pattern_stay_when_notes_play_too()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        BlockNode block = Parser.Parse("composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n" + Voices + "  pattern tom:x...............\n}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "kit");
        // the kit has no tom: the fallback kit (a folder of the project with a tom.wav) plays it and says so (AMP5256)
        string root = Directory.CreateTempSubdirectory("drumwarn-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "fb"));
        File.WriteAllBytes(Path.Combine(root, "fb", "tom.wav"), Wav.Encode([.. Enumerable.Range(0, 800).Select(i => (short)(8000 * Math.Sin(i * 0.05)))], Rate));
        block.Parameters.Add(new Parameter("fallback", "fb", 1));
        async Task<string> WarningsAsync(bool withNotes)
        {
            Dictionary<string, byte[]> inputs = withNotes ? new() { ["notes"] = Encoding.UTF8.GetBytes(Notes((1, 0, 36, 127))) } : [];
            RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, root);
            IReadOnlyList<RenderOutput> outputs = await new DrumVoiceRenderer().RenderAsync(request, CancellationToken.None);
            return Encoding.UTF8.GetString(outputs.Single(o => o.Role == "warnings").Data);
        }

        string alone = await WarningsAsync(false);
        Assert.Contains("AMP5256", alone, StringComparison.Ordinal);
        Assert.Contains("AMP5256", await WarningsAsync(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Notes_alone_are_the_whole_block_and_a_pattern_adds_to_them()
    {
        short[] only = await RenderAsync(Voices, Notes((1, 0, 36, 127)));   // no pattern written: only the notes
        short[] kick = Sound("808-kick", "kick", v => v with { DecayMs = 300 });
        Assert.Equal(kick.Take(2000), only.Take(2000));
        Assert.True(only.Skip(8000).All(s => s == 0), "after the kick has ended the block is silent");
        short[] both = await RenderAsync(Voices + "  pattern hat:..x.............\n", Notes((1, 0, 36, 127)));
        Assert.NotEqual(only, both);   // the pattern adds a hat
        Assert.Equal(kick.Take(1000), both.Take(1000));   // the kick of the note is still where it was
    }

    [Fact]
    public void The_notes_land_where_and_as_loud_as_the_browser_twin_puts_them()
    {
        System.Text.Json.JsonElement corpus = ReadPlace();
        Dictionary<string, VoiceSound> sounds = corpus.GetProperty("sounds").EnumerateObject()
            .ToDictionary(p => p.Name, p => new VoiceSound([.. p.Value.EnumerateArray().Select(x => (short)x.GetInt32())], 0));
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "kit");
        foreach (System.Text.Json.JsonElement c in corpus.GetProperty("cases").EnumerateArray())
        {
            int perBar = c.GetProperty("samplesPerBar").GetInt32(), length = c.GetProperty("length").GetInt32();
            RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, perBar, c.GetProperty("firstBar").GetInt32(), length / perBar,
                new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 1, Path.GetTempPath())
            { BeatsPerBar = c.GetProperty("beatsPerBar").GetDouble() };
            bool mapped = DrumNoteMap.TryParse(c.GetProperty("map").GetString()!, out IReadOnlyDictionary<int, string>? map, out _);
            string noteJson = "{\"notes\":" + c.GetProperty("notes").GetRawText() + "}";
            short[] into = new short[length];
            DrumVoiceRenderer.AddNotes(request, Encoding.UTF8.GetBytes(noteJson), mapped ? map! : new Dictionary<int, string>(), sounds, into);
            Assert.Equal(c.GetProperty("expected").EnumerateArray().Select(x => (short)x.GetInt32()), into);
        }
    }

    [Fact]
    public void The_level_of_overlapping_hits_does_not_depend_on_their_order()
    {
        // each hit of a voice of +-32000 at velocity 127 adds 25391; kick is note 36, snare note 38
        Dictionary<string, VoiceSound> sounds = new() { ["kick"] = new([32000], 0), ["snare"] = new([-32000], 0) };
        BlockNode block = Parser.Parse("composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n}\n", EngineRig.Spec).Blocks.Single(b => b.Name == "kit");
        RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, 4, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]>(), 1, Path.GetTempPath()) { BeatsPerBar = 4 };
        short Play(params int[] pitches)
        {
            string json = "{\"notes\":[" + string.Join(',', pitches.Select(p => $"{{\"bar\":1,\"beat\":0,\"pitch\":{p},\"velocity\":127}}")) + "]}";
            short[] into = new short[4];
            DrumVoiceRenderer.AddNotes(request, Encoding.UTF8.GetBytes(json), new Dictionary<int, string>(), sounds, into);
            return into[0];
        }

        Assert.Equal(25391, Play(36, 36, 38));
        Assert.Equal(25391, Play(38, 36, 36));
        Assert.Equal(25391, Play(36, 38, 36));
    }

    [Fact]
    public void Notes_mix_is_not_a_setting_of_drum_voice()
    {
        // drum-voice came after 0.1.32, so the old mix had no released song and its option was removed (owner, 2026-12-07)
        Assert.False(EngineRig.Spec.Templates["drum-voice"].Parameters.ContainsKey("notes-mix"));
    }

    private static System.Text.Json.JsonElement ReadPlace()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "drum-voice", "place.json");
            if (File.Exists(file)) return System.Text.Json.JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone();
        }

        throw new DirectoryNotFoundException("spec-tests/drum-voice/place.json not found");
    }

    [Fact]
    public async Task A_panned_pattern_stays_stereo_when_notes_are_added()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n"
            + Voices + "  pattern kick:x...............@p-30\n}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "kit");
        Dictionary<string, byte[]> inputs = new() { ["notes"] = Encoding.UTF8.GetBytes(Notes((1, 1, 38, 127))) };
        RenderRequest request = new(block, EngineRig.Spec.Templates["drum-voice"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new DrumVoiceRenderer().RenderAsync(request, CancellationToken.None);
        byte[] wav = outputs.Single(o => o.Role == "audio").Data;
        Assert.True(ChannelAudio.IsStereo(wav), "the pan of the pattern is kept");
        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        static double Energy(short[] s, int from, int count) => s.Skip(from).Take(count).Sum(x => (double)x * x);
        Assert.True(Energy(both.Left, 0, 4000) > Energy(both.Right, 0, 4000) * 1.5, "the kick is panned left");
        Assert.Equal(Energy(both.Left, Rate / 2, 2000), Energy(both.Right, Rate / 2, 2000), 1);   // the note is centred
    }

    [Fact]
    public void A_map_that_is_not_note_equals_voice_is_an_error_in_the_check_and_the_build()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n" + Voices + "  map \"36=kick; snare\"\n}\n";
        IReadOnlyList<Diagnostic> found = Parser.Parse(song, EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(null, blocks, lines) }).Diagnostics;
        Assert.Contains(found, d => d.Code == "AMP5351" && d.Severity == Severity.Error);
    }
}
