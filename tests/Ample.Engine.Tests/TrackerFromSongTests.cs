using Ample.Audio.Engine;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>From the song to a module: the notes of a clip or a sequencer as rows, a sample of some bars, and an instrument that is recorded note by note.</summary>
public sealed class TrackerFromSongTests
{
    private const string Head = "composition \"from song\" { ample 4  tempo 125  master-seed 3 }\n\n";

    private static PipeNote Note(double at, double length, int pitch) => new((long)(at * NotePipeline.Beat), (long)(length * NotePipeline.Beat), pitch, 100, string.Empty, string.Empty);

    private static TrackerSoundOfSong Maker(TrackerRig rig) => new(
        text => AmpleVersions.ForBuild(EngineRig.Parse(text)), EngineRig.Spec, async (doc, options, token) => (await rig.Rig.Engine.BuildAsync(doc, options, token), rig.Rig.Bank));

    private static async Task<IReadOnlyList<PipeNote>> NotesOf(TrackerRig rig, string song, string block, string channel = "") =>
        await TrackerFromSong.NotesAsync(TrackerRig.Parse(song), block, channel, BuildFiles.Of(rig.Root, null), EngineRig.Spec, CancellationToken.None);

    [Fact, Trait("Tracker", "I-14")]
    public async Task A_clip_goes_to_the_rows_that_its_notes_stand_on()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string song = Head + "midi-clip lead at 1 for 1 {\n  melody c4:1/4 e4:1/4 g4:1/4 c5:1/4\n}\n";
        IReadOnlyList<PipeNote> notes = await NotesOf(rig, song, "lead");
        Assert.Equal([(0L, 60), (1_000_000L, 64), (2_000_000L, 67), (3_000_000L, 72)], notes.Select(n => (n.At, n.Pitch)));
        TrackerFillPlan plan = TrackerFromSong.Fill(TrackerSongs.Load("tiny").Module, notes, 0, 4, 0, 1, 4);
        Assert.Null(plan.Problem);
        Assert.Equal([4], plan.Channels);
        Assert.Equal(string.Empty, plan.Said());

        TrackerDocument document = TrackerDocument.OfFile(TrackerSongs.Text("tiny"), "trackers/tiny.ampletracker", BuildFiles.Of(rig.Root, null), CancellationToken.None);
        foreach (bool bake in new[] { false, true })
        {
            TrackerDocumentEdit edit = document.AddFills(plan.Lines, bake, null);
            Assert.Null(edit.Problem);
            string text = document.Patched(edit.Patches);
            Assert.Equal(!bake, TrackerFill.Has(text));
            TrackerModule made = TrackerDocument.OfFile(text, "trackers/tiny.ampletracker", BuildFiles.Of(rig.Root, null), CancellationToken.None).Module!;
            Assert.Equal([0, 4, 8, 12], Enumerable.Range(0, 16).Where(r => made.Patterns[0].Cells[(r * 4) + 3].Note is >= 1 and <= 120));
            Assert.Equal([61, 65, 68, 73], Enumerable.Range(0, 4).Select(beat => (int)made.Patterns[0].Cells[(beat * 16) + 3].Note));   // C-0 is 1
        }
    }

    [Fact, Trait("Tracker", "I-14")]
    public void Notes_that_sound_together_take_a_second_channel_and_the_rest_is_counted()
    {
        TrackerModule tiny = TrackerSongs.Load("tiny").Module;   // channel 4 is empty, channel 3 has a cell in row 8
        PipeNote[] chord = [Note(0, 1, 60), Note(0, 1, 64), Note(0, 1, 67), Note(1, 1, 62)];
        IReadOnlyList<IReadOnlyList<PipeNote>> voices = TrackerFromSong.Voices(chord);
        Assert.Equal([2, 1, 1], voices.Select(v => v.Count));
        Assert.Equal([67, 62], voices[0].Select(n => n.Pitch));

        TrackerFillPlan plan = TrackerFromSong.Fill(tiny, chord, 0, 2, 0, 1, 4);
        Assert.Equal([2, 4], plan.Channels);   // 2 was asked for, 3 is not empty
        Assert.Equal(1, plan.NoChannel);
        Assert.Equal("One note has no free channel.", plan.Said());

        TrackerFillPlan late = TrackerFromSong.Fill(tiny, [Note(0, 1, 60), Note(3, 1, 62)], 0, 4, 8, 1, 4);   // eight rows are two beats
        Assert.Equal(1, late.Behind);
        Assert.Contains("rows 8..15", Assert.Single(late.Lines), StringComparison.Ordinal);
        Assert.NotNull(TrackerFromSong.Fill(tiny, chord, 7, 1, 0, 1, 4).Problem);
        Assert.NotNull(TrackerFromSong.Fill(tiny, chord, 0, 5, 0, 1, 4).Problem);
        Assert.NotNull(TrackerFromSong.Fill(tiny, [], 0, 1, 0, 1, 4).Problem);
    }

    [Theory, Trait("Tracker", "I-14")]
    [InlineData("3/4", 3.0)]
    [InlineData("4/4", 4.0)]
    [InlineData("7/8", 3.5)]
    public async Task A_channel_of_a_sequencer_keeps_a_note_over_a_bar_line_whole_in_every_meter(string meter, double beats)
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        string last = (beats - 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string song = $$"""
            composition "meters" { ample 4  tempo 125  meter {{meter}}  master-seed 3 }

            sequencer s at 1 for 2 {
              sequence {
                sequencer 1
                channel bass notes wave=saw
                pattern p bars=2
                  bass 1:{{last}}:1:40:100;tie=1 2:0:1:40:100;tie=1 2:1:1:43:100
                playlist
                  clip p track=1 at=1 for=2
              }
            }
            """;
        IReadOnlyList<PipeNote> notes = await NotesOf(rig, song, "s", "bass");
        Assert.Equal(2, notes.Count);
        Assert.Equal((long)((beats - 1) * NotePipeline.Beat), notes[0].At);
        Assert.Equal(2 * NotePipeline.Beat, notes[0].Len);
        Assert.Equal((long)((beats + 1) * NotePipeline.Beat), notes[1].At);
    }

    [Fact, Trait("Tracker", "I-11")]
    public async Task A_sample_of_bars_two_to_three_is_those_frames_of_the_song()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("two");
        string song = TrackerRig.Song("two", place: " at 1 for 4");
        float[] whole = TrackerRig.Interleaved(rig.Bytes(await rig.BuildAsync(song), "m", "master")!);
        TrackerSongSound sound = await Maker(rig).BarsAsync(song, "m", 2, 2, CancellationToken.None);
        Assert.Equal(2 * TrackerSongs.Bar, sound.Left.Length);
        Assert.NotNull(sound.Right);
        for (int i = 0; i < sound.Left.Length; i++)
        {
            Assert.Equal(whole[2 * (TrackerSongs.Bar + i)], sound.Left[i]);
            Assert.Equal(whole[(2 * (TrackerSongs.Bar + i)) + 1], sound.Right[i]);
        }

        Assert.Equal(44_100, sound.Rate);
        await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(() => Maker(rig).BarsAsync(song, "nobody", 1, 1, CancellationToken.None));
        await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(() => Maker(rig).BarsAsync(song, "m", 0, 1, CancellationToken.None));
    }

    [Fact, Trait("Tracker", "I-11")]
    public async Task A_block_that_starts_later_is_taken_on_the_time_of_the_song()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string Song = Head + """
            midi-clip notes at 3 for 1 {
              melody c4:1/4 r:3/4
            }

            synth s at 3 for 1 {
              wave sine
              from notes.notes -> notes
            }

            mixer mix {
              from s.audio -> audio1
            }

            master m {
              from mix.audio -> audio
            }
            """;
        TrackerSongSound third = await Maker(rig).BarsAsync(Song, "s", 3, 1, CancellationToken.None);
        Assert.Contains(third.Left.Take(20_000), v => Math.Abs(v) > 0.01f);
        await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(() => Maker(rig).BarsAsync(Song, "s", 1, 1, CancellationToken.None));   // silent there
    }

    [Fact, Trait("Tracker", "I-12")]
    public async Task An_instrument_is_recorded_every_three_semitones_and_every_key_is_in_tune()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        const string Song = Head + """
            midi-clip notes at 1 for 1 {
              melody c4:1/4
            }

            synth s {
              wave sine
              from notes.notes -> notes
            }

            master m {
              from s.audio -> audio
            }
            """;
        TrackerRecordOptions options = new(57, 63, 3, 1, 0.5);
        Assert.Equal([57, 60, 63], options.Notes());
        IReadOnlyList<(int Note, TrackerSongSound Sound)> made = await Maker(rig).NotesAsync(Song, "s", options, CancellationToken.None);
        Assert.Equal([57, 60, 63], made.Select(m => m.Note));
        // every key plays the nearest recording: 58 plays the one of 57 one semitone up
        Assert.Equal([(0, 58), (59, 61), (62, 119)], TrackerSoundOfSong.Nearest([57, 60, 63]));
        foreach ((int note, TrackerSongSound sound) in made)
        {
            double atC5 = PitchOf(sound.Left, sound.Rate) * TrackerSoundOfSong.RateOf(note, sound.Rate) / sound.Rate;   // what the key C-5 gives with the rate of the sample
            Assert.InRange(1200 * Math.Log2(atC5 / 261.6255653), -5, 5);
        }
    }

    [Fact, Trait("Tracker", "I-12")]
    public void The_recorded_notes_become_samples_an_instrument_and_its_map_in_that_order()
    {
        TrackerModule module = TrackerSongs.Load("nna").Module;
        Assert.True(module.Profile.InstrumentMode);
        (IReadOnlyList<TrackerEditCommand> commands, string? problem) = TrackerSoundOfSong.Instrument(module, "Bell", [(57, "a.wav", 44_100), (60, "b.wav", 44_100)]);
        Assert.Null(problem);
        int first = module.Samples.Length + 1;
        Assert.Equal(2, commands.OfType<TrackerEditCommand.SampleAdd>().Count());
        Assert.Contains(commands, c => c is TrackerEditCommand.SampleSet { Field: "rate", Value: "44100" } set && set.Sample == first + 1);
        Assert.Equal(["C-0", "B-4"], commands.OfType<TrackerEditCommand.MapSet>().Select(m => m.From));
        (_, string? refused) = TrackerSoundOfSong.Instrument(TrackerSongs.Load("tiny").Module, "Bell", [(60, "b.wav", 44_100)]);
        Assert.NotNull(refused);
    }

    [Theory, Trait("Tracker", "I-12")]
    [InlineData(60, 48, 3, 1, 1, 100)]
    [InlineData(0, 120, 3, 1, 1, 100)]
    [InlineData(48, 60, 0, 1, 1, 100)]
    [InlineData(48, 60, 3, double.NaN, 1, 100)]
    [InlineData(48, 60, 3, 1, 31, 100)]
    [InlineData(48, 60, 3, 1, 1, 0)]
    public void A_choice_that_cannot_be_recorded_is_refused_with_a_reason(int low, int high, int step, double hold, double tail, int velocity) =>
        Assert.NotNull(new TrackerRecordOptions(low, high, step, hold, tail, velocity).Problem());

    // the pitch of a steady tone: upward crossings of zero between two crossings that lie far apart
    private static double PitchOf(float[] sound, int rate)
    {
        List<double> up = [];
        for (int i = 4_000; i < Math.Min(sound.Length, 36_000); i++) if (sound[i - 1] < 0 && sound[i] >= 0) up.Add(i - 1 + (sound[i - 1] / (sound[i - 1] - (double)sound[i])));
        return (up.Count - 1) * rate / (up[^1] - up[0]);
    }
}
