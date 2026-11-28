using Ample.Audio.Midi;

namespace Ample.Core.Tests.Instruments;

/// <summary>The SoundFont fixtures of the twin tests (W19): two fonts made in code and a MIDI file, shared by the engine and the Studio tests.</summary>
internal static class Sf2Songs
{
    /// <summary>
    /// A font with two zones: a looped tone panned left with reverb and chorus sends, a resonant filter, an attack, a release, a vibrato and a tremolo
    /// (keys 0-63); and a one-shot hit in exclusive class 3 (keys 64-127). Presets 0 and 5 of bank 0 play it.
    /// </summary>
    internal static byte[] Rich()
    {
        Sf2Fixture.Zone low = new(
            (Sf2Fixture.KeyRange, Sf2Fixture.Range(0, 63)), (8, 7000), (9, 60), (13, 20), (6, 30), (15, 150), (16, 200), (17, -300), (34, -8000), (38, -2000),
            (Sf2Fixture.SampleModes, 1), (Sf2Fixture.SampleId, 0));
        Sf2Fixture.Zone high = new((Sf2Fixture.KeyRange, Sf2Fixture.Range(64, 127)), (57, 3), (36, -3000), (37, 200), (Sf2Fixture.SampleId, 1));
        Sf2Fixture.Zone preset = new((Sf2Fixture.Instrument, 0));
        return Sf2Fixture.Build(
            [("tone", 512, (32u, 480u), 60), ("hit", 3000, (0u, 0u), 72)], [("lead", [low, high])], [("Piano", 0, 0, [preset]), ("Lead", 5, 0, [preset])]);
    }

    /// <summary>A mono font: one looped tone, nothing panned.</summary>
    internal static byte[] Plain() => Sf2Fixture.Build(
        [("tone", 512, (32u, 480u), 60)], [("i", [new Sf2Fixture.Zone((Sf2Fixture.SampleModes, 1), (Sf2Fixture.SampleId, 0))])],
        [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])]);

    /// <summary>A MIDI file at 120 BPM (a bar of two seconds at 4/4 is near the song's bar): two channels, a pedal, a bend and a volume change.</summary>
    internal static SmfFile Song()
    {
        List<SmfEvent> events = [new(0, SmfEventKind.Meta, 0, 0, 0, 0x51, [0x07, 0xA1, 0x20])];
        void Note(long at, long length, int channel, int pitch, int velocity)
        {
            events.Add(new SmfEvent(at, SmfEventKind.NoteOn, channel, pitch, velocity, null, []));
            events.Add(new SmfEvent(at + length, SmfEventKind.NoteOff, channel, pitch, 0, null, []));
        }

        Note(0, 960, 0, 48, 110);
        Note(0, 960, 0, 55, 100);
        Note(480, 1440, 1, 72, 90);
        Note(1700, 900, 0, 60, 127);
        Note(2000, 400, 1, 76, 60);
        Note(3000, 2000, 0, 41, 120);
        events.Add(new SmfEvent(240, SmfEventKind.ControlChange, 0, 64, 127, null, []));
        events.Add(new SmfEvent(1200, SmfEventKind.ControlChange, 0, 64, 0, null, []));
        events.Add(new SmfEvent(2100, SmfEventKind.PitchBend, 1, 0, 90, null, []));
        events.Add(new SmfEvent(3500, SmfEventKind.ControlChange, 0, 7, 60, null, []));
        events.Add(new SmfEvent(5200, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
        return new SmfFile(0, 480, [new SmfTrack([.. events.OrderBy(e => e.Tick)])]);
    }
}
