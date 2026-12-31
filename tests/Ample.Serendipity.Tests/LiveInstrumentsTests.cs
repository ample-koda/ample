using System.Diagnostics;
using System.IO;
using Ample.Audio.Live;
using Ample.Core.Tests.Instruments;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>M25 LK1 and LK3: which sound the keys and the pads get, and the sounds on the output. The output has no device: the test reads the mix as the device does.</summary>
public sealed class LiveInstrumentsTests : IDisposable
{
    private const int Rate = 48000;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string project = Directory.CreateTempSubdirectory("ample-live-").FullName;

    public LiveInstrumentsTests()
    {
        File.WriteAllBytes(Path.Combine(project, "plain.sf2"), Sf2Songs.Plain());
        File.WriteAllBytes(Path.Combine(project, "rich.sf2"), Sf2Songs.Rich());
    }

    public void Dispose() => Directory.Delete(project, recursive: true);

    private static AmpleDocument Parse(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 120 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    private const string Song = """
        midi-clip tune at 1 for 1 {
          notes 1:0:1:60:96
        }

        transpose up {
          from tune.notes -> notes
          semitones 12
        }

        gm lead {
          from up.notes -> notes
          file plain.sf2
          program 5
          gain -6
        }

        bass low {
          from tune.notes -> notes
        }

        drums beat at 1 for 1 {
          pattern "kick:x..."
        }

        reverb room {
          from lead.audio -> audio
        }

        """;

    [Fact]
    public void A_clip_plays_the_instrument_its_notes_reach_through_the_note_effects()
    {
        AmpleDocument doc = Parse(Song);
        Assert.Equal("lead", LiveSounds.PlayerOf(doc, "up")?.Name);
        Assert.Equal("low", LiveSounds.PlayerOf(doc, "tune")?.Name);   // read by an instrument at once: that one before the effect
        Assert.Equal("low", LiveSounds.PlayerOf(doc, "low")?.Name);
        Assert.Null(LiveSounds.PlayerOf(doc, "nothing"));
        Assert.Null(LiveSounds.PlayerOf(null, "low"));
    }

    // what the panel says about a block that cannot sound
    private string Refused(string blocks, LiveTarget target = LiveTarget.Melody)
    {
        AmpleDocument doc = Parse(blocks);
        string? refused = null;
        LiveSound sound = LiveSounds.Choose(target, doc, "one", 0);
        Assert.Null(Ample.Audio.Streaming.TwinRefusal.Of(() => LiveSounds.Make(sound, new LiveSource(doc, Spec, project, Rate)), why => refused = why));
        string said = LiveSounds.NotMade(sound.Block!, project, refused);
        Assert.DoesNotContain(project, said, StringComparison.OrdinalIgnoreCase);
        return said;
    }

    // Pins: "grand (piano) has no live sound" was all that was said for a pack that is not on this computer
    [Theory]
    [InlineData("piano one {\n  set pack:licensed/no-such-pack/grand\n}\n", "one (piano): the pack licensed/no-such-pack is not installed")]
    [InlineData("bass one {\n  set pack:free/no-such-pack/bass\n}\n", "one (bass): the pack free/no-such-pack is not installed")]
    [InlineData("guitar one {\n  set pack:free/no-such-pack/steel\n}\n", "one (guitar): the pack free/no-such-pack is not installed")]
    [InlineData("sampler one {\n  sfz {\n    file pack:free/no-such-pack/violin/violin.sfz\n  }\n}\n", "one (sampler): the pack free/no-such-pack is not installed")]
    [InlineData("piano one {\n  set samples/none\n}\n", "one (piano): the folder samples/none is not there or has no WAV files")]
    [InlineData("sampler one {\n  file samples/door.wav\n}\n", "one (sampler): the file door.wav is not in the project")]
    [InlineData("sampler one {\n  zone 1 {\n    file samples/door.wav\n  }\n}\n", "one (sampler): the file door.wav is not in the project")]
    public void A_block_whose_samples_are_not_here_says_which(string blocks, string said) => Assert.Equal(said, Refused(blocks));

    [Fact]
    public void A_drum_kit_whose_pack_is_not_here_says_which() =>
        Assert.Equal(
            "one (drums): the pack free/no-such-pack is not installed",
            Refused("drums one {\n  kit pack:free/no-such-pack/kit\n  pattern \"kick:x...\"\n}\n", LiveTarget.Drums));

    // Pins: the keys went on with the sound that stood in for the piano after its pack came, until another block was chosen
    [Fact]
    public void Samples_that_come_make_it_another_sound_without_a_change_of_the_song()
    {
        BlockNode block = Parse("piano one {\n  set pack:free/late-pack/grand\n}\n").Blocks[0];
        string before = LiveInstruments.LackOf(block, project);
        Assert.Equal(before, LiveInstruments.LackOf(block, project));
        string folder = Path.Combine(project, "audio-packs", "free", "late-pack", "grand");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "c4.wav"), new byte[44]);
        Assert.NotEqual(before, LiveInstruments.LackOf(block, project));
        Assert.Equal(string.Empty, LiveInstruments.LackOf(block, project));
    }

    [Fact]
    public void A_pack_that_is_here_without_the_set_is_not_called_missing()
    {
        string packs = Path.Combine(project, "audio-packs");   // a pack folder of the project
        Directory.CreateDirectory(Path.Combine(packs, "free", "small-pack", "other"));
        Assert.Equal("one (piano): the pack free/small-pack has no grand", Refused("piano one {\n  set pack:free/small-pack/grand\n}\n"));
    }

    [Fact]
    public void The_keys_get_the_chosen_block_or_the_own_sound_with_the_reason()
    {
        AmpleDocument doc = Parse(Song);
        LiveSound lead = LiveSounds.Choose(LiveTarget.Melody, doc, "lead", 0);
        Assert.Equal(new LiveSoundFontChoice("plain.sf2", 0, 5, false, "-6"), lead.Font);
        Assert.Equal("low", LiveSounds.Choose(LiveTarget.Melody, doc, "low", 0).Block?.Name);
        Assert.Equal("beat", LiveSounds.Choose(LiveTarget.Melody, doc, "beat", 0).Block?.Name);

        LiveSound none = LiveSounds.Choose(LiveTarget.Melody, doc, null, 40);
        Assert.Equal((null, 40, string.Empty), (none.Block, none.Font!.Program, none.Instead));
        LiveSound room = LiveSounds.Choose(LiveTarget.Melody, doc, "room", 40);
        Assert.Equal((null, 40, "room (reverb) is no instrument"), (room.Block, room.Font!.Program, room.Instead));
    }

    [Fact]
    public void Every_instrument_template_is_played_as_itself()
    {
        // the sources play a file or make sound on their own: they have no notes. A new instrument must be added to LiveSounds.Played (and LiveMakers) or here
        HashSet<string> noNotes = ["silence", "click", "ambience", "import-audio"];
        string[] missing = [.. Ample.Audio.Streaming.StreamingInstruments.Types.Where(t => !noNotes.Contains(t) && !LiveSounds.Played.Contains(t))];
        Assert.Empty(missing);
    }

    [Fact]
    public void The_pads_get_the_drums_of_the_song_else_the_general_midi_kit()
    {
        AmpleDocument doc = Parse(Song);
        Assert.Equal("beat", LiveSounds.Choose(LiveTarget.Drums, doc, "lead", 0).Block?.Name);
        LiveSound kit = LiveSounds.Choose(LiveTarget.Drums, Parse("bass low {\n}\n"), "low", 0);
        Assert.Equal((null, true), (kit.Block, kit.Font!.Drum));
        Assert.Equal(kit, LiveSounds.Choose(LiveTarget.Drums, null, null, 0));

        AmpleDocument two = Parse("drums one {\n  pattern \"kick:x...\"\n}\n\ngm fonts {\n  file rich.sf2\n  channel 9\n}\n");
        Assert.Equal("one", LiveSounds.Choose(LiveTarget.Drums, two, null, 0).Block?.Name);
        Assert.Equal("fonts", LiveSounds.Choose(LiveTarget.Drums, two, "fonts", 0).Block?.Name);   // the chosen one goes first
    }

    [Fact]
    public void A_change_that_is_not_in_the_sound_keeps_the_key()
    {
        string Key(string text, string block)
        {
            AmpleDocument doc = Parse(text);
            return LiveSounds.KeyOf(LiveSounds.Choose(LiveTarget.Melody, doc, block, 0), null, doc, project, Rate);
        }

        string moved = Song.Replace("notes 1:0:1:60:96", "notes 1:0:1:62:96", StringComparison.Ordinal);
        string cut = Song.Replace("kick:x...", "kick:x.x.", StringComparison.Ordinal);
        Assert.Equal(Key(Song, "low"), Key(moved, "low"));
        Assert.Equal(Key(Song, "lead"), Key(cut, "lead"));
        Assert.NotEqual(Key(Song, "beat"), Key(cut, "beat"));
        Assert.NotEqual(Key(Song, "lead"), Key(Song.Replace("gain -6", "gain -3", StringComparison.Ordinal), "lead"));
    }

    // a sampler with sections has no live notes of its own; the macro only plays by hand since M25
    [Theory]
    [InlineData("bass low {\n}\n", "low", typeof(LiveTwin))]
    [InlineData("piano keys {\n}\n", "keys", typeof(LiveTwin))]
    [InlineData("synth pad {\n}\n", "pad", typeof(LiveTwin))]
    [InlineData("macro mac {\n}\n", "mac", typeof(LiveTwin))]
    [InlineData("modal bell {\n}\n", "bell", typeof(LiveTwin))]
    [InlineData("modal bell {\n  voices 8\n}\n", "bell", typeof(LiveTwin))]
    [InlineData("mda-epiano rhodes {\n}\n", "rhodes", typeof(LiveTwin))]
    [InlineData("opl chip {\n}\n", "chip", typeof(LiveTwin))]
    [InlineData("sampler one {\n  file tone.wav\n}\n", "one", typeof(LiveTwin))]
    [InlineData("speech words {\n  text \"one two\"\n}\n", "words", typeof(LiveTakes))]
    [InlineData("delay-llama lama {\n}\n", "lama", typeof(LiveLlama))]
    [InlineData("drums beat {\n  pattern \"kick:x...\"\n}\n", "beat", typeof(LiveKit))]
    public void A_block_plays_live_as_itself_and_is_silent_until_a_key_goes_down(string text, string block, Type kind)
    {
        Tone(Path.Combine(project, "tone.wav"));
        AmpleDocument doc = AmpleVersions.ForBuild(Parse(text));
        LiveSound sound = LiveSounds.Choose(LiveTarget.Melody, doc, block, 0);
        LiveEngine? made = LiveSounds.Make(sound, new LiveSource(doc, Spec, project, 44100));
        Assert.IsType(kind, made);
        float[] buffer = new float[882];
        for (int i = 0; i < 20; i++) made!.Render(buffer, 441, 2, Stopwatch.GetTimestamp());
        Assert.All(buffer, v => Assert.Equal(0f, v));   // the song's own notes are not in it
        Assert.False(made!.Busy);
        (made as IDisposable)?.Dispose();
    }

    // the snare of the kit before kits rings for three steps: at 120 a bar is 88200 frames and a step 5512.5, so 16537; its levels are velocities, x is 100
    [Fact]
    public void The_kit_before_kits_rings_as_long_as_its_steps_and_reads_its_own_levels()
    {
        AmpleDocument doc = AmpleVersions.ForBuild(Parse("drums beat {\n  pattern \"snare:x...\"\n}\n"));
        LiveKit kit = Assert.IsType<LiveKit>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, null, 0), new LiveSource(doc, Spec, project, 44100)));
        LiveKitVoice snare = kit.Voices.Single(v => v.Name == "snare");
        Assert.InRange(snare.Hits[^1].Left.Length, 16400, 16540);
        Assert.Equal([22, 44, 66, 88, 127], snare.Velocities);
    }

    private static LiveTwin TrackerOf(string gain, string root)
    {
        string music = string.Join('\n', TrackerStarter.Lines("t").Select(l => "    " + l));
        AmpleDocument doc = AmpleVersions.ForBuild(Parser.Parse(
            "composition \"t\" { ample 4 tempo 120 master-seed 1 }\n\ntracker bells at 1 for 1 {\n" + gain + "  source {\n" + music + "\n  }\n}\n", Spec, new ParseOptions()));
        return Assert.IsType<LiveTwin>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Melody, doc, "bells", 0), new LiveSource(doc, Spec, root, 44100)));
    }

    // the starter has a note on its first row: it is not heard. A key plays its instrument, 6 dB lower with gain -6
    [Fact]
    public void A_tracker_plays_its_instrument_under_the_keys_and_not_its_music()
    {
        double Heard(string gain)
        {
            using LiveTwin keys = TrackerOf(gain, project);
            double most = 0;
            double Loudest(int buffers)
            {
                float[] sound = new float[882];
                for (int i = 0; i < buffers; i++)
                {
                    Array.Clear(sound);
                    keys.Render(sound, 441, 2, Stopwatch.GetTimestamp());
                    most = Math.Max(most, sound.Max(Math.Abs));
                }

                return most;
            }

            Assert.Equal(0, Loudest(20));
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            Assert.True(SpinWait.SpinUntil(() => Loudest(1) > 0, TimeSpan.FromSeconds(20)));   // the thread of the sound passes the note on
            return Loudest(20);
        }

        double full = Heard(string.Empty);
        Assert.InRange(full, 0.001, 1.5);
        Assert.InRange(20 * Math.Log10(Heard("  gain -6 dB\n") / full), -6.5, -5.5);
    }

    // the song says only the name of the module: without its content in the key the keys went on with the one of before
    [Fact]
    public void A_module_that_is_saved_again_is_another_sound_under_the_keys()
    {
        AmpleDocument doc = Parse("tracker bells {\n  file bells.ampletracker\n}\n\nsequencer steps {\n}\n\nbass low {\n}\n");
        BlockNode Block(string name) => doc.Blocks.First(b => b.Name == name);
        string file = Path.Combine(project, "bells.ampletracker"), music = string.Join('\n', TrackerStarter.Lines("t")) + "\n";
        File.WriteAllText(file, music);
        string before = LiveInstruments.ExtraOf(Block("bells"), project, null);
        Assert.Contains("bells.ampletracker", before, StringComparison.Ordinal);
        Assert.Equal(before, LiveInstruments.ExtraOf(Block("bells"), project, "2"));   // a tracker has no channel to choose
        File.WriteAllText(file, music + "# another\n");
        Assert.NotEqual(before, LiveInstruments.ExtraOf(Block("bells"), project, null));
        Assert.Equal("2", LiveInstruments.ExtraOf(Block("steps"), project, "2"));
        Assert.Equal(string.Empty, LiveInstruments.ExtraOf(Block("low"), project, "2"));
    }

    private static void Tone(string path)
    {
        using WaveFileWriter wav = new(path, new WaveFormat(44100, 16, 1));
        for (int i = 0; i < 44100; i++) wav.WriteSample((float)(0.5 * Math.Sin(2 * Math.PI * 261.63 * i / 44100)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Without_a_pack_there_is_a_built_in_sound(bool drums)
    {
        LiveEngine? made = LiveSounds.BuiltIn(drums, Spec, Rate);
        Assert.NotNull(made);
        (made as IDisposable)?.Dispose();
    }

    private void Flat(string name, int frames)
    {
        string path = Path.Combine(project, "samples", "kit", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using WaveFileWriter wav = new(path, new WaveFormat(44100, 16, 1));
        for (int i = 0; i < frames; i++) wav.WriteSample(0.5f);
    }

    // the kit of the engine test: the closed hat (off_by 1) cuts the open one (group 1), which rings for 20000 frames; the kick is in no group
    [Fact]
    public void An_sfz_kit_keeps_its_choke_groups_on_the_pads()
    {
        Flat("hatopen.wav", 20000);
        Flat("hatclosed.wav", 100);
        Flat("kick.wav", 20000);
        File.WriteAllText(
            Path.Combine(project, "samples", "kit.sfz"),
            "<region> sample=kit/hatopen.wav key=46 group=1\n<region> sample=kit/hatclosed.wav key=44 off_by=1\n<region> sample=kit/kick.wav key=36\n");
        AmpleDocument doc = AmpleVersions.ForBuild(Parse("drums beat {\n  kit samples/kit.sfz\n  pattern \"kick:x...\"\n}\n"));
        LiveKit kit = Assert.IsType<LiveKit>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, null, 0), new LiveSource(doc, Spec, project, 44100)));
        long time = Stopwatch.GetTimestamp(), buffer = Stopwatch.Frequency / 100;
        int After(params int[] pads)
        {
            foreach (int pad in pads) kit.NoteOn(10, pad, 127, time);
            float[] sound = new float[882];
            for (int i = 0; i < 3; i++)
            {
                time += buffer;
                kit.Render(sound, 441, 2, time);
            }

            return kit.Sounding;
        }

        Assert.Equal(2, After(36, 46));
        Assert.Equal(1, After(44));   // the closed hat is over after 100 frames, the open one is cut: the kick rings on
    }

    // 5000 frames of a bar of 2000 frames and 4 beats: two whole bars and half of one, tied
    [Fact]
    public void A_long_note_is_written_as_tied_pieces()
    {
        string text = System.Text.Encoding.UTF8.GetString(LiveMakers.OneNote(60, 90, 5000, 2000, 4));
        using System.Text.Json.JsonDocument read = System.Text.Json.JsonDocument.Parse(text);
        (int Bar, decimal Beats, bool Tie)[] pieces = [.. read.RootElement.GetProperty("notes").EnumerateArray()
            .Select(n => (n.GetProperty("bar").GetInt32(), n.GetProperty("beats").GetDecimal(), n.GetProperty("tie").GetBoolean()))];
        Assert.Equal([(1, 4m, false), (2, 4m, true), (3, 2m, true)], pieces);
    }

    private static void Pull(IWaveProvider device, int frames = 480)
    {
        byte[] bytes = new byte[frames * 2 * 4];
        Assert.Equal(bytes.Length, device.Read(bytes, 0, bytes.Length));
    }

    // the choice "safe" opens nothing here: the mix of the test stands for the open device
    private static (StudioAudioOutput Output, IWaveProvider Device) Opened()
    {
        StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        return (output, output.AttachForTests(new AudioMix(Rate, 2)));
    }

    [Fact]
    public void A_cold_chord_of_ten_sounds_and_a_song_edit_elsewhere_keeps_it()
    {
        (StudioAudioOutput output, IWaveProvider device) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse(Song), Spec, project, "lead", 0)!;
            for (int i = 0; i < 10; i++) keys.NoteOn(1, 50 + i, 100, Stopwatch.GetTimestamp());
            Pull(device);
            Pull(device);
            Assert.Equal(10, live.SoundingOf(LiveTarget.Melody));
            Assert.Equal("lead", live.SoundOf(LiveTarget.Melody));

            string moved = Song.Replace("notes 1:0:1:60:96", "notes 1:0:1:62:96", StringComparison.Ordinal);
            Assert.Same(keys, live.ForSong(LiveTarget.Melody, Parse(moved), Spec, project, "lead", 0));
            Pull(device);
            Assert.Equal(10, live.SoundingOf(LiveTarget.Melody));
            live.AllNotesOff();
            for (int i = 0; i < 5; i++) Pull(device);
            Assert.Equal(0, live.SoundingOf(LiveTarget.Melody));
        }
    }

    [Fact]
    public void The_first_choice_can_be_an_instrument_without_notes_that_plays_later_in_the_song()
    {
        (StudioAudioOutput output, IWaveProvider device) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            string text = Song + "\nsynth riff at 17 for 20 {\n  osc 1 {\n    wave saw\n  }\n}\n";
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse(text), Spec, project, "riff", 0)!;
            Assert.Equal("riff", live.SoundOf(LiveTarget.Melody));
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            // the thread of the synth makes the note and passes it on
            Assert.True(SpinWait.SpinUntil(
                () =>
                {
                    Pull(device);
                    return output.Peak > 0;
                },
                TimeSpan.FromSeconds(20)));
        }
    }

    [Fact]
    public async Task Silence_at_once_puts_a_new_sound_under_the_same_keys()
    {
        (StudioAudioOutput output, IWaveProvider device) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse(Song), Spec, project, "lead", 0)!;
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            Pull(device);
            Pull(device);
            Assert.True(output.Peak > 0);
            keys.AllSoundOff();
            await live.Effects;
            for (int i = 0; i < 4; i++) Pull(device);
            Assert.Equal(0f, output.Peak);
            Assert.Equal("lead", live.SoundOf(LiveTarget.Melody));
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            Pull(device);
            Pull(device);
            Assert.True(output.Peak > 0);
        }
    }

    [Fact]
    public void Another_block_comes_behind_the_same_instrument_and_the_note_of_the_old_one_ends()
    {
        AmpleDocument doc = Parse("gm one {\n  file plain.sf2\n  program 5\n}\n\ngm two {\n  file rich.sf2\n  program 5\n}\n");
        (StudioAudioOutput output, IWaveProvider device) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, doc, Spec, project, "one", 0)!;
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            Pull(device);
            Pull(device);
            Assert.True(output.Peak > 0);
            Assert.Same(keys, live.ForSong(LiveTarget.Melody, doc, Spec, project, "two", 0));
            Assert.Equal("two", live.SoundOf(LiveTarget.Melody));
            for (int i = 0; i < 20; i++) Pull(device);   // 200 ms: the release of the old note is 10 ms
            Assert.Equal(0f, output.Peak);
        }
    }

    [Fact]
    public void Stop_takes_the_sounds_out_and_closes_an_output_nothing_else_uses()
    {
        (StudioAudioOutput output, _) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse(Song), Spec, project, "lead", 0)!;
            Assert.True(output.IsLive);
            live.Stop();
            Assert.False(output.IsLive);
            Assert.Equal(0, output.SampleRate);
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());   // what the router still holds is silent, not broken
            Assert.Equal(0, live.SoundingOf(LiveTarget.Melody));
        }
    }

    [Fact]
    public void The_calls_of_a_key_allocate_nothing()
    {
        (StudioAudioOutput output, IWaveProvider device) = Opened();
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse(Song), Spec, project, "lead", 0)!;
            void Touch()
            {
                keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
                keys.Bend(1, 1);
                keys.Control(1, 1, 3);
                keys.Pressure(1, 60, 4);
                keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
                keys.AllNotesOff();
            }

            for (int i = 0; i < 20; i++) Touch();
            Pull(device);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 20; i++) Touch();
            Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }

    private sealed class SongVoice : IAudioVoice
    {
        public string Name => "song";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    [Fact]
    public void A_song_in_the_mix_is_not_only_live()
    {
        AudioMix mix = new(Rate, 2);
        Assert.True(mix.OnlyLive);
        LiveSoundFont font = LiveSoundFont.Load(new LiveSoundFontChoice("plain.sf2", 0, 5, false), Spec.Templates["gm"], project, Rate)!;
        mix.Add(new LiveVoice(font, Rate, 2, "keys"));
        Assert.True(mix.OnlyLive);
        SongVoice song = new();
        mix.Add(song);
        Assert.False(mix.OnlyLive);
        mix.Remove(song);
        Assert.True(mix.OnlyLive);
    }
}
