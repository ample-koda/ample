using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>What comes after a turn that came back, and what the envelope writes. No window is shown.</summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class KnobBackTests
{
    private const string Song = "composition \"b\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 1 for 1 {\n  from tune.notes -> notes\n}\n\nmixer mix {\n  gains \"-6 0\"\n  gain2 -3 dB\n  from lead.audio -> audio1\n  from lead.audio -> audio2\n}\n";

    // Pins: a click on a strip sent "default" to an input written in the list, which then took the place of the list's value
    [Theory]
    [InlineData("gain1", null)]
    [InlineData("gain2", "-3 dB")]
    public void Only_a_value_that_is_there_is_sent_back(string parameter, string? expected) => TrackerStudioRig.Run([], rig =>
    {
        File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        Func<SongDocument?>? shown = KnobTape.Shown;
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            KnobTape.Shown = () => song;
            Assert.Equal(expected, KnobTape.SoundingValue("mix", parameter));
        }
        finally
        {
            KnobTape.Shown = shown;
            song.Close();
        }
    });

    private static EnvelopeHand Hand()
    {
        EnvelopeHand hand = new(v => [("attack", v.A + " ms"), ("decay", v.D + " ms"), ("sustain", v.S + " %"), ("release", v.R + " ms")]);
        hand.Start((220, 300, 80, 200));
        return hand;
    }

    // Pins: the values it started with stayed after a write, so a drag back to them was not written
    [Fact]
    public void A_drag_back_after_a_write_is_written()
    {
        EnvelopeHand hand = Hand();
        hand.Moved((500, 300, 80, 200));
        Assert.Equal([("attack", "500 ms")], hand.Written((500, 300, 80, 200)));
        hand.Moved((220, 300, 80, 200));
        Assert.Equal([("attack", "220 ms")], hand.Written((220, 300, 80, 200)));
    }

    // Pins: during a take a handle that came back wrote nothing, so its movement was never closed
    [Fact]
    public void During_a_take_a_handle_writes_what_it_moved_also_when_it_came_back() => TrackerStudioRig.Run([], rig =>
    {
        File.WriteAllText(rig.Session.FirstSong, Song);
        SongDocument song = new(rig.Session, rig.Session.FirstSong, Song);
        Func<bool> wanted = KnobTape.Wanted;
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null, leastMs: 0);
            KnobTape.Wanted = () => true;
            KnobTape.Open(song);
            EnvelopeHand hand = Hand();
            hand.Moved((500, 300, 80, 200));
            hand.Moved((220, 300, 80, 200));
            Assert.Equal([("attack", "220 ms")], hand.Written((220, 300, 80, 200)));
            Assert.Empty(hand.Written((220, 300, 80, 200)));   // the next gesture starts with nothing moved
        }
        finally
        {
            KnobTape.Close();
            KnobTape.Wanted = wanted;
            song.Close();
        }
    });

    // Pins: a written value outside the range is shown at the end, and a move into that end wrote nothing
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_move_into_the_end_writes_when_the_shown_place_is_not_the_written_value(bool differs, int writes) => WpfThread.Run(() =>
    {
        KnobControl knob = new() { Position = 1, Differs = differs };
        int count = 0;
        knob.Committed += _ => count++;
        knob.Press(100);
        knob.LetGo();
        Assert.Equal(0, count);   // a click never writes
        knob.Press(100);
        knob.DragTo(40, false);
        knob.LetGo();
        Assert.Equal(writes, count);
    });
}
