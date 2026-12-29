using System.Diagnostics;
using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Core.Tests.Instruments;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>The volume of the keys and the pads: its gain, its glide and its ceiling, where it counts and where it does not, and the level Keep writes.</summary>
public sealed partial class KeysVolumeTests : IDisposable
{
    private const int Rate = 48000;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string project = Directory.CreateTempSubdirectory("ample-keys-volume-").FullName;
    private readonly StudioLevel level = StudioLevel.OwnKeys();

    public KeysVolumeTests() => File.WriteAllBytes(Path.Combine(project, "plain.sf2"), Sf2Songs.Plain());

    public void Dispose() => Directory.Delete(project, recursive: true);

    private static float[] Steady(float value, int frames)
    {
        float[] s = new float[frames * 2];
        Array.Fill(s, value);
        return s;
    }

    [Theory]
    [InlineData(-6, 0.0501187)]   // 0.1 x 10^(-6/20)
    [InlineData(12, 0.3981072)]   // 0.1 x 10^(12/20): under the ceiling
    [InlineData(-36, 0.0015849)]
    public void A_sample_is_multiplied_by_the_decibels(double db, double expected)
    {
        level.Set(db);
        KeysGain gain = new(Rate, level);
        float[] s = Steady(0.1f, 100);
        gain.Apply(s, 2);
        Assert.All(s, v => Assert.Equal(expected, v, 6));
    }

    [Fact]
    public void At_zero_nothing_changes_also_above_the_ceiling()
    {
        KeysGain gain = new(Rate, level);
        float[] s = [0.3f, -1.7f, 1f, 0.95f];
        gain.Apply(s, 2);
        Assert.Equal([0.3f, -1.7f, 1f, 0.95f], s);
    }

    [Fact]
    public void A_turn_from_end_to_end_glides()
    {
        level.Set(12);
        KeysGain gain = new(Rate, level);
        level.Set(-36);
        float[] s = Steady(0.1f, 4800);
        gain.Apply(s, 2);
        // 10 ms: 1/480 of what is left in a frame, so the first step is the largest: 0.3965 / 480 = 0.000826
        float most = 0;
        for (int i = 2; i < s.Length; i += 2) most = Math.Max(most, Math.Abs(s[i] - s[i - 2]));
        Assert.InRange(most, 0.0007f, 0.00083f);
        Assert.Equal(0.0015849, s[^1], 4);   // there after 100 ms
        Assert.True(s[960] > 0.12f, "it is on its way after 10 ms, not there");
    }

    [Fact]
    public void Twelve_decibels_up_never_passes_full_scale_and_keeps_its_shape()
    {
        level.Set(12);
        KeysGain gain = new(Rate, level);
        float[] s = [0.2f, 0.2f, 0.3f, 0.3f, 0.6f, 0.6f, 1f, 1f, -1f, -1f];
        gain.Apply(s, 2);
        Assert.Equal(0.796214, s[0], 5);   // under 0.9: only the gain
        Assert.True(s[0] < s[2] && s[2] < s[4] && s[4] < s[6] && s[6] < 1, string.Join(' ', s));   // a hard clip would make them equal
        Assert.Equal(-s[6], s[8]);
    }

    [Fact]
    public void Nothing_is_allocated()
    {
        KeysGain gain = new(Rate, level);
        float[] s = Steady(0.1f, 480);
        gain.Apply(s, 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            level.Set(i % 12);
            gain.Apply(s, 2);
            gain.Apply(s.AsSpan(0, 480), s.AsSpan(480));
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_value_out_of_range_goes_to_the_end_and_no_number_is_refused()
    {
        int told = 0;
        level.Changed += () => told++;
        level.Set(40);
        level.Set(12);
        level.Set(double.NaN);
        Assert.Equal((12.0, 1.0, "+12 dB", 1), (level.Value, level.Place, level.Text, told));
        level.SetPlace(0.75);
        Assert.Equal((0.0, "0 dB", 1f), (level.Value, level.Text, level.Factor));
        level.Turn(-3);
        Assert.Equal("-1.5 dB", level.Text);
        PlaybackSettings settings = new() { KeysVolumeDb = -90 };
        settings.Normalize();
        Assert.Equal(-36, settings.KeysVolumeDb);
    }

    [Fact]
    public void A_mapping_of_a_volume_is_kept_with_the_person_and_read_back()
    {
        LearnTarget target = LearnTarget.OfLevel("keysVolume")!;
        Assert.Equal((LearnScope.Global, LearnShape.Knob, "Keys volume"), (target.Item.Scope, target.Item.Shape, target.Label));
        KnobLearnState state = new();
        Assert.True(state.Put("1:21", new MidiMapping(target)));
        Assert.True(state.Put("1:22", new MidiMapping(LearnTarget.OfLevel("studioVolume")!)));
        KnobLearnState read = new();
        read.Load(state.Serialize());
        Assert.Equal(["level:keysVolume", "level:studioVolume"], read.Mappings.Values.Select(m => m.Target.Key));
        PresetMapping preset = MappingsPanel.PresetOf("1:21", new MidiMapping(target));
        (MappingPreset? again, _) = MidiPresets.ReadMappings(MidiPresets.Write(new MappingPreset("p", string.Empty, [preset])));
        Assert.Equal("keysVolume", Assert.Single(again!.Mappings).Level);
        Assert.Null(LearnTarget.OfLevel("other"));
    }

    private sealed class Song : IAudioVoice
    {
        public string Name => "song";

        public bool Render(Span<float> interleaved, int frames)
        {
            foreach (ref float s in interleaved) s += 0.25f;
            return true;
        }
    }

    private static float Loudest(IWaveProvider device, StudioAudioOutput output, int buffers)
    {
        byte[] bytes = new byte[480 * 2 * 4];
        float most = 0;
        for (int i = 0; i < buffers; i++)
        {
            Assert.Equal(bytes.Length, device.Read(bytes, 0, bytes.Length));
            most = Math.Max(most, output.Peak);
        }

        return most;
    }

    [Fact]
    public async Task The_keys_and_Play_take_follow_it_and_the_song_does_not()
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\ngm lead {\n  file plain.sf2\n  program 5\n}\n", Spec, new ParseOptions { RequireProjectLine = false });
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(Rate, 2));
        using LiveInstruments live = new(output, Spec) { Volume = level };
        InputRouter router = new();
        ILiveInstrument keys = live.ForSong(LiveTarget.Melody, doc, Spec, project, "lead", 0)!;
        router.SetSounds(keys, "lead", null, null);
        await live.Effects;

        float Struck(Action<int> play)
        {
            play(90);
            float most = Loudest(device, output, 30);
            play(0);
            Assert.True(Loudest(device, output, 60) >= 0);
            Assert.Equal(0f, output.Peak);
            return most;
        }

        void Key(int velocity) => router.Hear(new LiveMidiMessage(
            "keys", velocity > 0 ? LiveMidiKind.NoteOn : LiveMidiKind.NoteOff, 1, 60, velocity, Stopwatch.GetTimestamp()));
        void Take(int velocity) => router.Audition(LiveTarget.Melody, 60, velocity);

        float played = Struck(Key), heard = Struck(Take);
        Assert.True(played > 0.05f);
        Assert.Equal(played, heard, 5);   // Play take sounds at the level the keys had
        level.Set(-12);
        Loudest(device, output, 20);
        Assert.Equal(played * 0.2511886, Struck(Key), 4);
        Assert.Equal(played * 0.2511886, Struck(Take), 4);
        output.Add(new Song());
        Assert.Equal(0.25f, Loudest(device, output, 5));
    }

    // the keys play before a song is open: there is no project folder then
    [Fact]
    public void A_pack_is_found_without_a_project()
    {
        string file = Path.Combine(project, "audio-packs", "licensed", "x", "x.sf2");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, [1]);
        Assert.Equal(file, Ample.Audio.IO.AmpleHome.LookupPackFile(project, null, string.Empty, "licensed/x/x.sf2").Path);
    }

    [Fact]
    public async Task The_block_Keep_writes_is_as_loud_as_the_keys_whatever_its_notes()
    {
        LiveSoundFontChoice choice = new("plain.sf2", 0, 5, false);
        LiveSoundFont keys = LiveSoundFont.Load(choice, Spec.Templates["gm"], project, Rate, Rate)!;
        keys.NoteOn(1, 60, 90, 0);
        float[] sound = new float[Rate * 2];
        for (int at = 0; at < Rate; at += 480) keys.Render(sound.AsSpan(at * 2, 960), 480, 2, at + 480);
        double live = sound.Max(Math.Abs);

        BlockNode block = new() { Type = "gm", Name = "g" };
        foreach ((string name, string value) in LevelsTable.BlockOf(choice, keys.RawGain)) block.Parameters.Add(new Parameter(name, value, 0));
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(
            "{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":2,\"velocity\":90},{\"bar\":1,\"pitch\":60,\"beat\":3,\"beats\":1,\"velocity\":30}]}");
        RenderRequest request = new(block, Spec.Templates["gm"], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["notes"] = notes }, 0, project);
        byte[] wav = (await BuiltInRenderers.All.Single(r => r.BlockType == "gm").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        short[] take = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(wav.AsSpan(44)).ToArray();
        double built = take.Max(v => Math.Abs((double)v)) / 32768;
        Assert.InRange(20 * Math.Log10(built / live), -0.05, 0.05);
    }

    [Fact]
    public void A_value_that_makes_no_sound_leaves_the_keys_the_sound_they_have()
    {
        static AmpleDocument Of(string file) => Parser.Parse(
            $"composition \"t\" {{ ample 1 tempo 120 master-seed 1 }}\n\ngm lead {{\n  file {file}\n  program 5\n}}\n", Spec, new ParseOptions { RequireProjectLine = false });
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(Rate, 2));
        using LiveInstruments live = new(output, Spec) { Volume = level };
        string Now() => live.SoundOf(LiveTarget.Melody) + "/" + (live.InsteadOf(LiveTarget.Melody).Length > 0 ? "why" : "ok");
        ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Of("plain.sf2"), Spec, project, "lead", 124)!;
        Assert.Equal("lead/ok", Now());
        Assert.Same(keys, live.ForSong(LiveTarget.Melody, Of("gone.sf2"), Spec, project, "lead", 124));
        Assert.Equal("lead/why", Now());
        keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
        Assert.True(Loudest(device, output, 20) > 0.05f);
        live.ForSong(LiveTarget.Melody, Of("plain.sf2"), Spec, project, "lead", 124);
        Assert.Equal("lead/ok", Now());
        live.ForSong(LiveTarget.Melody, Of("plain.sf2"), Spec, project, null, 124);   // the person lets the block go
        Assert.NotEqual("lead", live.SoundOf(LiveTarget.Melody));
    }

    // the song runs at 44.1 kHz and the output at 48: the resampler of the chain that goes still holds frames when the next one starts
    [Fact]
    public async Task Effects_that_change_under_a_held_key_do_not_double_it()
    {
        AmpleDocument doc = Parser.Parse(
            "composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\ngm lead {\n  file plain.sf2\n  program 5\n}\n", Spec, new ParseOptions { RequireProjectLine = false });
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(Rate, 2));
        using LiveInstruments live = new(output, Spec) { Volume = level };
        ILiveInstrument keys = live.ForSong(LiveTarget.Melody, doc, Spec, project, "lead", 0)!;
        await live.Effects;
        keys.NoteOn(1, 60, 90, Stopwatch.GetTimestamp());
        Loudest(device, output, 10);
        float steady = Loudest(device, output, 5);
        for (int change = 0; change < 4; change++)
        {
            live.UseSettings(new PlaybackSettings { LiveEffects = change % 2 == 0 ? LiveEffectChoices.All : LiveEffectChoices.Fast, LiveLatency = LiveLatencyChoices.Safe });
            await live.Effects;
            for (int i = 0; i < 5; i++) Assert.InRange(Loudest(device, output, 1), steady * 0.9f, steady * 1.15f);   // it was 2.06; the two resamplers meet without a fade
        }
    }

    public static TheoryData<string> Kits() => [.. DrumKits.VoiceKits];

    // a drum-voice block has a level for its notes that is not the one of its pattern: 26000 of 32768 at velocity 127, without the level of the kit
    [Theory]
    [MemberData(nameof(Kits))]
    public async Task A_drum_voice_block_is_as_loud_under_the_pads_as_in_the_build(string kit)
    {
        AmpleDocument doc = Parser.Parse(
            $"composition \"t\" {{ ample 4 tempo 120 master-seed 1 }}\n\ndrum-voice d {{\n  kit {kit}\n}}\n", Spec, new ParseOptions { RequireProjectLine = false });
        BlockNode block = doc.Blocks.Single(b => b.Name == "d");
        LiveEngine live = LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, "d", 0), new LiveSource(doc, Spec, project, Rate))!;
        foreach ((int pitch, int velocity) in new[] { (36, 127), (38, 90), (42, 40) })
        {
            float[] sound = new float[Rate];
            long now = Stopwatch.GetTimestamp();
            live.NoteOn(10, pitch, velocity, now);
            for (int at = 0; at < Rate / 2; at += 480) live.Render(sound.AsSpan(at * 2, 960), 480, 2, now + ((at + 480L) * Stopwatch.Frequency / Rate));
            live.AllOff(now + Stopwatch.Frequency);
            live.Render(new float[Rate * 2], Rate, 2, now + (2 * Stopwatch.Frequency));
            byte[] notes = System.Text.Encoding.UTF8.GetBytes($"{{\"notes\":[{{\"bar\":1,\"pitch\":{pitch},\"beat\":0,\"beats\":1,\"velocity\":{velocity}}}]}}");
            RenderRequest request = new(block, Spec.Templates["drum-voice"], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, new Dictionary<string, byte[]> { ["notes"] = notes },
                Ample.Engine.Engine.BuildEngine.RenderSeed(doc, block), project)
            {
                AmpleVersion = 2,
            };
            byte[] wav = (await BuiltInRenderers.All.Single(r => r.BlockType == "drum-voice").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
            double built = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(wav.AsSpan(44)).ToArray().Max(v => Math.Abs((double)v)) / 32768;
            double off = 20 * Math.Log10(sound.Max(Math.Abs) / built);
            Assert.True(Math.Abs(off) < 0.2, $"{kit} note {pitch} at {velocity}: live is {off:0.00} dB from the build");
        }
    }

    // the loudest note of a take with level auto is at -6 dB: with a second note beside it the first one is softer, live too
    [Fact]
    public async Task The_keys_follow_the_level_of_a_block_whose_notes_changed()
    {
        using StudioSession session = await StudioSession.OpenAsync(Path.Combine(project, "p"), global::Ample.Testing.RepoRoot.Folder);
        File.WriteAllBytes(Path.Combine(session.ProjectRoot, "plain.sf2"), Sf2Songs.Plain());
        static string Text(string more) => "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:90" + more
            + "\n}\n\ngm lead {\n  file plain.sf2\n  program 5\n  from tune.notes -> notes\n}\n";
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        IWaveProvider device = output.AttachForTests(new AudioMix(Rate, 2));
        using LiveInstruments live = new(output, Spec) { Volume = level };
        async Task<float> Of(string text)
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, session.Parse(text), Spec, session.ProjectRoot, "lead", 0, session, session.FirstSong, text)!;
            await live.Effects;
            await live.Levels;
            Loudest(device, output, 20);
            keys.NoteOn(1, 60, 90, Stopwatch.GetTimestamp());
            float most = Loudest(device, output, 30);
            keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
            Loudest(device, output, 60);
            return most;
        }

        float alone = await Of(Text(string.Empty)), beside = await Of(Text(" 1:0:1:60:127 1:0:1:67:127"));
        Assert.InRange(alone, 0.49f, 0.52f);   // -6 dB is 0.501; the output runs at another rate than the song, so a peak can lie between two samples
        Assert.InRange(beside, 0.05f, 0.35f);
        Assert.Equal(alone, await Of(Text(string.Empty)), 3);
    }

    [Fact]
    public void An_even_sound_has_the_loudness_it_is_given()
    {
        LiveSoundFont even = LiveSoundFont.Load(new LiveSoundFontChoice("plain.sf2", 0, 5, false, Even: true), Spec.Templates["gm"], project, Rate, Rate)!;
        LevelsTable.Heard heard = LevelsTable.Play(even, SoundLevel.Notes, Rate);
        Assert.True(heard.Peak < -6 + 0.05);
        if (heard.Peak < -6.05) Assert.Equal(LiveSoundFont.EvenLufs, heard.Lufs!.Value, 1);   // else the peak holds it
    }

    [Fact]
    public void The_own_sound_and_the_kit_are_even_by_default_and_a_block_of_the_song_is_not()
    {
        Assert.True(LiveSounds.Own(5).Font!.Even);
        Assert.True(LiveSounds.Kit().Font!.Even);
        AmpleDocument doc = Parser.Parse("gm lead {\n  program 5\n}\n", Spec, new ParseOptions());
        Assert.False(LiveSounds.Choose(LiveTarget.Melody, doc, "lead", 0).Font!.Even);   // an instrument block of a song plays as it is written
    }
}
