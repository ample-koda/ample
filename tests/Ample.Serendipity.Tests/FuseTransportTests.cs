using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The transport of Fuse (W13, W38): a live instrument that seeks is where it would have been, and notes played live become clip notes.</summary>
public sealed class FuseTransportTests
{
    private static readonly byte[] Notes = System.Text.Encoding.UTF8.GetBytes(
        "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":2,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":1.5,\"beats\":3,\"pitch\":67,\"velocity\":90,\"pan\":30}]}");

    private static InstrumentInput Input()
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["wave"] = "saw", ["detune"] = "8" };
        IStreamingInstrument synth = StreamingInstruments.Create("synth", n => values.GetValueOrDefault(n, string.Empty), Notes, Ample.Testing.TwinTimings.Sixteen(1, 96000, 48000, 48000), 2)!;
        return new InstrumentInput(synth, 48000, 2);
    }

    [Fact]
    public void A_live_instrument_that_seeks_gives_the_frames_it_would_have_played_there()
    {
        InstrumentInput straight = Input(), sought = Input();
        int[] all = new int[2 * 60000];
        for (int at = 0; at < 60000;) at += straight.Pull(all.AsSpan(at * 2), Math.Min(4096, 60000 - at));
        sought.SeekTo(37777);   // inside both notes, one of them panned
        int[] rest = new int[2 * (60000 - 37777)];
        for (int at = 0; at < rest.Length / 2;) at += sought.Pull(rest.AsSpan(at * 2), Math.Min(4096, (rest.Length / 2) - at));
        Assert.Equal(all.AsSpan(37777 * 2).ToArray(), rest);
        Assert.Equal(60000, sought.NextFrame());
    }

    [Fact]
    public void A_seek_after_several_laps_lands_where_the_song_is_in_the_loop()
    {
        // Z67: the mix clock keeps counting while the take loops; every input takes the song frame modulo its own loop
        InstrumentInput first = Input(), later = Input();
        long length = first.Instrument.LengthFrames;
        first.SeekTo(37777);
        later.SeekTo((3 * length) + 37777);
        int[] x = new int[2 * 4096], y = new int[2 * 4096];
        first.Pull(x, 4096);
        later.Pull(y, 4096);
        Assert.Equal(x, y);
    }

    [Fact]
    public void A_note_held_over_two_laps_of_the_session_clock_gives_three_parts()
    {
        // Z71: the frames of a recording come from its own clock and only grow; each lap the note sounds in is a part, on that lap's beats
        (long, int, int)[] played = [(84000, 60, 100), (96000 + 96000 + 12000, 60, 0)];
        IReadOnlyList<ToolNote> notes = FuseRecording.ToNotes(played, 24000, 999_999, loopFrames: 96000);
        Assert.Equal([new ToolNote(0, 4, 60, 100), new ToolNote(0, 0.5, 60, 100), new ToolNote(3.5, 0.5, 60, 100)], notes);   // two parts at beat 0: the whole second lap, then the third
    }

    [Fact]
    public void Notes_played_live_become_clip_notes_in_beats()
    {
        (long, int, int)[] played =
        [
            (0, 60, 100),        // on at beat 0
            (12000, 64, 80),     // on at beat 0.5 (24000 frames a beat)
            (24000, 60, 0),      // 60 off after one beat
            (36000, 64, 90),     // 64 struck again: the first one ends here
            (60000, 64, 0),
            (72000, 67, 70),     // still held when the recording stops
        ];
        IReadOnlyList<ToolNote> notes = FuseRecording.ToNotes(played, 24000, 96000);
        Assert.Equal(
            [new ToolNote(0, 1, 60, 100), new ToolNote(0.5, 1, 64, 80), new ToolNote(1.5, 1, 64, 90), new ToolNote(3, 1, 67, 70)],
            notes);
    }
}
