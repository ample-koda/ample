using Ample.Audio.Midi;

namespace Ample.Engine.Tests;

/// <summary>One track of a MIDI file with the tempo, meter and key of the whole file.</summary>
public sealed class SmfTracksTests
{
    private static SmfEvent Meta(long tick, byte type, params byte[] payload) => new(tick, SmfEventKind.Meta, 0, 0, 0, type, payload);

    private static SmfEvent Note(long tick, int pitch) => new(tick, SmfEventKind.NoteOn, 0, pitch, 100, null, []);

    [Fact]
    public void A_track_keeps_its_events_and_gets_the_tempo_meter_and_key_of_the_file_once()
    {
        SmfTrack conductor = new([Meta(0, 0x51, 0x07, 0xA1, 0x20), Meta(0, 0x58, 4, 2, 24, 8), Meta(960, 0x51, 0x06, 0x1A, 0x80), Meta(960, 0x2F)]);
        SmfTrack piano = new([Note(0, 60), Note(480, 64), Meta(480, 0x2F)]);
        SmfTrack bass = new([Meta(0, 0x51, 0x07, 0xA1, 0x20), Note(0, 36), Meta(1920, 0x2F)]);
        SmfFile file = new(1, 480, [conductor, piano, bass]);
        SmfFile one = SmfTracks.SelectWithGlobalMeta(file, 2);
        SmfEvent[] events = [.. Assert.Single(one.Tracks).Events];
        Assert.Equal(2, events.Count(e => e.MetaType == 0x51));   // the tempo of the file, the one the track had already not twice
        Assert.Single(events, e => e.MetaType == 0x58);
        Assert.Single(events, e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 36);
        Assert.DoesNotContain(events, e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60);
        SmfEvent end = Assert.Single(events, e => e.MetaType == 0x2F);
        Assert.Equal(1920, end.Tick);   // the track's own end (its trailing silence) stays: one end, at the later of its own end and its last event
        Assert.Equal(events.Select(e => e.Tick).Order(), events.Select(e => e.Tick));
        Assert.Throws<ArgumentOutOfRangeException>(() => SmfTracks.SelectWithGlobalMeta(file, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SmfTracks.SelectWithGlobalMeta(file, -1));
    }

    [Fact]
    public void A_track_selector_is_all_or_a_track_of_the_file()
    {
        Assert.True(SmfTracks.TryTrack("all", 3, out int? all));
        Assert.Null(all);
        Assert.True(SmfTracks.TryTrack(string.Empty, 3, out _));
        Assert.True(SmfTracks.TryTrack("\"2\"", 3, out int? two));
        Assert.Equal(2, two);
        Assert.False(SmfTracks.TryTrack("3", 3, out _));
        Assert.False(SmfTracks.TryTrack("-1", 3, out _));
        Assert.False(SmfTracks.TryTrack("99999999999999999999", 3, out _));   // never an overflow
        Assert.False(SmfTracks.TryTrack("one", 3, out _));
    }

    [Fact]
    public void A_tempo_change_after_the_end_of_the_track_moves_the_end_to_it()
    {
        SmfTrack conductor = new([Meta(0, 0x51, 0x07, 0xA1, 0x20), Meta(3840, 0x51, 0x06, 0x1A, 0x80), Meta(3840, 0x2F)]);
        SmfTrack piano = new([Note(0, 60), Meta(480, 0x2F)]);
        SmfFile one = SmfTracks.SelectWithGlobalMeta(new SmfFile(1, 480, [conductor, piano]), 1);
        Assert.Equal(3840, Assert.Single(Assert.Single(one.Tracks).Events, e => e.MetaType == 0x2F).Tick);
    }
}
