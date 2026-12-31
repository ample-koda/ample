using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A seek of a live instrument in the tree (Pulse, Fuse) lets the twin find its place itself when it can do so exactly, and plays it unheard from the start up to the
/// place only when it cannot (a seek of Transcendence to 3:00 played every instrument from bar 1: 7.7 s of silence, 2026-12-16).
/// </summary>
public sealed class InstrumentInputSeekTests
{
    [Fact]
    public void A_twin_that_skips_exactly_is_moved_without_playing_up_to_the_place()
    {
        Fake twin = new(exact: true);
        InstrumentInput input = new(twin, 48000, 2);
        input.SeekTo(3_000_000);
        Assert.Equal(0, twin.Rendered);
        Assert.Equal(3_000_000, twin.Position);
        Assert.Equal(1, twin.Skips);
    }

    [Fact]
    public void A_twin_that_cannot_skip_exactly_plays_from_the_start_up_to_the_place()
    {
        Fake twin = new(exact: false);
        InstrumentInput input = new(twin, 48000, 2);
        input.SeekTo(100_000);
        Assert.Equal(100_000, twin.Rendered);
        Assert.Equal(100_000, twin.Position);
    }

    [Fact]
    public void A_place_past_the_end_is_taken_round_the_loop_first()
    {
        Fake twin = new(exact: true);
        InstrumentInput input = new(twin, 48000, 2);
        input.SeekTo(Fake.Length + 500);
        Assert.Equal(500, twin.Position);
    }

    /// <summary>A twin that its place refuses is closed: one of speech goes on working out its take otherwise.</summary>
    [Fact]
    public void A_twin_with_new_values_that_its_place_refuses_is_closed()
    {
        FuseChainVoice voice = new(new InstrumentInput(new Fake(exact: true), 48000, 2), []) { SourceBlock = "lead" };
        Fake taken = new(exact: true), refused = new(exact: true) { Channels = 1 };
        Assert.True(voice.RetuneInstrument("lead", (_, _) => taken));
        Assert.False(voice.RetuneInstrument("lead", (_, _) => refused));
        Assert.True(refused.Closed);
        Assert.False(taken.Closed);
    }

    private sealed class Fake(bool exact) : ISeekableInstrument, IDisposable
    {
        public const long Length = 10_000_000;

        public long Rendered { get; private set; }

        public int Skips { get; private set; }

        public string BlockType => "synth";

        public int Channels { get; init; } = 2;

        public bool Closed { get; private set; }

        public void Dispose() => Closed = true;

        public long LengthFrames => Length;

        public long Position { get; private set; }

        public void Render(Span<int> interleaved, int frames, int channels)
        {
            interleaved[..(frames * channels)].Clear();
            Position += frames;
            Rendered += frames;
        }

        public void Restart() => Position = 0;

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }

        public void Bend(double semitones)
        {
        }

        public bool SkipTo(long frame)
        {
            Skips++;
            Position = frame;
            return exact;
        }

        public long[] SaveState() => [];

        public void RestoreState(long[] values)
        {
        }
    }
}
