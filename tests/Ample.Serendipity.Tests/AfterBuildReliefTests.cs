using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>When the Studio gives memory back: only after a build, and only when nothing plays, records, builds or is held.</summary>
public sealed class AfterBuildReliefTests
{
    private const int NoteOn = 0x90 | (60 << 8) | (100 << 16), NoteOff = 0x80 | (60 << 8), PedalDown = 0xB0 | (64 << 8) | (127 << 16), PedalUp = 0xB0 | (64 << 8);

    [Fact]
    public void Without_a_build_nothing_happens()
    {
        Clock clock = new();
        AfterBuildRelief relief = new(() => null, clock);
        clock.Now += TimeSpan.FromHours(1);
        Assert.False(relief.Look());
    }

    [Fact]
    public void It_waits_until_nothing_went_on_for_the_whole_quiet_time_and_then_runs_once()
    {
        Clock clock = new();
        string? busy = "sound";
        AfterBuildRelief relief = new(() => busy, clock);
        relief.Ended();
        Assert.Equal(0, LooksUntilTrue(relief, clock, 600));   // it plays for ten minutes
        busy = null;
        Assert.Equal(0, LooksUntilTrue(relief, clock, 9));
        busy = "sound";
        Assert.False(relief.Look());   // a short sound starts the quiet time again
        busy = null;
        Assert.Equal(11, LooksUntilTrue(relief, clock, 60));
        Assert.False(relief.Waiting);
        Assert.Equal(0, LooksUntilTrue(relief, clock, 60));
        relief.Ended();
        Assert.Equal(11, LooksUntilTrue(relief, clock, 60));
    }

    [Theory]
    [InlineData(true, 61)]
    [InlineData(false, 0)]
    public void Someone_who_works_on_without_a_rest_gets_it_in_a_short_one_when_the_studio_is_large(bool large, int expected)
    {
        Clock clock = new();
        DateTimeOffset start = clock.Now;
        // a click every five seconds: never ten quiet seconds
        string? Busy() => (clock.Now - start).TotalSeconds % 5 < 1 ? "input" : null;
        AfterBuildRelief relief = new(Busy, clock, () => large);
        relief.Ended();
        int looks = LooksUntilTrue(relief, clock, 300);
        if (expected == 0)
        {
            Assert.Equal(0, looks);
            Assert.True(relief.Waiting);
        }
        else
        {
            Assert.InRange(looks, expected, expected + 5);
        }
    }

    [Fact]
    public void A_large_studio_that_plays_is_left_alone_and_builds_in_a_row_do_not_start_the_wait_again()
    {
        Clock clock = new();
        string? busy = "sound";
        AfterBuildRelief relief = new(() => busy, clock, () => true);
        relief.Ended();
        Assert.Equal(0, LooksUntilTrue(relief, clock, 600));
        relief.Ended();
        Assert.Equal("sound", relief.HeldBy);
        Assert.True(relief.Waited >= AfterBuildRelief.Patience);
        busy = null;
        Assert.InRange(LooksUntilTrue(relief, clock, 60), 2, 4);
        Assert.Equal(TimeSpan.Zero, relief.Waited);
    }

    [Fact]
    public void A_sound_device_that_plays_is_seen_and_one_that_is_gone_is_not_kept()
    {
        StudioActivity activity = new(new Clock());
        Device device = new();
        activity.Add(device);
        Assert.Null(activity.Now(TimeSpan.Zero));
        device.Sounding = true;
        Assert.Equal("sound", activity.Now(TimeSpan.Zero));
        GC.KeepAlive(device);
    }

    [Fact]
    public void A_key_that_is_held_counts_until_it_is_let_go_and_the_quiet_time_starts_at_the_last_message()
    {
        Clock clock = new();
        StudioActivity activity = new(clock);
        activity.Midi("a", NoteOn);
        clock.Now += TimeSpan.FromMinutes(9);
        Assert.Equal("keys", activity.Now(TimeSpan.FromSeconds(10)));
        activity.Midi("a", NoteOff);
        Assert.Equal("midi", activity.Now(TimeSpan.FromSeconds(10)));
        clock.Now += TimeSpan.FromSeconds(10);
        Assert.Null(activity.Now(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void The_sustain_pedal_holds_a_closed_input_does_not_and_a_note_off_that_never_came_ends()
    {
        Clock clock = new();
        StudioActivity activity = new(clock);
        activity.Midi("a", PedalDown);
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.Equal("keys", activity.Now(TimeSpan.Zero));
        activity.Midi("a", PedalUp);
        Assert.Null(activity.Now(TimeSpan.Zero));
        activity.Midi("a", NoteOn);
        activity.MidiClosed("a");
        Assert.Null(activity.Now(TimeSpan.Zero));
        activity.Midi("b", NoteOn);
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.Null(activity.Now(TimeSpan.Zero));
    }

    [Fact]
    public void A_midi_clock_is_no_playing()
    {
        StudioActivity activity = new(new Clock());
        activity.Midi("a", 0xF8);
        activity.Midi("a", 0xFE);
        Assert.Null(activity.Now(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void Two_builds_side_by_side_are_a_build_until_both_ended()
    {
        StudioActivity activity = new(new Clock());
        int ended = 0;
        activity.BuildEnded += () => ended++;
        activity.BuildStarts();
        activity.BuildStarts();
        activity.BuildEnds();
        Assert.Equal("build", activity.Now(TimeSpan.Zero));
        activity.BuildEnds();
        Assert.Null(activity.Now(TimeSpan.Zero));
        Assert.Equal(2, ended);
    }

    [Fact]
    public void Every_class_that_opens_a_sound_device_or_a_midi_input_reports_it()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src", "Ample.Serendipity"))) root = Path.GetDirectoryName(root) ?? throw new DirectoryNotFoundException("src/Ample.Serendipity");
        int sound = 0, midi = 0;
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src", "Ample.Serendipity"), "*.cs", SearchOption.AllDirectories))
        {
            string text = File.ReadAllText(file);
            if (text.Contains("new WasapiOut(", StringComparison.Ordinal) || text.Contains("new WasapiCapture(", StringComparison.Ordinal))
            {
                sound++;
                Assert.True(text.Contains("StudioActivity.Shared.Add(this)", StringComparison.Ordinal), file + " opens a sound device and does not report to StudioActivity");
            }

            if (text.Contains("new MidiIn(", StringComparison.Ordinal) || text.Contains("new WindowsMidiInput.WinMm()", StringComparison.Ordinal))
            {
                midi++;
                bool told = text.Contains("StudioActivity.Shared.Midi(", StringComparison.Ordinal) || text.Contains("activity.Midi(input, raw)", StringComparison.Ordinal);
                Assert.True(told, file + " opens a MIDI input and does not report to StudioActivity");
            }
        }

        Assert.True(sound >= 5 && midi >= 2, $"{sound} sound and {midi} MIDI classes found: the check looks for the wrong text");
    }

    // one look a second; the number of the look that said yes, or 0
    private static int LooksUntilTrue(AfterBuildRelief relief, Clock clock, int looks)
    {
        for (int i = 1; i <= looks; i++)
        {
            if (relief.Look()) return i;
            clock.Now += TimeSpan.FromSeconds(1);
        }

        return 0;
    }

    private sealed class Device : ISoundDevice
    {
        public bool Sounding { get; set; }
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
