using Ample.Audio.Streaming;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The threads that send MIDI: a fault of any kind ends no program and no other output, what is held down is let go of, and it is told once. Time is a number, but for the thread of one port.
/// </summary>
[Collection(MeasuredAlone.Name)]   // who is told of a fault is one for the whole process
public sealed class MidiOutFaultTests : IDisposable
{
    private const long Second = 1_000_000;
    private readonly Action<string, Exception>? before = LiveFault.Told;
    private readonly List<string> told = [];

    public MidiOutFaultTests() => LiveFault.Told = (what, _) => { lock (told) told.Add(what); };

    public void Dispose() => LiveFault.Told = before;

    private static MidiOutLine Line(string port, params int[] pitches) =>
        new(port, 0, true, [([.. pitches.Select(p => new SungNote(0, 4, p, 100)), new SungNote(1, 4, 72, 100), new SungNote(2, 4, 74, 100)], 1)]);

    [Fact]
    public void A_fault_lets_go_of_every_note_and_the_line_is_silent_until_the_song_jumps()
    {
        Ports ports = new();
        long now = 0;
        using MidiOutEngine engine = new(ports, () => now, Second, threaded: false);
        engine.Use([Line("Bad", 60, 64), Line("Good", 60)]);
        engine.Song.Observe(true, 0, 60, 0);
        engine.Tick();
        ports.Fails = (port, m) => port == "Bad" && m.StartsWith("90 48", StringComparison.Ordinal);
        for (now = 100_000; now <= 1_500_000; now += 100_000) engine.Tick();
        // the note that failed too: it may sound
        Assert.Equal(["80 3C 00", "80 40 00", "80 48 00", "FC"], ports.Of("Bad").Where(m => m[0] == '8' || m == "FC").Order());
        Assert.Contains("90 48 64", ports.Of("Good"));
        int sent = ports.Of("Bad").Count;
        ports.Fails = (_, _) => false;
        for (; now <= 2_500_000; now += 100_000) engine.Tick();
        Assert.Equal(sent, ports.Of("Bad").Count);
        Assert.Equal("MIDI to Bad is silent until the song starts, stops or jumps", Assert.Single(told));
        engine.Song.Observe(true, 0, 60, now);   // back to the start
        engine.Tick();
        Assert.Contains("90 3C 64", ports.Of("Bad").Skip(sent));
    }

    [Fact]
    public void A_note_that_cannot_be_let_go_of_is_tried_again_and_the_others_are_let_go_of()
    {
        Ports ports = new() { Fails = (_, m) => m == "80 40 00" };
        long now = 0;
        using MidiOutEngine engine = new(ports, () => now, Second, threaded: false);
        engine.Use([Line("Synth", 60, 64, 67)]);
        engine.Song.Observe(true, 0, 60, 0);
        engine.Tick();
        now = 100_000;
        engine.Song.Observe(false, 0, 60, now);
        engine.Tick();
        Assert.Subset(ports.Of("Synth").ToHashSet(), new HashSet<string> { "80 3C 00", "80 43 00", "FC" });
        int tries = ports.Tried;
        for (now = 200_000; now < 1_000_000; now += 100_000) engine.Tick();
        Assert.Equal(tries, ports.Tried);   // not again in every pass
        ports.Fails = (_, _) => false;
        for (; now <= 1_200_000; now += 100_000) engine.Tick();
        Assert.Contains("80 40 00", ports.Of("Synth"));
        Assert.Single(told);
    }

    [Fact]
    public void A_line_that_plays_again_is_not_cut_by_the_letting_go_of_before()
    {
        Ports ports = new();
        long now = 0;
        using MidiOutEngine engine = new(ports, () => now, Second, threaded: false);
        engine.Use([Line("Synth", 60)]);   // beat 0 to 4, at 60 beats a minute
        engine.Song.Observe(true, 0, 60, 0);
        engine.Tick();
        ports.Fails = (_, m) => m[0] == '8' || m == "FC" || m.StartsWith("90 48", StringComparison.Ordinal);
        for (now = 100_000; now <= 1_000_000; now += 100_000) engine.Tick();   // the note at beat 1 fails, and nothing can be let go of
        ports.Fails = (_, _) => false;
        now = 1_300_000;
        engine.Song.Observe(true, 0, 60, now);   // back to the start, before that is tried again
        engine.Tick();
        Assert.Contains("80 3C 00", ports.Of("Synth"));   // the old note is let go of at the jump
        int sent = ports.Of("Synth").Count;
        for (; now <= 2_800_000; now += 100_000) engine.Tick();
        Assert.Equal(["90 48 64"], ports.Of("Synth").Skip(sent));   // the next note only: no stop, no note cut
    }

    [Fact]
    public void Other_lines_or_the_end_do_not_throw_at_who_asks_for_them()
    {
        Ports ports = new() { Fails = (_, m) => m[0] == '8' || m == "FC" };
        MidiOutEngine engine = new(ports, () => 0, Second, threaded: false);
        engine.Use([Line("Synth", 60)]);
        engine.Song.Observe(true, 0, 60, 0);
        engine.Tick();
        engine.Use([Line("Other", 60)]);
        engine.Tick();
        Assert.Contains("90 3C 64", ports.Of("Other"));
        engine.Dispose();
        Assert.False(engine.Active);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_driver_that_fails_in_another_way_ends_its_output_and_not_the_program(bool atOpen)
    {
        string port = "Port " + atOpen;
        for (int i = 0; i < 2; i++)
        {
            OutputSender sender = new(port, () => atOpen ? throw new NotSupportedException() : new Broken(), _ => { });
            Assert.True(sender.Post([0x90, 60, 100]));
            Assert.True(SpinWait.SpinUntil(() => sender.Refused, 10_000));
            sender.End(gone: false);
            Assert.True(sender.Ended(10_000));
            Assert.False(sender.Post([0x80, 60, 0]));
        }

        Assert.Equal("MIDI out: " + port + " failed; the output is tried again", Assert.Single(told));   // the second try says nothing new
    }

    private sealed class Broken : IMidiOutput
    {
        public void Send(int raw) => throw new NotSupportedException();

        public void Send(byte[] message) => throw new NotSupportedException();

        public void Dispose() => throw new NotSupportedException();
    }

    private sealed class Ports : IMidiPorts
    {
        private readonly List<(string Port, string Message)> sent = [];

        public Func<string, string, bool> Fails { get; set; } = (_, _) => false;

        public int Tried { get; private set; }

        public event Action<LiveMidiMessage>? Received { add { } remove { } }

        public event Action<string, byte[]>? SysExReceived { add { } remove { } }

        public event Action? Changed { add { } remove { } }

        IReadOnlyList<MidiPortInfo> IMidiPorts.Ports => [];

        // without the clocks: the notes, start and stop
        public List<string> Of(string port) => [.. sent.Where(s => s.Port == port && s.Message != "F8").Select(s => s.Message)];

        public bool Send(string port, ReadOnlySpan<byte> message)
        {
            string text = string.Join(' ', message.ToArray().Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
            if (text != "F8") Tried++;
            if (Fails(port, text)) throw new NotSupportedException();
            sent.Add((port, text));
            return true;
        }
    }
}
