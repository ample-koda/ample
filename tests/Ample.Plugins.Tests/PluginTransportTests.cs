using System.Text;
using System.Text.Json.Nodes;
using Ample.Plugins.Glue;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The tempo, the meter and the place in the song that go to a plugin with every block (B5), and the controllers of a clip that go to a plugin instrument (B6), in
/// Build and live from the same functions. Each test fails on main: the process message carried no transport and no controllers.
/// </summary>
public sealed class PluginTransportTests
{
    private const long Length = 1 << 22;

    private static void WaitFor(Func<bool> done) => Assert.True(SpinWait.SpinUntil(done, TimeSpan.FromSeconds(20)), "the plugin thread did not get there");

    private static JsonObject Transport(JsonArray events) => events.OfType<JsonObject>().Single(e => (string?)e["type"] == "transport");

    private static long Frame(JsonArray events) => (long)Transport(events)["frame"]!;

    [Theory]
    [InlineData(4.0, 4, 4)]
    [InlineData(3.0, 3, 4)]
    [InlineData(5.0, 5, 4)]
    [InlineData(3.5, 7, 8)]
    [InlineData(0.0, 4, 4)]
    public void A_bar_of_quarter_notes_is_written_as_a_time_signature(double beats, int num, int den) =>
        Assert.Equal((num, den), PluginTimeline.Signature(beats));

    [Fact]
    public void The_transport_event_gives_tempo_meter_and_the_place_in_frames_and_beats()
    {
        PluginTimeline timeline = new(120, 4, 22050, 88200);   // the block starts at bar 2

        JsonObject e = timeline.At(11025);

        Assert.Equal("transport", (string?)e["type"]);
        Assert.Equal(0, (int)e["at"]!);
        Assert.Equal(120.0, (double)e["tempo"]!);
        Assert.Equal(4, (int)e["num"]!);
        Assert.Equal(4, (int)e["den"]!);
        Assert.Equal(99225L, (long)e["frame"]!);
        Assert.Equal(4.5, (double)e["beats"]!, 9);
    }

    [Fact]
    public void Every_block_of_the_live_twin_carries_the_place_and_it_moves_by_one_block()
    {
        FakePluginBlocks fake = new(false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length, timeline: new PluginTimeline(120, 4, 22050, 44100));
        WaitFor(() => fake.Calls.Count >= 3);

        IReadOnlyList<(int Frames, JsonArray Events)> calls = fake.Calls;

        Assert.Equal(44100, Frame(calls[0].Events));
        Assert.Equal(44100 + calls[0].Frames, Frame(calls[1].Events));
        Assert.Equal(44100 + calls[0].Frames + calls[1].Frames, Frame(calls[2].Events));
        Assert.Equal(120.0, (double)Transport(calls[1].Events)["tempo"]!);
    }

    [Fact]
    public void A_seek_of_the_twin_sends_the_start_place_again()
    {
        FakePluginBlocks fake = new(false);
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length, timeline: new PluginTimeline(120, 4, 22050, 0));
        WaitFor(() => fake.Calls.Count >= 4);
        int before = fake.Calls.Count;

        twin.Restart();

        WaitFor(() => fake.Calls.Skip(before).Any(c => Frame(c.Events) == 0));
    }

    [Fact]
    public void An_effect_twin_moved_to_another_place_sends_that_place_and_not_the_count_from_its_start()
    {
        FakePluginEffectBlocks fake = new(0);
        using PluginLiveSession session = new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);
        using PluginLiveEffect effect = new(session, floats: true, timeline: new PluginTimeline(120, 4, 22050, 0));
        effect.ProcessFloat(new float[PluginLiveEffect.Block * 2], PluginLiveEffect.Block, 0);
        WaitFor(() => fake.Events.Count >= 1);
        Assert.Equal(0, Frame(fake.Events[0]));

        effect.SetPlace(441000);   // what the chain does on a seek, before Reset
        effect.Reset();
        int before = fake.Events.Count;
        effect.ProcessFloat(new float[PluginLiveEffect.Block * 2], PluginLiveEffect.Block, 441000);

        WaitFor(() => fake.Events.Skip(before).Any(e => Frame(e) == 441000));
    }

    // Pins: a loop lap wraps the song position of an effect twin (on main the count went on past the end of the take).
    [Fact]
    public void An_effect_twin_whose_take_loops_sends_the_place_of_the_lap_and_not_the_count_through_it()
    {
        FakePluginEffectBlocks fake = new(0);
        using PluginLiveSession session = new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);
        using PluginLiveEffect effect = new(session, floats: true, timeline: new PluginTimeline(120, 4, 22050, 0));
        effect.ProcessFloat(new float[PluginLiveEffect.Block * 2], PluginLiveEffect.Block, 0);
        WaitFor(() => fake.Events.Count >= 1);
        Assert.Equal(0, Frame(fake.Events[0]));

        effect.Wrapped(1000);   // what the chain tells the effect when the take starts over without a reset
        int before = fake.Events.Count;
        effect.ProcessFloat(new float[PluginLiveEffect.Block * 2], PluginLiveEffect.Block, 1000);

        WaitFor(() => fake.Events.Count > before);
        Assert.Equal(1000, Frame(fake.Events[before]));
    }

    [Fact]
    public void A_reset_forgets_the_loop_wrap_of_an_effect_twin()
    {
        FakePluginEffectBlocks fake = new(0);
        using PluginLiveSession session = new(new PluginSessionKey("song", "verb", "vendor.reverb", "1.0", "in:2,out:2"), fake);
        using PluginLiveEffect effect = new(session, floats: true, timeline: new PluginTimeline(120, 4, 22050, 0));
        effect.Wrapped(5000);
        effect.Reset();
        effect.ProcessFloat(new float[PluginLiveEffect.Block * 2], PluginLiveEffect.Block, 0);

        WaitFor(() => fake.Events.Count >= 1);
        Assert.Equal(0, Frame(fake.Events[0]));
    }

    [Fact]
    public void The_tempo_is_the_same_in_every_block_of_a_song_with_one_tempo()
    {
        // Build, the instrument twin and the effect twin all take the tempo from one PluginTimeline
        PluginTimeline timeline = new(120, 4, 22050, 0);

        Assert.Equal(120.0, (double)timeline.At(0)["tempo"]!, 9);
        Assert.Equal(120.0, (double)timeline.At(88200L * 40)["tempo"]!, 9);
    }

    [Fact]
    [Trait("Tracker", "T-17")]
    public void In_a_song_with_later_tempos_and_meters_every_block_says_what_holds_at_its_own_frame()
    {
        // 120 bpm in 4/4, 140 bpm from bar 3, 7/8 from bar 4: bar 3 starts at 176,400, bar 4 at 252,000 and bar 5 at 318,150
        Ample.Language.AmpleDocument song = Ample.Language.Parser.Parse(
            "composition \"x\" { ample 4  tempo 120  tempo 140 at 3  meter 4/4  meter 7/8 at 4  master-seed 1 }\n",
            Ample.Language.SpecData.FromFiles(Directory.GetFiles(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec"), "*.json", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec"), f).Replace('\\', '/'), File.ReadAllText)));
        Ample.Language.SongClock clock = Ample.Language.SongClock.Of(song.Project, 44100);
        PluginTimeline timeline = new(120, 4, 22050, 0) { Song = clock };

        void Says(long frame, double tempo, int num, int den, double beats)
        {
            JsonObject e = timeline.At(frame);
            Assert.Equal(tempo, (double)e["tempo"]!, 9);
            Assert.Equal((num, den), ((int)e["num"]!, (int)e["den"]!));
            Assert.Equal(beats, (double)e["beats"]!, 4);
            Assert.Equal(frame, (long)e["frame"]!);
        }

        Says(0, 120, 4, 4, 0);
        Says(176399, 120, 4, 4, 176399 / 22050.0);
        Says(176400, 140, 4, 4, 8);
        Says(252000, 140, 7, 8, 12);
        Says(318150, 140, 7, 8, 15.5);

        // a block that starts at bar 3 counts from there
        PluginTimeline placed = timeline with { Song = clock.From(3) };
        Assert.Equal(140.0, (double)placed.At(0)["tempo"]!, 9);
        Assert.Equal(0.0, (double)placed.At(0)["beats"]!, 9);
        Assert.Equal(7, (int)placed.At(75600)["num"]!);
    }

    [Fact]
    public void A_plugin_started_again_in_the_song_gets_the_place_the_held_notes_and_the_controllers_first()
    {
        ManualClock clock = new();
        FakePluginBlocks second = new(false);
        Breakable first = new();
        int opens = 0;
        IPluginBlocks Open(CancellationToken _) => Interlocked.Increment(ref opens) == 1 ? first : second;
        List<(int At, bool On, int Note, int Velocity)> notes = [(0, true, 60, 100), (1_000_000, false, 60, 0)];
        List<(int At, int Number, int Value)> controllers = [(100, 74, 90), (200, 1, 20), (999_999, 74, 5)];
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", Open, notes, Length, timeline: new PluginTimeline(120, 4, 22050, 0), controllers: controllers);
        twin.RestartClock = clock;
        first.Broken = true;   // before the render: with the ring full again after it, the plugin is not asked for a block any more and never fails
        twin.Render(new int[3000 * 2], 3000, 2);   // the clock of the song is at frame 3000
        WaitFor(() => twin.Failed && twin.Planned == 1);

        clock.Advance(PluginRestartSchedule.First);
        WaitFor(() => second.Calls.Count >= 1);

        JsonArray events = second.Calls[0].Events;
        Assert.Equal(2560, Frame(events));   // the block that holds frame 3000, in whole blocks of 512
        JsonObject[] sent = [.. events.OfType<JsonObject>().Where(e => (string?)e["type"] != "transport")];
        Assert.Contains(sent, e => (string?)e["type"] == "on" && (int)e["note"]! == 60 && (int)e["velocity"]! == 100 && (int)e["at"]! == 0);
        Assert.Contains(sent, e => (string?)e["type"] == "cc" && (int)e["note"]! == 74 && (int)e["value"]! == 90);
        Assert.Contains(sent, e => (string?)e["type"] == "cc" && (int)e["note"]! == 1 && (int)e["value"]! == 20);
        Assert.DoesNotContain(sent, e => (string?)e["type"] == "cc" && (int)e["value"]! == 5);   // a change that has not come yet is not told early
    }

    [Fact]
    public void A_controller_of_the_clip_goes_into_the_block_that_holds_its_frame_at_the_right_place_in_it()
    {
        FakePluginBlocks fake = new(false);
        List<(int At, int Number, int Value)> controllers = [(600, 74, 100)];
        using PluginLiveInstrument twin = PluginLiveInstrument.Over("fake", _ => fake, [], Length, controllers: controllers);
        WaitFor(() => fake.Calls.Count >= 3);

        IReadOnlyList<(int Frames, JsonArray Events)> calls = fake.Calls;

        Assert.DoesNotContain(calls[0].Events.OfType<JsonObject>(), e => (string?)e["type"] == "cc");
        JsonObject cc = calls[1].Events.OfType<JsonObject>().Single(e => (string?)e["type"] == "cc");
        Assert.Equal(74, (int)cc["note"]!);
        Assert.Equal(100, (int)cc["value"]!);
        Assert.Equal(600 - calls[0].Frames, (int)cc["at"]!);
        Assert.DoesNotContain(calls[2].Events.OfType<JsonObject>(), e => (string?)e["type"] == "cc");
    }

    [Fact]
    public void The_controllers_a_plugin_is_given_leave_out_what_the_build_applies_to_the_sound_itself()
    {
        string json = """{"notes":[],"controls":[{"cc":74,"value":"64","unit":"raw"},{"cc":7,"value":"100","unit":"raw"},{"cc":11,"value":"90","unit":"raw"}]}""";

        List<(int At, int Number, int Value)> found = PluginExpression.Of(Encoding.UTF8.GetBytes(json), 1, 88200, 44100, 88200);

        (int at, int number, int value) = Assert.Single(found);
        Assert.Equal(74, number);
        Assert.Equal(64, value);
        Assert.InRange(at, 0, 88199);
    }

    [Fact]
    public void A_clip_level_with_decimals_reaches_no_plugin_and_its_curve_stops_no_build_from_ample_4()
    {
        static byte[] Notes(string mark) => Encoding.UTF8.GetBytes(
            "{\"notes\":[],\"controls\":[{\"cc\":7,\"value\":\"auto(1:-3.5, 2:0)\",\"unit\":\"db\"" + mark + "},{\"cc\":74,\"value\":\"64\",\"unit\":\"raw\"}]}");

        Assert.Equal(74, Assert.Single(PluginExpression.Of(Notes(",\"decimals\":true"), 1, 88200, 44100, 88200)).Number);
        // ample 3: the curve of the level is refused, as it was
        Assert.Equal("AMP5371", Assert.Throws<Ample.Core.Abstractions.AmpleException>(() => PluginExpression.Of(Notes(string.Empty), 1, 88200, 44100, 88200)).DiagnosticCode);
    }

    [Fact]
    public void A_glue_plays_the_kinds_it_knows_and_leaves_out_any_other_without_an_error()
    {
        Assert.True(Ev.Known("on"));
        Assert.True(Ev.Known("cc"));
        Assert.True(Ev.Known("bend"));
        Assert.False(Ev.Known("transport"));
        Assert.False(Ev.Known("aftertouch-v9"));
    }

    [Fact]
    public void The_expression_kinds_become_the_midi_bytes_of_the_first_channel()
    {
        Assert.Equal(((byte)0xB0, (byte)74, (byte)64), new Ev(0, "cc", 74, 0, string.Empty, 64).Midi()!.Value);
        Assert.Equal(((byte)0xD0, (byte)127, (byte)0), new Ev(0, "pressure", 0, 0, string.Empty, 1).Midi()!.Value);
        Assert.Equal(((byte)0xA0, (byte)60, (byte)64), new Ev(0, "poly", 60, 0, string.Empty, 0.5).Midi()!.Value);
        Assert.Equal(((byte)0xE0, (byte)0, (byte)64), new Ev(0, "bend", 0, 0, string.Empty, 0).Midi()!.Value);   // the middle of the wheel is 8192
        Assert.Equal(((byte)0xE0, (byte)127, (byte)127), new Ev(0, "bend", 0, 0, string.Empty, 1).Midi()!.Value);
        Assert.Null(new Ev(0, "on", 60, 100, string.Empty, 0).Midi());
    }

    [Fact]
    public void A_foreign_plugin_gets_a_new_host_revision_so_takes_made_without_the_transport_are_made_again()
    {
        Assert.Equal("3", PluginRender.ForeignHostRevision);
        Assert.Equal("1", PluginRender.NativeHostRevision);
    }

    [Fact]
    public void A_clip_sends_the_pressure_of_a_note_and_the_controllers_but_not_what_the_build_applies_to_the_sound()
    {
        Assert.True(PluginExpression.SendsToPlugin("cc", 74));
        Assert.False(PluginExpression.SendsToPlugin("cc", 7));
        Assert.False(PluginExpression.SendsToPlugin("cc", 11));
        Assert.False(PluginExpression.SendsToPlugin("bend", 0));   // PitchBend.Apply bends the sound of every block: sent as well it would bend twice
        Assert.True(PluginExpression.SendsToPlugin("poly", 60));
        JsonObject poly = PluginExpression.Event(5, PluginExpression.PolyBase + 60, 127);
        Assert.Equal(("poly", 60, 1.0), ((string?)poly["type"], (int)poly["note"]!, (double)poly["value"]!));
        Assert.Equal("cc", (string?)PluginExpression.Event(5, 74, 64)["type"]);
    }

    [Fact]
    public void The_expression_kinds_become_the_controller_numbers_and_unit_values_of_a_vst3_midi_mapping()
    {
        Assert.Equal((74, 64 / 127.0), new Ev(0, "cc", 74, 0, string.Empty, 64).Vst3Controller()!.Value);
        Assert.Equal((128, 1.0), new Ev(0, "pressure", 0, 0, string.Empty, 1).Vst3Controller()!.Value);
        Assert.Equal((129, 0.5), new Ev(0, "bend", 0, 0, string.Empty, 0).Vst3Controller()!.Value);   // the middle of the wheel is half of the parameter
        Assert.Equal((129, 0.0), new Ev(0, "bend", 0, 0, string.Empty, -3).Vst3Controller()!.Value);
        Assert.Null(new Ev(0, "poly", 60, 0, string.Empty, 0.5).Vst3Controller());
        Assert.Null(new Ev(0, "on", 60, 100, string.Empty, 0).Vst3Controller());
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks = new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero).UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Volatile.Read(ref ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class Breakable : IPluginBlocks
    {
        private volatile bool broken;

        public bool Broken
        {
            set => broken = value;
        }

        public int Latency => 0;

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) =>
            broken ? throw new IOException("gone") : Task.FromResult(new float[frames * 2]);

        public void Dispose()
        {
            // nothing to end
        }
    }
}
