using System.Diagnostics;
using System.IO;
using System.Windows;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Audio.Voice;
using Ample.Core.Tests.Instruments;
using Ample.Docs;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// A knob of a drum or <c>gm</c> block that is turned while the keys play it: only the voice it changes is made again, the notes that sound go on, and what is heard is what the block made
/// from nothing gives, sample for sample.
/// </summary>
public sealed class LiveKitFollowTests : IDisposable
{
    private const int Rate = 44100, Snare = 38;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string project = Directory.CreateTempSubdirectory("ample-follow-").FullName;

    public LiveKitFollowTests()
    {
        File.WriteAllBytes(Path.Combine(project, "plain.sf2"), Sf2Songs.Plain());
        File.WriteAllBytes(Path.Combine(project, "rich.sf2"), Sf2Songs.Rich());
    }

    public void Dispose() => Directory.Delete(project, recursive: true);

    private static AmpleDocument Parse(string blocks, int ample = 3, string takes = "") =>
        Parser.Parse($"composition \"t\" {{ ample {ample} {takes} tempo 120 master-seed 1 }}\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });

    private static string Drums(string voice, string kit = "909") => "drums beat {\n  kit " + kit + "\n  pattern \"snare:X...............\"\n  " + voice + "\n}\n";

    private static string Voices(string snare) =>
        "drum-voice beat {\n  kit 808\n  pattern \"snare:X...............\"\n  voice snare {\n    preset 909-snare\n    " + snare + "\n  }\n}\n";

    private LiveKit KitOf(string song, int ample = 3, string takes = "")
    {
        AmpleDocument doc = AmpleVersions.ForBuild(Parse(song, ample, takes));
        return Assert.IsType<LiveKit>(LiveSounds.Make(LiveSounds.Choose(LiveTarget.Drums, doc, "beat", 0), new LiveSource(doc, Spec, project, Rate)));
    }

    private static float[] Hit(LiveKit kit, int velocity = 127, int frames = 20000, bool strike = true)
    {
        // the time of the test: a tick is a frame of the machine's clock, a buffer ends at its time
        long perFrame = Stopwatch.Frequency / Rate, start = Stopwatch.GetTimestamp();
        float[] sound = new float[frames * 2];
        if (strike) kit.NoteOn(10, Snare, velocity, start);
        kit.Render(sound, frames, 2, start + (perFrame * frames));
        return Trimmed(sound);
    }

    // from the first frame that sounds: where a key lands in its buffer is not what these tests are about
    private static float[] Trimmed(float[] sound)
    {
        int first = 0;
        while (first < sound.Length && sound[first] == 0) first++;
        return sound[(first / 2 * 2)..];
    }

    private static void Same(float[] expected, float[] heard)
    {
        int n = Math.Min(expected.Length, heard.Length);
        Assert.True(n > 8000, $"only {n} samples to compare");
        for (int i = 0; i < n; i++) Assert.True(expected[i] == heard[i], $"sample {i}: {expected[i]} and {heard[i]}");
    }

    [Fact]
    public void A_pad_of_a_loud_voice_keeps_its_peaks_in_ample_4_and_is_cut_with_the_word_of_an_older_song()
    {
        const string old = VoicePeaks.Parameter + " " + VoicePeaks.Legacy + "\n  ";
        static string Beat(string word, string voice) => "drum-voice beat {\n  " + word + "pattern \"snare:X...............\"\n  voice snare {\n    preset 909-snare\n    " + voice + "\n  }\n}\n";
        static double Peak(float[] sound) => sound.Max(x => Math.Abs((double)x));
        double soft = Peak(Hit(KitOf(Beat(string.Empty, "gain -12 dB"), 4))), loud = Peak(Hit(KitOf(Beat(string.Empty, "gain 12 dB"), 4)));
        Assert.InRange(loud / soft, 15.6, 16.1);   // 24 dB
        Assert.InRange(loud, 3, 8);
        Assert.InRange(Peak(Hit(KitOf(Beat(old, "gain 12 dB"), 4))), 0.5, 1);
        Assert.InRange(Peak(Hit(KitOf(Beat(string.Empty, "gain 12 dB")))), 0.5, 1);   // ample 3
        // a block with a level of its own plays its voices rendered: they keep their peaks too
        Assert.True(Peak(Hit(KitOf(Beat("gain -1 dB\n  ", "gain 12 dB"), 4))) > 1.5);
        Assert.InRange(Peak(Hit(KitOf(Beat("gain -1 dB\n  ", "gain 12 dB")))), 0.5, 1);
        // a take of 16 bits ends at full scale, so its pads do too (a pad is 0.5 dB over its take): of the song, and of the block alone
        Assert.InRange(Peak(Hit(KitOf(Beat(string.Empty, "gain 12 dB"), 4, "takes 16"))), 0.5, 1.06);
        Assert.InRange(Peak(Hit(KitOf(Beat("takes 16\n  ", "gain 12 dB"), 4))), 0.5, 1.06);
    }

    // the reference is the pattern's own twin (the take of a build), not another live kit
    [Theory]
    [InlineData("909", "")]
    [InlineData("808", "voice snare {\n    gain -3.5 dB\n  }")]
    [InlineData("909", "voice snare {\n    gain 4 dB\n    pan -40 %\n  }")]
    [InlineData("chip", "voice snare {\n    pan 100 %\n  }")]
    public void A_pad_gives_the_hit_of_the_pattern_sample_for_sample(string kit, string voice)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(Parse(Drums(voice, kit)));
        BlockNode block = doc.Blocks.Single(b => b.Name == "beat");
        StreamTiming timing = FusePlan.TimingOf(doc, Rate) with { FloatTakes = false, FloatAll = false, Song = null };
        IStreamingInstrument twin = StreamingInstruments.Create(block, Spec.Templates["drums"], null, timing, 1, BuildEngine.RenderSeed(doc, block), project)!;
        int[] whole = new int[40000];
        twin.Render(whole, 20000, 2);
        Same(Trimmed([.. whole.Select(v => FixedAudio.Clip(v) / 32768f)]), Hit(KitOf(Drums(voice, kit))));
    }

    [Theory]
    [InlineData(127)]
    [InlineData(60)]
    public void A_kit_that_follows_a_level_and_a_pan_sounds_as_one_made_from_nothing_and_shares_its_samples(int velocity)
    {
        LiveKit playing = KitOf(Drums("voice snare {\n    gain -1 dB\n  }"));
        LiveKit fresh = KitOf(Drums("voice snare {\n    gain -7 dB\n    pan 30 %\n  }"));
        float[] before = Hit(playing, velocity);
        Hit(playing, velocity, 40000, strike: false);
        Assert.Same(SnareOf(playing), SnareOf(fresh));   // nothing was rendered for the level and the pan
        Assert.True(playing.Mono);
        Assert.True(playing.Become(fresh));
        Assert.False(playing.Mono);
        float[] after = Hit(playing, velocity);
        Same(Hit(KitOf(Drums("voice snare {\n    gain -7 dB\n    pan 30 %\n  }")), velocity), after);
        Assert.False(before.AsSpan(0, 8000).SequenceEqual(after.AsSpan(0, 8000)));
    }

    [Fact]
    public void A_hit_that_sounds_goes_on_as_it_was_struck_and_a_choke_still_finds_it()
    {
        const string open = "drums beat {\n  kit 909\n  pattern \"open:X...............\"\n  choke open: hat\n  voice open {\n    gain ";
        LiveKit straight = KitOf(open + "-2 dB\n  }\n}\n"), turned = KitOf(open + "-2 dB\n  }\n}\n");
        long perFrame = Stopwatch.Frequency / Rate, time = Stopwatch.GetTimestamp();
        float[] Next(LiveKit kit, params int[] pads)
        {
            foreach (int pad in pads) kit.NoteOn(10, pad, 127, time);
            float[] sound = new float[882];
            kit.Render(sound, 441, 2, time + (perFrame * 441));
            return sound;
        }

        Assert.Equal(Next(straight, 46), Next(turned, 46));
        turned.Become(KitOf(open + "-12 dB\n  }\n}\n"));
        time += perFrame * 441;
        Assert.Equal(Next(straight), Next(turned));
        Assert.Equal(1, turned.Sounding);
        time += perFrame * 441;
        Next(turned, 42);
        time += perFrame * 441;
        Next(turned);
        Assert.Equal(1, turned.Sounding);   // the closed hat; the open one, struck with the old kit, is cut
    }

    [Fact]
    public void A_changed_voice_of_a_drum_voice_block_is_the_only_one_that_is_made_again()
    {
        LiveKit one = KitOf(Voices("decay 200 ms")), other = KitOf(Voices("decay 260 ms"));
        Assert.True(one.Voices.Count > 3);
        Assert.NotSame(SnareOf(one), SnareOf(other));
        foreach (LiveKitVoice voice in one.Voices.Where(v => v.Name != "snare"))
        {
            Assert.Same(voice.Hits[^1].Left, other.Voices.Single(v => v.Name == voice.Name).Hits[^1].Left);
        }
    }

    // 2 MB: before, every step rendered every voice (13.8 MB). The first one makes the voices and what .NET makes once
    [Fact]
    public void A_step_of_a_knob_makes_little()
    {
        KitOf(Drums("voice snare {\n    gain -1 dB\n  }"));
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 2; i < 6; i++) KitOf(Drums($"voice snare {{\n    gain -{i} dB\n  }}"));
        long each = (GC.GetAllocatedBytesForCurrentThread() - before) / 4;
        Assert.True(each < 2 * 1024 * 1024, $"{each / 1024} KB for a step");
    }

    [Fact]
    public void Voices_are_known_by_every_value_and_the_oldest_go_first()
    {
        DrumVoiceSounds kept = new(300);
        int made = 0;
        short[] Get(double ratio, ulong seed = 1) => kept.Get(new DrumVoiceSpec(Modes: [new DrumMode(ratio)]), Rate, seed, true, () =>
        {
            made++;
            return new VoiceSound(new short[50], 0);
        }).Samples;
        short[] first = Get(1.5);
        Assert.Same(first, Get(1.5));   // another record with the same modes
        Assert.NotSame(first, Get(1.6));
        Assert.NotSame(first, Get(1.5, seed: 2));
        Assert.Equal((3, 300L), (made, kept.HeldBytes));
        Get(1.5);
        Get(1.7);   // there is no room: 1.6 was not used longest
        Assert.Equal((4, 300L), (made, kept.HeldBytes));
        Get(1.5);
        Assert.Equal(4, made);
        Get(1.6);
        Assert.Equal(5, made);
    }

    [Fact]
    public void A_font_that_follows_a_gain_sounds_as_one_made_from_nothing_and_another_program_does_not_follow()
    {
        LiveSoundFont Load(string gain, int program = 5, double level = 0) =>
            LiveSoundFont.Load(new LiveSoundFontChoice("plain.sf2", 0, program, false, gain, Level: level), Spec.Templates["gm"], project, Rate)!;
        float[] Note(LiveSoundFont font)
        {
            long perFrame = Stopwatch.Frequency / Rate, start = Stopwatch.GetTimestamp();
            float[] sound = new float[40000];
            font.NoteOn(1, 60, 100, start);
            font.Render(sound, 20000, 2, start + (perFrame * 20000));
            return Trimmed(sound);
        }

        foreach ((string gain, double level) in new[] { ("-9", 0.0), ("3.5 dB", 0.0), ("", 0.0), ("-2", 0.7) })
        {
            LiveSoundFont font = Load("-6");
            Assert.True(font.Follow(new LiveSoundFontChoice("plain.sf2", 0, 5, false, gain, Level: level)));
            Same(Note(Load(gain, level: level)), Note(font));
        }

        LiveSoundFont stays = Load("-6");
        Assert.False(stays.Follow(new LiveSoundFontChoice("plain.sf2", 0, 6, false, "-6")));
        Assert.False(stays.Follow(new LiveSoundFontChoice("plain.sf2", 0, 5, false, "-6", Raw: true)));
        Same(Note(Load("-6")), Note(stays));
        Assert.False(Load("-6", level: 0.7).Follow(new LiveSoundFontChoice("plain.sf2", 0, 5, false, "-6")));   // the level of its reference note was never asked
    }

    [Theory]
    [InlineData(LiveTarget.Drums, "beat", 46, "gain -2 dB", "gain -8 dB", true)]
    [InlineData(LiveTarget.Drums, "beat", 46, "gain -2 dB", "pan 40 %", true)]
    [InlineData(LiveTarget.Melody, "lead", 60, "gain -6", "gain -9", true)]
    [InlineData(LiveTarget.Melody, "lead", 60, "file plain.sf2", "file rich.sf2", false)]
    public void The_notes_that_sound_go_on_when_a_value_of_their_block_moves(LiveTarget target, string block, int key, string from, string to, bool stays)
    {
        const string song = "gm lead {\n  file plain.sf2\n  program 5\n  gain -6\n}\n\n"
            + "drums beat {\n  kit 909\n  pattern \"open:x...............\"\n  voice open {\n    gain -2 dB\n  }\n}\n";
        StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        AudioMix mix = new(48000, 2);
        IWaveProvider device = output.AttachForTests(mix);
        void Pull() => device.Read(new byte[480 * 8], 0, 480 * 8);
        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(target, Parse(song), Spec, project, block, 0)!;
            int changed = 0;
            live.Changed += _ => changed++;
            keys.NoteOn(1, key, 100, Stopwatch.GetTimestamp());
            Pull();
            Pull();
            Assert.Equal(1, live.SoundingOf(target));
            Assert.Same(keys, live.ForSong(target, Parse(song.Replace(from, to, StringComparison.Ordinal)), Spec, project, block, 0));
            Pull();
            Assert.Equal(stays ? 1 : 0, live.SoundingOf(target));   // another sound comes in silent, the old one rings out beside it
            Assert.Equal(stays ? 1 : 2, mix.Count);
            Assert.Equal(1, changed);
            Assert.Same(keys, live.ForSong(target, Parse(song.Replace(from, to, StringComparison.Ordinal)), Spec, project, block, 0));
            Assert.Equal(1, changed);   // the same text again: nothing
        }
    }

    // a file of 8 s on note 100: the first 6 s are in memory, the rest is read ahead
    private LiveKit Long(string file, string more = "")
    {
        string folder = Path.Combine(project, "samples", "beat-pads"), path = Path.Combine(folder, file + ".wav");
        Directory.CreateDirectory(folder);
        if (!File.Exists(path))
        {
            using WaveFileWriter wav = new(path, new WaveFormat(Rate, 16, 1));
            short[] ramp = [.. Enumerable.Range(0, Rate * 8).Select(i => (short)(2000 + (i % 7919)))];
            wav.WriteSamples(ramp, 0, ramp.Length);
        }

        return KitOf("drums beat {\n  kit 909\n  pattern \"kick:x...\"\n  map \"note-100:samples/beat-pads/" + file + "\"\n" + more + "}\n");
    }

    private static LiveKitTail TailOf(LiveKit kit) => kit.Voices.Single(v => v.Name == "note-100").Tail!;

    // a second of sound, in the buffers of a device; what is read ahead is read by hand
    private static float[] Second(LiveKit kit, ref long time, int strike = 0)
    {
        long perFrame = Stopwatch.Frequency / Rate;
        float[] all = new float[Rate * 2];
        if (strike > 0) kit.NoteOn(10, strike, 127, time);
        for (int at = 0; at < Rate; at += 441)
        {
            kit.ReadAhead();
            time += perFrame * 441;
            kit.Render(all.AsSpan(at * 2, 882), 441, 2, time);
        }

        return all;
    }

    [Fact]
    public void A_long_hit_goes_on_from_its_file_in_a_kit_that_became_another_and_the_file_goes_with_the_hit()
    {
        LiveKit straight = Long("a"), turned = Long("a"), next = Long("b");
        LiveKitTail a = TailOf(turned), b = TailOf(next);
        Assert.Same(a, TailOf(straight));   // one file for one sample
        long one = Stopwatch.GetTimestamp(), other = one;
        Assert.Equal(Second(straight, ref one, strike: 100), Second(turned, ref other, strike: 100));
        Assert.True(turned.Become(next));
        next.Dispose();   // its sounds have another owner: nothing goes
        Assert.False(b.IsGone);
        for (int s = 1; s < 7; s++)
        {
            float[] expected = Second(straight, ref one), heard = Second(turned, ref other);
            Assert.True(expected.AsSpan().SequenceEqual(heard), "second " + s);
            Assert.True(heard.Take(1000).Max() > 0.01f, $"second {s} is silent");   // from 6 on it comes from the file
        }

        straight.Dispose();
        Assert.False(a.IsGone);   // the hit still reads it, and nobody else holds it
        for (int s = 7; s < 10; s++) Second(turned, ref other);
        Assert.Equal(0, turned.Sounding);
        SpinWait.SpinUntil(() => a.IsGone, TimeSpan.FromSeconds(10));   // the thread of the other kit, which was disposed while its hit sounded
        Assert.True(a.IsGone);
        Assert.True(Second(turned, ref other, strike: 100).Max() > 0.01f);   // the new file, while it is held
        Assert.False(b.IsGone);
        turned.Dispose();
        turned.Dispose();
        SpinWait.SpinUntil(() => b.IsGone, TimeSpan.FromSeconds(10));   // the thread that reads ahead closes it
        Assert.True(b.IsGone);
        turned.Render(new float[882], 441, 2, other + 1);   // the output can ask once more
    }

    [Fact]
    public void A_level_of_a_long_sound_writes_no_file_again_and_sounds_as_one_made_from_nothing()
    {
        const string softer = "  voice note-100 {\n    gain -6 dB\n    pan 20 %\n  }\n";
        LiveKit playing = Long("a"), next = Long("a", softer);
        LiveKitTail a = TailOf(playing);
        Assert.Same(a, TailOf(next));
        Assert.True(playing.Become(next));
        Assert.False(playing.Become(next));   // it has nothing to give any more
        LiveKit fresh = Long("a", softer);
        long one = Stopwatch.GetTimestamp(), other = one;
        for (int s = 0; s < 8; s++) Assert.True(Second(fresh, ref one, s == 0 ? 100 : 0).AsSpan().SequenceEqual(Second(playing, ref other, s == 0 ? 100 : 0)), "second " + s);
        fresh.Dispose();
        Assert.False(fresh.Become(Long("b")));   // one that is over stays over
        Assert.False(a.IsGone);
        playing.Dispose();
        next.Dispose();
        SpinWait.SpinUntil(() => a.IsGone, TimeSpan.FromSeconds(10));
        Assert.True(a.IsGone);
    }

    // no reading by hand: only a thread of the kit can let go of the file the hit has read
    [Fact]
    public void A_kit_that_gets_its_first_long_sound_later_reads_it_ahead_too()
    {
        LiveKit kit = KitOf(Drums(string.Empty)), next = Long("a");
        LiveKitTail a = TailOf(next);
        Assert.True(kit.Become(next));
        long perFrame = Stopwatch.Frequency / Rate, time = Stopwatch.GetTimestamp();
        kit.NoteOn(10, 100, 127, time);
        kit.Render(new float[882], 441, 2, time += perFrame * 441);
        Assert.Equal(1, kit.Sounding);
        Assert.True(kit.Become(KitOf(Drums(string.Empty))));
        Assert.False(a.IsGone);
        kit.AllOff(time);
        for (int i = 0; i < 5; i++) kit.Render(new float[882], 441, 2, time += perFrame * 441);
        Assert.Equal(0, kit.Sounding);
        SpinWait.SpinUntil(() => a.IsGone, TimeSpan.FromSeconds(10));
        Assert.True(a.IsGone);
        kit.Dispose();
    }

    [Fact]
    public void Changes_under_a_playing_audio_thread_leave_no_file_and_make_nothing_there()
    {
        LiveKit kit = Long("a");
        List<LiveKitTail> files = [TailOf(kit)];
        bool over = false;
        long made = -1;
        Exception? wrong = null;
        using ManualResetEventSlim warm = new(false);
        Thread audio = new(() =>
        {
            try
            {
                float[] buffer = new float[256];
                long before = 0;
                for (int i = 0; !Volatile.Read(ref over) || i < 2000; i++)
                {
                    long now = Stopwatch.GetTimestamp();
                    kit.NoteOn(10, i % 3 == 0 ? 36 : 100, 127, now);
                    if (i % 40 == 39) kit.AllOff(now);
                    kit.Render(buffer, 128, 2, now + 1);
                    if (i != 1000) continue;
                    before = GC.GetAllocatedBytesForCurrentThread();
                    warm.Set();
                }

                made = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            catch (Exception ex)
            {
                wrong = ex;
                warm.Set();
            }
        });
        audio.Start();
        Assert.True(warm.Wait(TimeSpan.FromSeconds(60)));
        for (int i = 0; i < 60; i++)
        {
            LiveKit next = i % 3 == 2 ? KitOf(Drums(string.Empty)) : Long(i % 2 == 0 ? "a" : "b");
            if (i % 3 != 2) files.Add(TailOf(next));
            Assert.True(kit.Become(next));
            next.Dispose();
        }

        kit.Dispose();   // the output can still be in its last buffers
        Volatile.Write(ref over, true);
        Assert.True(audio.Join(TimeSpan.FromSeconds(60)));
        Assert.Null(wrong);
        Assert.Equal(0, made);
        SpinWait.SpinUntil(() => files.All(f => f.IsGone), TimeSpan.FromSeconds(10));
        Assert.All(files, f => Assert.True(f.IsGone));
    }

    [Fact]
    public async Task Live_keys_that_wait_keep_the_output_open_but_it_does_not_count_as_sound()
    {
        StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.LiveLatency = LiveLatencyChoices.Safe;
        AudioMix mix = new(48000, 2);
        IWaveProvider device = output.AttachForTests(mix);
        void Pull(int times)
        {
            for (int i = 0; i < times; i++) device.Read(new byte[480 * 8], 0, 480 * 8);
        }

        using (output)
        using (LiveInstruments live = new(output, Spec))
        {
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, Parse("gm lead {\n  file plain.sf2\n  program 5\n}\n"), Spec, project, "lead", 0)!;
            await live.Effects.WaitAsync(TimeSpan.FromSeconds(30));   // the way after it comes in with the next buffer
            Pull(110);   // a second of silence
            Assert.Equal((1, false), (mix.Count, ((ISoundDevice)output).Sounding));
            keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
            Pull(2);
            Assert.True(((ISoundDevice)output).Sounding);
            keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
            Pull(20);
            Assert.True(((ISoundDevice)output).Sounding);   // it may still ring
            Pull(110);
            Assert.False(((ISoundDevice)output).Sounding);
            mix.Add(new Silent());
            Assert.True(((ISoundDevice)output).Sounding);   // any other voice counts, also in a rest of the song
        }
    }

    private sealed class Silent : IAudioVoice
    {
        public string Name => "silent";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    [Fact]
    public void A_key_that_goes_down_makes_nothing_new_to_paint_with() => WpfThread.Run(() =>
    {
        KeysSurface keys = new();
        keys.SetRange(36, 84);
        void Paint(double width = 800)
        {
            keys.Measure(new Size(width, 100));
            keys.Arrange(new Rect(0, 0, width, 100));
            keys.UpdateLayout();
        }

        keys.Light(20, true);
        Paint();
        int made = keys.Ink.Made;
        Assert.True(made > 4, $"{made}: it was not painted");
        for (int i = 0; i < 20; i++)
        {
            keys.Light(48 + i, true);
            Paint();
        }

        Assert.Equal(made, keys.Ink.Made);
        Paint(900);
        Assert.Equal(made + 1, keys.Ink.Made);   // the arrow at the edge has the size of the keyboard
        Assert.True(KeysInk.White.IsFrozen && KeysInk.BlackLine.IsFrozen && keys.Ink.LineOf(System.Windows.Media.Brushes.Gray).IsFrozen);
    });

    private static short[] SnareOf(LiveKit kit) => kit.Voices.Single(v => v.Name == "snare").Hits[^1].Left;
}
