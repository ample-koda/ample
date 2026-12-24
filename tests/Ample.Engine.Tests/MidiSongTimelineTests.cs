using Ample.Audio.Midi;
using Ample.Engine.Midi;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>The tempos and meters of a MIDI file in a song, and those of a song in a MIDI file.</summary>
public sealed class MidiSongTimelineTests
{
    private const int Ppq = 480;

    private static SmfEvent End(long tick) => new(tick, SmfEventKind.Meta, 0, 0, 0, 0x2F, []);

    private static SmfEvent Note(long tick, int pitch, bool on) => new(tick, on ? SmfEventKind.NoteOn : SmfEventKind.NoteOff, 0, pitch, on ? 100 : 0, null, []);

    // 120 bpm in 4/4; 150 from beat 3 of bar 2; 7/8 from bar 3; 90 from bar 4
    private static SmfFile Three(params SmfEvent[] notes)
    {
        const int bar = 4 * Ppq;
        SmfTrack tempo = new([
            MidiSongTimeline.TempoEvent(0, 120), MidiSongTimeline.MeterEvent(0, 4, 4), MidiSongTimeline.TempoEvent(bar + (2 * Ppq), 150),
            MidiSongTimeline.MeterEvent(2 * bar, 7, 8), MidiSongTimeline.TempoEvent((2 * bar) + (7 * Ppq / 2), 90), End((2 * bar) + (7 * Ppq / 2)),
        ]);
        return new SmfFile(1, Ppq, notes.Length == 0 ? [tempo] : [tempo, new SmfTrack([.. notes, End(notes[^1].Tick)])]);
    }

    private static MidiSongTimeline Read(SmfFile file) => MidiSongTimeline.Of(file, EngineRig.Spec.MinTempo, EngineRig.Spec.MaxTempo);

    private static string[] Text(IEnumerable<TimelineEntry> entries) => [.. new SongTimeline(entries).Entries.Select(e => e.ToString())];

    [Fact, Trait("Tracker", "T-19")]
    public void Every_change_of_a_file_stands_at_its_own_bar_and_beat()
    {
        MidiSongTimeline made = Read(Three());
        Assert.Equal((120.0, (4, 4)), (made.Tempo, made.Meter));
        Assert.Equal<string>(["tempo 150 at 2:3", "meter 7/8 at 3", "tempo 90 at 4"], Text(made.Entries));
        Assert.Empty(made.Lost);
    }

    // the song plays the file with the General MIDI pack (AMP5311 without it)
    [PackFact("licensed/musescore-general/MuseScore_General.sf2"), Trait("Tracker", "T-19")]
    public async Task The_notes_lie_where_the_file_has_them()
    {
        // a note at the start of every half bar of 7/8 from bar 3 on, and one over the change of tempo in bar 2
        long[] starts = [0, 6 * Ppq, 8 * Ppq, (8 * Ppq) + (7 * Ppq / 4), (8 * Ppq) + (7 * Ppq / 2)];
        SmfFile file = Three([.. starts.SelectMany((s, i) => new[] { Note(s, 60 + i, true), Note(s + 120, 60 + i, false) })]);
        MidiSongImport made = MidiSongImport.Of(file, "three", "three.mid", null, MidiSongTempo.Changes, EngineRig.Parse, EngineRig.Spec);
        Assert.Null(made.Problem);
        AmpleDocument doc = EngineRig.Parse(made.Song!);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Type == "midi");
        Assert.Equal("4", block.Parameters.Single(p => p.Name == "bars").Value);
        SongClock clock = SongClock.Of(doc.Project, 44_100);
        // what the file says in seconds: half a second a beat, 0.4 from beat 7 on, 2/3 from beat 12 on
        double[] seconds = [0, 3, 3.8, 3.8 + (1.75 * 0.4), 3.8 + (3.5 * 0.4)];
        for (int i = 0; i < starts.Length; i++)
        {
            double quarters = starts[i] / (double)Ppq;
            long frame = 0;
            while (clock.QuartersAt(frame) < quarters - 1e-9) frame += 1;
            // a tick is a 960th of a second at 120 bpm: 46 frames
            Assert.InRange(frame - (seconds[i] * 44_100), -46, 46);
        }

        using TrackerRig rig = await TrackerRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.Root, "three.mid"), SmfWriter.Write(file, SmfLimits.Standard));
        await rig.BuildAsync(made.Song!);
    }

    [Fact, Trait("Tracker", "T-19")]
    public void Without_the_changes_the_song_keeps_the_first_tempo_and_loses_its_own_later_ones()
    {
        const string song = "composition \"s\" { ample 4  tempo 100  tempo 110 at 5  master-seed 1 }\n";
        List<string> lost = [];
        (string? next, string? problem) = Read(Three()).Write(song, keep: false, EngineRig.Parse, EngineRig.Spec, lost);
        Assert.Null(problem);
        Assert.Empty(lost);
        ProjectInfo project = EngineRig.Parse(next!).Project!;
        Assert.Equal(120, project.Tempo);
        Assert.Null(project.Timeline);
        (next, _) = Read(Three()).Write(song.Replace("ample 4  tempo 100  tempo 110 at 5", "ample 3  tempo 100", StringComparison.Ordinal), keep: true, EngineRig.Parse, EngineRig.Spec, lost);
        Assert.Null(EngineRig.Parse(next!).Project!.Timeline);
        Assert.Contains("ample 4", Assert.Single(lost), StringComparison.Ordinal);
    }

    [Fact, Trait("Tracker", "T-19")]
    public void A_meter_in_the_middle_of_a_bar_ends_that_bar_and_a_strange_one_is_named()
    {
        // 3/4 after two beats of bar 2
        SmfFile cut = new(0, Ppq, [new SmfTrack([MidiSongTimeline.MeterEvent(0, 4, 4), MidiSongTimeline.MeterEvent(6 * Ppq, 3, 4), End(6 * Ppq)])]);
        Assert.Equal<string>(["meter 2/4 at 2", "meter 3/4 at 3"], Text(Read(cut).Entries));
        SmfFile strange = new(0, Ppq, [new SmfTrack([MidiSongTimeline.MeterEvent(4 * Ppq, 17, 4), End(4 * Ppq)])]);
        Assert.Empty(Read(strange).Entries);
        Assert.Contains("17/4", Assert.Single(Read(strange).Lost), StringComparison.Ordinal);
    }

    [Fact, Trait("Tracker", "T-19")]
    public void A_file_that_glides_with_thousands_of_tempos_stays_in_time_at_bar_lines()
    {
        // a tempo on every 96th tick over 400 bars: 8,000 of them, between 100 and 140
        SmfEvent[] tempos = [.. Enumerable.Range(0, 8000).Select(i => MidiSongTimeline.TempoEvent(i * 96L, 120 + (20 * (((i * 7) % 41) - 20) / 20.0)))];
        MidiSongTimeline made = Read(new SmfFile(0, Ppq, [new SmfTrack([.. tempos, End(8000 * 96L)])]));
        Assert.InRange(made.Entries.Count, 1, MidiSongTimeline.MostEntries);
        Assert.Single(made.Lost);
        SongClock clock = SongClock.Of(new ProjectInfo("t", made.Tempo, 1, 0, 4) { Timeline = new SongTimeline(made.Entries) }, 44_100);
        double seconds = tempos.Sum(e => 96.0 / Ppq * ((e.Payload[0] << 16) | (e.Payload[1] << 8) | e.Payload[2]) / 1_000_000);
        Assert.InRange((clock.BarStart(401) / 44_100.0) - seconds, -0.002, 0.002);
    }

    [Fact, Trait("Tracker", "T-20")]
    public void A_map_that_goes_out_as_midi_comes_back_the_same()
    {
        ProjectInfo project = EngineRig.Parse(
            "composition \"s\" { ample 4  tempo 128  meter 3/4  tempo 96.5 at 4:2.5  meter 7/8 at 6  tempo 150 at 9  meter 4/4 at 9  master-seed 1 }\n").Project!;
        SmfEvent[] events = [.. MidiSongTimeline.Events(project, Ppq)];
        SmfFile file = SmfReader.Parse(SmfWriter.Write(new SmfFile(0, Ppq, [new SmfTrack([.. events, End(events[^1].Tick)])]), SmfLimits.Standard), SmfLimits.Standard);
        MidiSongTimeline again = Read(file);
        Assert.Equal((128.0, (3, 4)), (again.Tempo, again.Meter));
        Assert.Equal(Text(project.Timeline!.Entries), Text(again.Entries));
    }

    [Fact, Trait("Tracker", "T-20")]
    public void A_glide_goes_out_a_step_a_beat_and_takes_as_long()
    {
        ProjectInfo project = EngineRig.Parse("composition \"s\" { ample 4  tempo 120  tempo 60 at 3 over 2  master-seed 1 }\n").Project!;
        SmfEvent[] events = [.. MidiSongTimeline.Events(project, Ppq)];
        Assert.Equal(1 + 8 + 1, events.Count(e => e.MetaType == 0x51));
        MidiSongTimeline again = Read(new SmfFile(0, Ppq, [new SmfTrack([.. events, End(events[^1].Tick)])]));
        SongClock before = SongClock.Of(project, 44_100), after = SongClock.Of(project with { Timeline = new SongTimeline(again.Entries) }, 44_100);
        Assert.InRange(after.BarStart(6) - before.BarStart(6), -4, 4);
    }

    [Fact, Trait("Tracker", "T-20")]
    public void The_midi_file_of_a_module_has_its_tempos_and_meters()
    {
        TrackerModule module = TrackerSongs.Load("turns").Module;
        TrackerMidiFile made = TrackerMidi.Write(TrackerPlayer.Prepare(module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None), CancellationToken.None);
        MidiSongTimeline read = Read(SmfReader.Parse(made.Bytes, SmfLimits.Standard));
        TrackerSongTimeline own = TrackerSongTimeline.Of(module, 1, EngineRig.Spec.MinTempo, EngineRig.Spec.MaxTempo, CancellationToken.None)!;
        Assert.Equal((own.Tempo, own.Meter), (read.Tempo, read.Meter));
        Assert.Equal(Text(own.Entries), Text(read.Entries));
        MidiSongTimeline seven = Read(SmfReader.Parse(
            TrackerMidi.Write(TrackerPlayer.Prepare(TrackerSongs.Load("seven").Module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None), CancellationToken.None).Bytes,
            SmfLimits.Standard));
        Assert.Equal((7, 8), seven.Meter);
    }
}
