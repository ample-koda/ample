using System.IO;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A sound file on a pad: how it comes into the project, that the live kit plays it on its note, and how the pad looks. No window and no port.</summary>
public sealed class PadSoundTests : IDisposable
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string project = Directory.CreateTempSubdirectory("ample-pads-").FullName, outside = Directory.CreateTempSubdirectory("ample-out-").FullName;

    public void Dispose()
    {
        Directory.Delete(project, recursive: true);
        Directory.Delete(outside, recursive: true);
    }

    [Theory]
    [InlineData("Door Slam (2).wav", "door-slam-2")]
    [InlineData("Één klap.wav", "een-klap")]
    [InlineData("🎹.wav", "sound")]
    [InlineData("c3.wav", "pad-c3")]       // a file named like a note is a pitched sample
    [InlineData("CON.wav", "pad-con")]     // a device of Windows
    [InlineData("a_v2.wav", "a-v2")]       // no velocity layer
    public void A_name_from_outside_becomes_one_a_song_can_hold(string file, string name) =>
        Assert.Equal(name, PadSoundFile.Plain(Path.GetFileNameWithoutExtension(file), "sound"));

    [Fact]
    public void The_file_is_copied_once_and_another_one_of_that_name_gets_a_number()
    {
        string first = Sound("Clap.wav", 1000), second = Path.Combine(outside, "other", "clap.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        Write(second, 2000, 5000);
        Assert.Equal(("samples/beat-pads", "clap"), Copied("beat", first));
        Assert.Equal(("samples/beat-pads", "clap"), Copied("beat", first));   // the same bytes
        Assert.Equal(("samples/beat-pads", "clap-2"), Copied("beat", second));
        Assert.Equal(File.ReadAllBytes(first), File.ReadAllBytes(Path.Combine(project, "samples", "beat-pads", "clap.wav")));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(project, "samples", "beat-pads")).Length);
        Assert.Equal("samples/my-kit-pads", PadSoundFile.FolderOf("../My/Kit"));
    }

    [Fact]
    public void What_is_no_sound_or_too_long_is_refused_and_nothing_is_written()
    {
        string text = Path.Combine(outside, "song.txt"), broken = Path.Combine(outside, "broken.wav"), longer = Path.Combine(outside, "long.wav");
        File.WriteAllText(text, "x");
        File.WriteAllText(broken, "x");
        Write(longer, (PadSoundFile.MostSeconds + 1) * 8000, 1, 8000);
        Assert.Equal("song.txt is not a sound file.", PadSoundFile.Copy(project, "beat", text).Error);
        Assert.StartsWith("broken.wav was not copied", PadSoundFile.Copy(project, "beat", broken).Error, StringComparison.Ordinal);
        Assert.Equal("long.wav is longer than 60 seconds.", PadSoundFile.Copy(project, "beat", longer).Error);
        Assert.Equal("gone.wav is not there.", PadSoundFile.Copy(project, "beat", Path.Combine(outside, "gone.wav")).Error);
        Assert.False(Directory.Exists(Path.Combine(project, "samples")));
    }

    // code 1 is PCM and 3 is float; an extensible header has them in its sub format
    [Theory]
    [InlineData(0xFFFE, 1, 24, 1, 24)]   // as many programs write 24 bits: the samples stay as they are
    [InlineData(0xFFFE, 3, 32, 2, 32)]
    [InlineData(1, 1, 24, 2, 24)]
    [InlineData(3, 3, 64, 1, 16)]
    public void A_file_the_engine_cannot_read_becomes_one_it_can(int code, int sub, int bits, int channels, int made)
    {
        string path = Path.Combine(outside, "hit.wav");
        File.WriteAllBytes(path, Raw(code, sub, bits, channels, 1000));
        Assert.Equal(("samples/beat-pads", "hit"), Copied("beat", path));
        using WaveFileReader read = new(Path.Combine(project, "samples", "beat-pads", "hit.wav"));
        Assert.NotEqual(WaveFormatEncoding.Extensible, read.WaveFormat.Encoding);
        Assert.Equal((made, channels, 1000), (read.WaveFormat.BitsPerSample, read.WaveFormat.Channels, (int)read.SampleCount));
        Assert.Equal(1000 / 44100.0, PadSoundLength.SecondsOf(project, new PadSound(100, "samples/beat-pads", "hit"))!.Value, 6);
        Assert.Null(PadSoundLength.SecondsOf(project, new PadSound(100, "samples/beat-pads", "gone")));
    }

    [Fact]
    public void Six_channels_are_refused()
    {
        string path = Path.Combine(outside, "six.wav");
        File.WriteAllBytes(path, Raw(0xFFFE, 1, 16, 6, 100));
        Assert.Contains("more than two channels", PadSoundFile.Copy(project, "beat", path).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_pads_are_kept_for_a_song_and_the_older_ones_count_until_a_song_has_its_own()
    {
        string root = Path.Combine(Path.GetTempPath(), "p");
        string older = KitPads.KeyOf(root, null, "beat"), a = KitPads.KeyOf(root, Path.Combine(root, "songs", "a.amplet"), "beat"), b = KitPads.KeyOf(root, Path.Combine(root, "b.amplet"), "beat");
        Assert.Equal((root + "|songs/a.amplet|beat", older), (a, KitPads.OlderKey(a)));
        Assert.Null(KitPads.OlderKey(older));
        MidiSettings settings = new();
        settings.GivePad(older, 36, 39);
        settings.GivePad(a, 40, 100);
        Assert.Equal([(36, 39), (40, 100)], settings.PadsOf(a).OrderBy(p => p.Key).Select(p => (p.Key, p.Value)));
        Assert.Equal([(36, 39)], settings.PadsOf(b).Select(p => (p.Key, p.Value)));   // nothing of song a
        settings.SetPads(a, new Dictionary<int, int>());
        settings.Normalize();
        Assert.Empty(settings.PadsOf(a));   // no pads is a choice too: the older ones do not come back
        Assert.Single(settings.PadsOf(b));
        settings.SetPads(b, new Dictionary<int, int> { [38] = 38 });   // its own note is no choice
        Assert.Empty(settings.PadsOf(b));
        Assert.True(settings.RenameKit(older, KitPads.KeyOf(root, null, "drums")));
    }

    [Fact]
    public void A_sound_that_is_not_there_is_silent_and_said_to_be_missing()
    {
        BlockNode beat = Block("  map \"note-100:samples/b/door\"\n");
        Assert.Equal(("door", KitPads.Missing), (KitPads.NameOf(beat, 100), KitPads.NameOf(beat, 101)));
        Assert.Equal((KitPads.Missing, "--"), (PadLooks.Of(beat, 101, null).Name, PadLooks.Of(beat, 101, null).Cell));
        Assert.Equal(KitPads.Missing, PadLooks.Of(beat, 100, null, _ => false).Name);   // its file is gone
        Assert.False(PadSoundFile.IsThere(project, new PadSound(100, "samples/b", "door")));
        Assert.Equal((null, "note-100"), (new TakeSounds(0).Voice(beat, 101), new TakeSounds(0).Voice(beat, 100)));
    }

    private static BlockNode Block(string lines) => Parser.Parse("composition \"t\" { ample 3 }\n\ndrums beat {\n" + lines + "}\n", Spec, new ParseOptions()).Blocks[0];

    // 20 s of a slow ramp, so a frame says where it is: the first 6 s are in memory, the rest comes from the file
    [Fact]
    public void A_long_sound_plays_whole_under_the_pads_and_is_read_ahead()
    {
        const int rate = 44100, seconds = 20;
        string path = Path.Combine(outside, "long.wav");
        using (WaveFileWriter wav = new(path, new WaveFormat(rate, 16, 1)))
        {
            short[] ramp = [.. Enumerable.Range(0, rate * seconds).Select(i => (short)(1000 + (i / 100)))];
            wav.WriteSamples(ramp, 0, ramp.Length);
        }

        Copied("beat", path);
        AmpleDocument doc = AmpleVersions.ForBuild(Parser.Parse(
            "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\ndrums beat {\n  pattern \"kick:x...\"\n  map \"note-100:samples/beat-pads/long\"\n}\n", Spec, new ParseOptions()));
        using LiveKit kit = Assert.IsType<LiveKit>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, null, 0), new LiveSource(doc, Spec, project, rate)));
        LiveKitVoice voice = kit.Voices.Single(v => v.Name == "note-100");
        Assert.Equal((6 * rate, seconds * rate), (voice.Hits.Single().Left.Length, voice.Tail!.Frames));
        long time = System.Diagnostics.Stopwatch.GetTimestamp(), step = System.Diagnostics.Stopwatch.Frequency / 100;
        kit.NoteOn(10, 100, 127, time);
        float[] sound = new float[882];
        double level = voice.Hits[0].Left[rate] / 32768.0 * voice.Gains[0].Left / 32768.0 / (1000 + (rate / 100));   // how loud the hit is, a second in
        for (int at = 0; at < seconds * 100; at++)
        {
            Array.Clear(sound);
            kit.ReadAhead();   // by hand: the test does not wait for the thread
            kit.Render(sound, 441, 2, time += step);
            // the note falls somewhere in its first buffer: five steps of the ramp
            if (at > 0 && at < (seconds * 100) - 2) Assert.Equal((1000 + (at * 4.41)) * level, sound[0], level * 7);
        }

        for (int i = 0; i < 3; i++) kit.Render(sound, 441, 2, time += step);
        Assert.Equal(0, kit.Sounding);
    }

    // a song without drums: the pad with a file plays it, every other pad the General MIDI kit it had
    [Fact]
    public void Beside_the_files_of_the_pads_every_other_pad_keeps_the_kit_it_had()
    {
        LiveKitVoice door = new("note-100", [127], [([8192, 8192], [8192, 8192])]);
        int[] of = [.. Enumerable.Range(0, 128).Select(i => i == 100 ? 0 : -1)];
        LiveKitVoice kick = new("kick", [127], [([4096, 4096, 4096], [4096, 4096, 4096])]);
        LiveKit files = new([door], of, null, 7, 44100, 44100), others = new([kick], [.. Enumerable.Repeat(0, 128)], null, 7, 44100, 44100);
        using LivePads pads = new(files, others, Enumerable.Range(82, 46));
        float Hit(int note, long at)
        {
            float[] sound = new float[20];
            pads.NoteOn(10, note, 127, at);
            pads.Render(sound, 10, 2, at + 10);
            pads.Render(new float[20], 10, 2, at + 20);
            return sound.Max();
        }

        Assert.Equal((0.25f, 0.125f, 0f), (Hit(100, 100), Hit(36, 120), Hit(101, 140)));   // the buffers follow each other; 101 is a file that is not there
        Assert.Equal(0, pads.Sounding);
    }

    [Fact]
    public void A_take_of_both_goes_into_the_song_in_two_parts()
    {
        BlockNode own = Parser.Parse(PadSong, Spec, new ParseOptions()).Blocks[0];
        Assert.True(PadSoundEdits.IsOwnOnly(own));
        Assert.Equal((GmDrums.NameOf(37), "door", KitPads.Missing), (KitPads.NameOf(own, 37), KitPads.NameOf(own, 100), KitPads.NameOf(own, 101)));
        AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions());
        KeptPart take = new(LiveTarget.Drums, "pads", [new KeptNote(0, 0.5, 36, 100), new KeptNote(1, 0.5, 100, 127), new KeptNote(2, 0.5, 101, 90)], [], 0, 4, false);
        TakeSounds sounds = new(0) { Font = s => new TakeFont("General MIDI kit", s.Font!.File, 0, 0, s.Font.Drum, 3) };
        IReadOnlyList<KeptPart> parts = TakeWriter.Split(Parse(PadSong), [take], sounds);
        Assert.Equal([(true, "100"), (false, "36")], parts.Select(p => (p.Own, string.Join(' ', p.Notes.Select(n => n.Pitch)))));   // 101 was silent
        Assert.Same(take, Assert.Single(TakeWriter.Split(Parse(PadSong), [take], null)));   // the clip only: one clip
        Assert.Equal(
            "New clip + kit of pads; New clip + General MIDI kit > new master",
            TakeWords.WithSound([.. parts.Select(p => new TakeWriter(Parse, Spec, () => new ParseOptions()).PlanOf(Parse(PadSong), p, null, null, sounds))]));
        TakeWritten made = new TakeWriter(Parse, Spec, () => new ParseOptions()).Write(PadSong, [take], null, false, 2, null, sounds);
        AmpleDocument song = Parse(made.Text!);
        Assert.DoesNotContain(song.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal([("pads-notes", true), ("drums-notes", false)], made.Clips.Select(c => (c.Clip, c.Own)));
        Assert.Contains("note-100:................x9", song.Blocks.Single(b => b.Name == "pads-take").Parameters.Single(p => p.Name == "pattern").Value, StringComparison.Ordinal);
        Assert.Equal("9", song.Blocks.Single(b => b.Type == "gm").Parameters.Single(p => p.Name == "channel").Value);
        // kept again: the same two clips and blocks
        TakeWritten again = new TakeWriter(Parse, Spec, () => new ParseOptions()).Write(made.Text!, [take], null, false, 2, made.Clips, sounds);
        Assert.Equal(song.Blocks.Count, Parse(again.Text!).Blocks.Count);
    }

    private const string PadSong = "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\ndrums pads {\n  kit samples/pads-pads\n"
        + "  pattern \"note-100:................\"\n  map \"note-100:samples/pads-pads/door\"\n}\n";

    // the kick of the kit and the sound of the pad side by side: 1000 frames of 10000 are the file, and no other note plays it
    [Theory]
    [InlineData("")]
    [InlineData("  kit 808\n")]
    public void The_live_kit_plays_the_sound_on_its_note_and_the_kit_stays_as_it_was(string kit)
    {
        PadSoundFile.Copy(project, "beat", Sound("door.wav", 1000));
        AmpleDocument Song(string map) => AmpleVersions.ForBuild(Parser.Parse(
            "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\ndrums beat {\n" + kit + "  pattern \"kick:x...\"\n" + map + "}\n", Spec, new ParseOptions()));
        LiveKit Kit(string map)
        {
            AmpleDocument doc = Song(map);
            return Assert.IsType<LiveKit>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, null, 0), new LiveSource(doc, Spec, project, 44100)));
        }

        LiveKit plain = Kit(string.Empty), own = Kit("  map \"note-100:samples/beat-pads/door\"\n");
        LiveKitVoice door = own.Voices.Single(v => v.Name == "note-100");
        Assert.Equal(1000, door.Hits[^1].Left.Length);
        Assert.Equal(plain.Voices.Select(v => v.Name), own.Voices.Select(v => v.Name).Where(n => n != "note-100"));
        Assert.Equal(plain.Voices.Single(v => v.Name == "kick").Hits[^1].Left, own.Voices.Single(v => v.Name == "kick").Hits[^1].Left);

        int Sounding(LiveKit of, int note)
        {
            long time = System.Diagnostics.Stopwatch.GetTimestamp();
            of.NoteOn(10, note, 127, time);
            float[] sound = new float[882];
            time += System.Diagnostics.Stopwatch.Frequency / 100;
            of.Render(sound, 441, 2, time);   // 441 of the 1000 frames
            int before = of.Sounding;
            for (int i = 0; i < 3; i++) of.Render(sound, 441, 2, time += System.Diagnostics.Stopwatch.Frequency / 100);
            return before - of.Sounding;   // 1: it was over within 40 ms, as the file is
        }

        Assert.Equal(1, Sounding(own, 100));
        // a file that is gone is silence, and not the hat that note 100 would be
        File.Delete(Path.Combine(project, "samples", "beat-pads", "door.wav"));
        LiveKit gone = Kit("  map \"note-100:samples/beat-pads/door\"\n");
        gone.NoteOn(10, 100, 127, System.Diagnostics.Stopwatch.GetTimestamp());
        gone.Render(new float[882], 441, 2, System.Diagnostics.Stopwatch.GetTimestamp());
        Assert.Equal(0, gone.Sounding);
    }

    [Fact]
    public void A_pad_has_the_name_of_its_sound_and_the_colour_that_was_chosen()
    {
        BlockNode beat = Parser.Parse("composition \"t\" { ample 3 }\n\ndrums beat {\n  map \"note-100:samples/b/door;note-101:samples/b/kick\"\n}\n", Spec, new ParseOptions()).Blocks[0];
        Assert.Equal(("door", "own kick", "kick"), (KitPads.NameOf(beat, 100), KitPads.NameOf(beat, 101), KitPads.NameOf(beat, 36)));
        Assert.Equal([new KitVoice("door", 100), new KitVoice("own kick", 101)], KitPads.Of(beat).TakeLast(2));
        MidiSettings settings = new();
        settings.GivePad("kit", 36, 100);
        settings.ColourPad("kit", 38, PadColour.Of("green"));
        IReadOnlyDictionary<int, DrumLook> looks = PadLooks.Of(beat, "kit", settings);
        Assert.Equal([36, 38], looks.Keys.Order());   // the others look as their drums
        Assert.Equal(("DO", "door", 1), (looks[36].Cell, looks[36].Name, looks[36].Dim));
        Assert.Equal(("SD", 21, 23), (looks[38].Cell, looks[38].Lit, looks[38].Dim));
        Assert.Equal(12, PadColour.All.Select(c => c.Lit).Distinct().Count());
    }

    private static VoiceLooks LooksOf(params string[] voices) => new(DrumKeys.Of(voices, new Dictionary<int, string>()));

    private static DrumLook Look(string voice, params string[] voices)
    {
        DrumKeys keys = DrumKeys.Of(voices, new Dictionary<int, string>());
        return new VoiceLooks(keys).Of(Enumerable.Range(0, 128).First(p => keys.Names[p] == voice));
    }

    // Pins: a pad that plays tick lit as "Kick", with BD in its cell and in red. What the letters look like on a real display, and whether the colours are easy to tell apart on the
    // pads of the device, no test and no simulator shows: that takes a person with the device.
    [Fact]
    public void The_pads_of_a_drum_voice_have_the_names_and_letters_of_its_voices()
    {
        BlockNode beat = Parser.Parse("composition \"t\" { ample 4 }\n\ndrum-voice beat {\n  voice tick { preset 808-rim }\n}\n", Spec, new ParseOptions()).Blocks[0];
        VoiceLooks voices = LooksOf("tick", "blip", "knock", "snare");
        MidiSettings settings = new();
        settings.ColourPad("kit", 37, PadColour.Of("orange"));
        settings.GivePad("kit", 51, 38);
        IReadOnlyDictionary<int, DrumLook> looks = PadLooks.Of(beat, "kit", settings, null, voices);
        Assert.Equal(Enumerable.Range(36, 16), looks.Keys.Order());
        Assert.Equal([("TI", "tick"), ("BL", "blip"), ("SD", "snare"), ("KN", "knock")], Enumerable.Range(36, 4).Select(n => (looks[n].Cell, looks[n].Name)));
        Assert.Equal(("SD", "snare"), (looks[51].Cell, looks[51].Name));   // the drum it was given
        Assert.Equal(9, looks[37].Lit);   // the colour that was chosen goes first
        Assert.Equal(DrumLook.Of(38).Lit, looks[38].Lit);
        Assert.Empty(PadLooks.Of(Block(string.Empty), "none", settings));   // a drums block looks as it did
        VoiceLooks silent = new(DrumKeys.Of(["tick"], new Dictionary<int, string> { [36] = "gone" }));
        Assert.Equal(("--", KitPads.Missing), (silent.Of(36).Cell, silent.Of(36).Name));
    }

    [Fact]
    public void A_voice_has_the_colour_of_its_kind_or_one_of_its_own_that_stays_when_others_come()
    {
        Assert.Equal(DrumLook.Of(36).Lit, Look("kick-deep", "kick-deep", "tick").Lit);
        Assert.Equal(DrumLook.Of(42).Lit, Look("hat-soft", "hat-soft").Lit);
        int[] keys = [36, 38, 42, 45, 49];
        int[] kinds = [.. keys.Select(n => DrumLook.Of(n).Lit)];
        string[] own = ["tick", "blip", "knock", "wood", "cowbell", "perc"];   // tick and blip want the same colour
        int[] colours = [.. own.Select(v => Look(v, own).Lit)];
        Assert.Equal(own.Length, colours.Distinct().Count());
        Assert.Empty(colours.Intersect(kinds));
        Assert.Equal(Look("blip", "blip").Lit, Look("tick", "tick").Lit);
        Assert.NotEqual(Look("tick", "tick", "blip").Lit, Look("blip", "tick", "blip").Lit);
        // wherever a voice is added, one that has the colour of its name keeps it
        foreach (string added in new[] { "zap", "blip", "kick", "ride" })
        {
            Assert.Equal(Look("knock", "tick", "knock").Lit, Look("knock", "tick", added, "knock").Lit);
            Assert.Equal(Look("tick", "tick", "knock").Lit, Look("tick", "tick", added, "knock").Lit);
        }

        // more voices than colours: every one still has one
        string[] many = [.. Enumerable.Range(1, 20).Select(i => "v" + i)];
        Assert.All(many, v => Assert.NotEqual(0, Look(v, many).Lit));
    }

    [Fact]
    public void Two_voices_never_have_the_same_letters()
    {
        string[] Cells(params string[] voices) => [.. voices.Select(v => Look(v, voices).Cell)];
        Assert.Equal(["TO", "T2"], Cells("tom-a", "tom-b"));
        Assert.Equal(["TO", "T3", "T2"], Cells("tom-a", "tom-b", "t2"));   // T2 is what t2 is called
        Assert.Equal(["B2", "BD", "KI"], Cells("bd", "kick", "kick-deep"));   // the letters of a kick are the kick's
        string[] many = [.. Enumerable.Range(0, 30).Select(i => "tom-" + (char)('a' + (i % 26)) + (i / 26))];
        Assert.Equal(many.Length, Cells(many).Distinct().Count());
    }

    [Fact]
    public void The_colours_of_the_pads_go_along_with_the_kit_and_a_file_with_nonsense_is_cleaned()
    {
        MidiSettings settings = new();
        settings.ColourPad("a", 36, PadColour.Of("red"));
        Assert.True(settings.RenameKit("a", "b"));
        Assert.Equal("red", settings.ColoursOf("b")[36].Id);
        settings.CopyKit("b", "c");
        settings.ColourPad("b", 36, null);
        Assert.Empty(settings.ColoursOf("b"));
        Assert.Equal("red", settings.ColoursOf("c")[36].Id);
        settings.PadColours["d"] = new() { ["36"] = "no colour", ["999"] = "red", ["40"] = "blue" };
        settings.Normalize();
        Assert.Equal([(40, "blue")], settings.ColoursOf("d").Select(p => (p.Key, p.Value.Id)));
        settings.PadColours = null!;
        settings.Normalize();
        Assert.Empty(settings.PadColours);
    }

    private (string Folder, string Sample) Copied(string block, string path)
    {
        (PadSoundCopy? copy, string? error) = PadSoundFile.Copy(project, block, path);
        Assert.Null(error);
        return (copy!.Folder, copy.Sample);
    }

    private string Sound(string name, int frames)
    {
        string path = Path.Combine(outside, name);
        Write(path, frames, 10000);
        return path;
    }

    // a WAV of silence with a header as it is asked: its first two bytes of the format, and those of the sub format
    private static byte[] Raw(int code, int sub, int bits, int channels, int frames)
    {
        int block = channels * bits / 8, data = frames * block, format = code == 0xFFFE ? 40 : 16;
        using MemoryStream made = new();
        using BinaryWriter w = new(made);
        w.Write("RIFF"u8);
        w.Write(20 + format + data);
        w.Write("WAVEfmt "u8);
        w.Write(format);
        w.Write((ushort)code);
        w.Write((ushort)channels);
        w.Write(44100);
        w.Write(44100 * block);
        w.Write((ushort)block);
        w.Write((ushort)bits);
        if (format == 40)
        {
            w.Write((ushort)22);
            w.Write((ushort)bits);
            w.Write(0);
            w.Write((ushort)sub);
            w.Write([0, 0, 0, 0, 0x10, 0, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71]);
        }

        w.Write("data"u8);
        w.Write(data);
        w.Write(new byte[data]);
        return made.ToArray();
    }

    private static void Write(string path, int frames, short value, int rate = 44100)
    {
        using WaveFileWriter wav = new(path, new WaveFormat(rate, 16, 1));
        short[] flat = [.. Enumerable.Repeat(value, frames)];
        wav.WriteSamples(flat, 0, flat.Length);
    }
}
