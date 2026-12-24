using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Core.Tests.Instruments;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// M25 LK1, LK3 and LK5: the SoundFont played live. A tick is a frame here (the clock runs at the rate), so a time in a test is a place in the sound. The fonts are
/// made in code (<see cref="Sf2Songs"/>): one is a looped tone on every key; the other has a looped tone on keys 0 to 63 and a hit of 3000 samples in exclusive class
/// 3 on the keys above.
/// </summary>
public sealed class LiveSoundFontTests : IDisposable
{
    private const int Rate = 48000, Frames = 480;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string project = Directory.CreateTempSubdirectory("ample-live-font-").FullName;
    private long time;

    public LiveSoundFontTests()
    {
        File.WriteAllBytes(Path.Combine(project, "plain.sf2"), Sf2Songs.Plain());
        File.WriteAllBytes(Path.Combine(project, "rich.sf2"), Sf2Songs.Rich());
    }

    public void Dispose() => Directory.Delete(project, recursive: true);

    private LiveSoundFont Font(string file, bool drum = false) =>
        LiveSoundFont.Load(new LiveSoundFontChoice(file, 0, 5, drum, string.Empty, Raw: true), Spec.Templates["gm"], project, Rate, Rate)!;

    // the next frames: the window of the buffer is the time that passed, so a note at tick t lies at frame t of the whole sound
    private float[] Play(LiveEngine engine, int frames, int size = Frames)
    {
        float[] all = new float[frames * 2];
        for (int at = 0; at < frames; at += size)
        {
            int count = Math.Min(size, frames - at);
            time += count;
            engine.Render(all.AsSpan(at * 2, count * 2), count, 2, time);
        }

        return all;
    }

    private static bool Silent(float[] sound, int from, int to)
    {
        for (int i = from * 2; i < to * 2; i++)
        {
            if (sound[i] != 0) return false;
        }

        return true;
    }

    [Fact]
    public async Task A_live_note_is_the_note_of_the_take_sample_for_sample()
    {
        // one beat at 120: 24000 frames, then the release
        BlockNode block = new() { Type = "gm", Name = "g" };
        foreach ((string name, string value) in new[] { ("file", "rich.sf2"), ("program", "5"), ("level", "raw"), ("limiter", "off") })
        {
            block.Parameters.Add(new Parameter(name, value, 0));
        }

        byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":55,\"beat\":0,\"beats\":1,\"velocity\":100}]}");
        Dictionary<string, byte[]> inputs = new() { ["notes"] = notes };
        RenderRequest request = new(block, Spec.Templates["gm"], Rate, Rate * 2, 1, 1, new HashSet<int> { 1 }, inputs, 0, project);
        IReadOnlyList<RenderOutput> made = await BuiltInRenderers.All.Single(r => r.BlockType == "gm").RenderAsync(request, CancellationToken.None);
        byte[] wav = made.Single(o => o.Role == "audio").Data;
        short[] take = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(wav.AsSpan(44)).ToArray();
        Assert.Equal(Rate * 2 * 2, take.Length);

        LiveSoundFont live = Font("rich.sf2");
        live.NoteOn(1, 55, 100, 0);
        live.NoteOff(1, 55, 24000);
        float[] sound = Play(live, 40000);
        Assert.Contains(sound, s => s != 0);
        for (int i = 0; i < sound.Length; i++) Assert.Equal(take[i] / 32768f, sound[i]);
    }

    // the fade-in of a SoundFont note makes its first few samples 0 in whole steps, so its first sample says nothing about its place: the same note struck at
    // frame 0 must come back 1000 frames later, sample for sample (LiveEngineTests has the hit that starts at full level on its very frame)
    [Theory]
    [InlineData(480)]
    [InlineData(144)]
    public void A_note_starts_on_its_own_frame_whatever_the_buffer(int size)
    {
        LiveSoundFont first = Font("plain.sf2");
        first.NoteOn(1, 60, 127, 0);
        float[] at0 = Play(first, 2880, size);
        time = 0;
        LiveSoundFont later = Font("plain.sf2");
        later.NoteOn(1, 60, 127, 1000);
        float[] at1000 = Play(later, 2880, size);
        Assert.True(Silent(at1000, 0, 1000));
        Assert.Contains(at0.Take(200), s => s != 0);
        for (int i = 0; i < 1880 * 2; i++) Assert.Equal(at0[i], at1000[i + 2000]);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(32)]
    public void A_cold_chord_gives_every_note(int notes)
    {
        LiveSoundFont live = Font("plain.sf2");
        for (int i = 0; i < notes; i++) live.NoteOn(1, 40 + i, 100, 0);
        Play(live, Frames);
        Assert.Equal(notes, live.Sounding);
        Play(live, Rate * 2);
        Assert.Equal(notes, live.Sounding);   // held: none ends by itself
    }

    [Fact]
    public void A_note_sounds_while_it_is_held_and_releases_after_it()
    {
        LiveSoundFont live = Font("plain.sf2");
        live.NoteOn(1, 60, 100, 0);
        live.NoteOff(1, 60, Rate);
        float[] sound = Play(live, Rate + 2000);
        Assert.False(Silent(sound, Rate - 10, Rate));
        Assert.False(Silent(sound, Rate + 200, Rate + 240));   // the shortest release is 10 ms: 480 frames
        Assert.True(Silent(sound, Rate + 481, Rate + 2000));
        Assert.Equal(0, live.Sounding);
    }

    [Fact]
    public void The_pedal_holds_the_notes_of_its_own_channel_only()
    {
        LiveSoundFont live = Font("plain.sf2");
        live.Control(1, 64, 127, 0);
        live.NoteOn(1, 60, 100, 10);
        live.NoteOn(2, 62, 100, 10);
        live.NoteOff(1, 60, 100);
        live.NoteOff(2, 62, 100);
        Play(live, 4800);
        Assert.Equal(1, live.Sounding);
        live.Control(1, 64, 0, time);
        Play(live, 4800);
        Assert.Equal(0, live.Sounding);
    }

    [Fact]
    public void A_new_note_cuts_the_one_of_its_exclusive_class_on_its_channel()
    {
        LiveSoundFont live = Font("rich.sf2");
        live.NoteOn(1, 70, 100, 0);
        live.NoteOn(2, 74, 100, 0);
        live.NoteOn(1, 80, 100, 100);
        Play(live, Frames);
        Assert.Equal(2, live.Sounding);   // 80 on channel 1 and 74 on channel 2; 70 fades
    }

    [Fact]
    public void A_full_instrument_drops_a_released_note_first_then_the_oldest()
    {
        LiveSoundFont live = Font("plain.sf2");
        for (int i = 0; i < LiveSoundFont.MostVoices; i++) live.NoteOn(1 + (i / 128), i % 128, 100, 0);
        Play(live, Frames);
        Assert.Equal(LiveSoundFont.MostVoices, live.Sounding);
        live.NoteOn(3, 60, 100, time);
        Play(live, Frames * 2);
        Assert.Equal(LiveSoundFont.MostVoices, live.Sounding);
        live.NoteOff(1, 0, time);   // the oldest: it is gone already, so this changes nothing
        Play(live, 4800);
        Assert.Equal(LiveSoundFont.MostVoices, live.Sounding);
        live.NoteOff(3, 60, time);   // the last one was not the one that went
        Play(live, 4800);
        Assert.Equal(LiveSoundFont.MostVoices - 1, live.Sounding);
    }

    [Fact]
    public void A_lost_message_lets_every_note_go()
    {
        LiveSoundFont live = Font("plain.sf2");
        live.NoteOn(1, 60, 100, 0);
        Play(live, Frames);
        for (int i = 0; i < 2000; i++) live.NoteOff(2, 5, time);
        live.NoteOff(1, 60, time);   // no room for it
        Assert.True(live.Refused > 0);
        Play(live, 4800);
        Assert.Equal(0, live.Sounding);
    }

    [Fact]
    public void A_flood_of_movements_never_costs_a_note_and_the_last_value_arrives()
    {
        LiveSoundFont live = Font("rich.sf2");
        live.NoteOn(1, 60, 100, 0);
        live.NoteOn(1, 50, 100, 0);
        Play(live, Frames);
        for (int i = 0; i < 5000; i++)
        {
            live.Press(1, 60, i % 128, time);
            live.Control(1, 7, i % 128, time);
            live.Bend(1, i % 12, time);
        }

        live.Bend(1, 12, time);
        live.NoteOff(1, 60, time);
        live.NoteOff(1, 50, time);
        Assert.True(live.Refused > 0);
        Play(live, Rate * 2);
        Assert.Equal(0, live.Sounding);   // both keys went up

        // the wheel stands an octave up although its last step was dropped: the hit of 3265 frames is over in 1633
        live.NoteOn(1, 72, 100, time);
        Play(live, 1664, 16);
        Assert.Equal(0, live.Sounding);
    }

    [Fact]
    public void A_dropped_pedal_does_not_exist_the_pedal_goes_with_the_notes()
    {
        LiveSoundFont live = Font("plain.sf2");
        live.Control(1, 64, 127, 0);
        live.NoteOn(1, 60, 100, 0);
        live.NoteOff(1, 60, 0);
        Play(live, Frames);
        for (int i = 0; i < 5000; i++) live.Press(1, -1, i % 128, time);
        live.Control(1, 64, 0, time);
        Play(live, 4800);
        Assert.Equal(0, live.Sounding);
    }

    [Fact]
    public void A_key_that_was_pressed_long_ago_is_not_played()
    {
        LiveSoundFont live = Font("plain.sf2");
        time = Rate * 10;
        live.NoteOn(1, 60, 100, Rate * 9);
        live.NoteOn(1, 64, 100, time);
        Play(live, Frames * 2);
        Assert.Equal(1, live.Sounding);
    }

    [Fact]
    public void All_notes_off_lets_go_and_puts_the_wheel_back()
    {
        LiveSoundFont live = Font("plain.sf2");
        live.Control(1, 64, 127, 0);
        live.Bend(1, 12, 0);
        live.NoteOn(1, 60, 100, 0);
        Play(live, 4800);
        live.AllOff(time);
        Play(live, 9600);
        Assert.Equal(0, live.Sounding);
        float[] after = Struck(live), fresh = Struck(Font("plain.sf2"));
        Assert.Equal(fresh, after);

        float[] Struck(LiveSoundFont font)
        {
            font.NoteOn(1, 60, 100, time);
            return Play(font, 960);
        }
    }

    // the hit is 3000 samples at 44100, on its root key: 3000 x 48000 / 44100 = 3265 frames; an octave up it is read twice as fast: 1633
    [Theory]
    [InlineData(0, 3265)]
    [InlineData(12, 1633)]
    [InlineData(48, 204)]
    public void The_wheel_plays_the_note_faster(double semitones, int expected)
    {
        LiveSoundFont live = Font("rich.sf2");
        live.Bend(1, semitones, 0);
        Play(live, Rate);   // the wheel has reached its place
        live.NoteOn(1, 72, 100, time);
        int played = 0;
        do
        {
            Play(live, 16, 16);
            played += 16;
        }
        while (live.Sounding > 0 && played < Rate);
        Assert.InRange(played, expected - 32, expected + 32);
    }

    [Fact]
    public void The_modulation_wheel_is_a_vibrato_and_at_rest_changes_nothing()
    {
        float[] Held(int wheel)
        {
            time = 0;
            LiveSoundFont live = Font("plain.sf2");
            live.Control(1, 1, wheel, 0);
            live.NoteOn(1, 60, 100, 0);
            return Play(live, Rate);
        }

        float[] plain = Held(0), vibrato = Held(127);
        Assert.Equal(plain, Held(0));
        Assert.NotEqual(plain, vibrato);
    }

    [Fact]
    public void Full_pressure_on_volume_is_twice_as_loud_and_on_the_sound_is_not()
    {
        float[] Held(LivePressure mode, int value)
        {
            time = 0;
            LiveSoundFont live = Font("plain.sf2");
            live.Pressure = mode;
            live.NoteOn(1, 60, 100, 0);
            live.Press(1, 60, value, 100);
            return Play(live, 4800);
        }

        float[] plain = Held(LivePressure.Volume, 0), pressed = Held(LivePressure.Volume, 127);
        for (int i = 4000; i < 4800; i++) Assert.Equal(plain[i * 2] * 2, pressed[i * 2], 5);
        Assert.NotEqual(plain, Held(LivePressure.Pitch, 127));
        Assert.NotEqual(plain, Held(LivePressure.Filter, 127));
        Assert.Equal(plain, Held(LivePressure.Sound, 127));   // this font does nothing with the pressure of one key
    }

    // a sixteenth at 120 is 6000 frames and the hit is over in 3265, so each stroke starts from silence: at 0, 6000, ... 42000
    [Fact]
    public void A_roll_strikes_again_on_the_tempo_until_the_pad_is_let_go()
    {
        LiveSoundFont live = Font("rich.sf2");
        live.Pressure = LivePressure.Roll;
        live.RollEvery(0.125);
        live.NoteOn(1, 72, 100, 0);
        live.Press(1, 72, 100, 0);
        float[] sound = Play(live, Rate);
        Assert.Equal(8, Strokes(sound));
        live.NoteOff(1, 72, time);
        float[] after = Play(live, Rate);
        Assert.True(Silent(after, 6000, Rate));

        static int Strokes(float[] s)
        {
            int found = 0, quiet = 1000;
            for (int i = 0; i < s.Length / 2; i++)
            {
                if (s[i * 2] == 0 && s[(i * 2) + 1] == 0) quiet++;
                else
                {
                    if (quiet >= 1000) found++;
                    quiet = 0;
                }
            }

            return found;
        }
    }

    [Fact]
    public void Nothing_is_allocated_on_the_way_of_a_note()
    {
        LiveSoundFont live = Font("rich.sf2");
        float[] buffer = new float[Frames * 2];
        void Round(int pitch)
        {
            live.NoteOn(1, pitch, 100, time);
            live.Bend(1, 1, time);
            live.Control(1, 1, 90, time);
            live.Press(1, pitch, 60, time);
            live.Press(1, -1, 60, time);
            time += Frames;
            live.Render(buffer, Frames, 2, time);
            live.NoteOff(1, pitch, time);
            live.AllOff(time);
            time += Frames;
            live.Render(buffer, Frames, 2, time);
        }

        for (int i = 0; i < 50; i++) Round(30 + i);   // both zones, high keys too: everything is compiled
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) Round(30 + i);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void A_font_that_is_not_there_gives_nothing()
    {
        Assert.Null(LiveSoundFont.Load(new LiveSoundFontChoice("missing.sf2", 0, 0, false), Spec.Templates["gm"], project, Rate));
    }

    // without level raw a reference note at velocity 100 peaks at a quarter of full scale
    [Fact]
    public void The_level_of_a_font_is_set_by_a_reference_note()
    {
        LiveSoundFont live = LiveSoundFont.Load(new LiveSoundFontChoice("plain.sf2", 0, 5, false), Spec.Templates["gm"], project, Rate, Rate)!;
        live.NoteOn(1, 60, 100, 0);
        Assert.Equal(0.25, Play(live, Rate / 2).Max(Math.Abs), 3);
    }
}
