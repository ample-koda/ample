using System.Buffers.Binary;
using Ample.Core.Abstractions;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>What the program around a player can do with it: hear of every row, steer it, play notes by ear, and give it plugins of the
/// machine.</summary>
public class PlayerTests
{
    private const string Head = "tracker 1\nformat it\nchannel 1 pan 128\nchannel 2 pan 128\nsample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\n";
    private const string Song = "pattern 0 rows 16 {\n  0 1 C-5 01\n  8 1 E-5 01 v40\n}\nsequence 1 { 0 } speed 6\n";
    private static readonly TrackerPlayOptions Cut = new() { Tail = TrackerTail.Cut };

    private sealed class Rows : ITrackerEvents
    {
        internal List<TrackerPosition> All { get; } = [];

        public void Row(in TrackerPosition position) => All.Add(position);
    }

    private sealed class Curves(int channel, TrackerControl what, Func<long, float> value) : ITrackerControls
    {
        public bool Has(int channel1, TrackerControl what1) => channel1 == channel && what1 == what;

        public void Fill(int channel1, TrackerControl what1, long frame, Span<float> values)
        {
            for (int i = 0; i < values.Length; i++) values[i] = value(frame + i);
        }
    }

    [Theory]
    [InlineData("mod")]
    [InlineData("xm")]
    [InlineData("mptm")]
    [Trait("Matrix", "KP-18")]
    [Trait("Speed", "Slow")]
    public void The_player_tells_of_every_row_at_its_frame(string name)
    {
        TrackerPlan plan = Songs.Plan(name);
        Rows rows = new();
        TrackerPlayer player = new(plan, null, rows);
        Songs.Next(player, plan.LengthFrames, 700);
        IReadOnlyList<TrackerRowTime> wanted = TrackerTimeline.Rows(plan, CancellationToken.None);
        Assert.Equal(wanted.Select(r => (r.Frame, r.Order, r.Pattern, r.Row, r.Pass, r.Speed, r.TempoTenThousandths)),
            rows.All.Select(p => (p.Frame, p.Order, p.Pattern, p.Row, p.Pass, p.Speed, p.TempoTenThousandths)));
        player.Restart();
        Assert.Equal(0, player.Position);
        Assert.False(player.SkipTo(100));
        Songs.Next(player, 100);
        Assert.True(player.SkipTo(0));
        Songs.Same(Songs.Whole(plan).AsSpan(0, 20000), Songs.Next(player, 10000), name);
    }

    [Fact]
    [Trait("Matrix", "KC-01")]
    public void Curves_from_outside_move_the_volume_the_pan_and_the_pitch()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Head + Song, "curves"), Cut);
        float[] plain = Songs.Whole(plan);

        // a half everywhere, of the module and of the channel
        float[] half = [.. plain.Select(x => x * 0.5f)];
        foreach (int channel in new[] { 0, 1 }) Songs.Near(half, With(new Curves(channel, TrackerControl.Gain, _ => 0.5f)), 1e-7, $"gain of {channel}");
        Songs.Same(plain, With(new Curves(2, TrackerControl.Gain, _ => 0)), "another channel");

        // a line, frame for frame, also over the edges of blocks
        float[] line = With(new Curves(1, TrackerControl.Gain, f => f / 100000f));
        for (int i = 0; i < plain.Length; i += 2) Assert.InRange(line[i], (plain[i] * (i / 2) / 100000f) - 1e-6f, (plain[i] * (i / 2) / 100000f) + 1e-6f);

        // to one side; the law of IT keeps the sum of both sides
        float[] left = With(new Curves(1, TrackerControl.Pan, _ => -1f)), whole = With(new Curves(0, TrackerControl.Pan, _ => -1f));
        for (int i = 0; i < plain.Length; i += 2)
        {
            Assert.InRange(left[i], (plain[i] * 2) - 1e-6f, (plain[i] * 2) + 1e-6f);
            Assert.Equal(0, left[i + 1]);
            Assert.Equal(plain[i], whole[i]);
            Assert.Equal(0, whole[i + 1]);
        }

        // an octave up reads the wave twice as fast: the same as a note an octave higher
        float[] octave = With(new Curves(1, TrackerControl.Pitch, _ => 1200f));
        float[] written = Songs.Whole(Songs.Plan(CaseFiles.Module(Head + Song.Replace("C-5", "C-6", StringComparison.Ordinal).Replace("E-5", "E-6", StringComparison.Ordinal), "octave"), Cut));
        Songs.Near(written.AsSpan(0, 4000), octave.AsSpan(0, 4000), 1e-3, "an octave");
        Assert.False(plain.AsSpan().SequenceEqual(With(new Curves(1, TrackerControl.Cutoff, _ => -60f))));

        float[] With(ITrackerControls controls)
        {
            TrackerPlayer player = new(plan, null, null, controls);
            return Songs.Next(player, plan.LengthFrames);
        }
    }

    [Fact]
    [Trait("Matrix", "KC-02")]
    public void A_note_by_ear_is_heard_and_leaves_the_song_as_it_was()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Head + Song, "ear"), Cut);
        float[] plain = Songs.Whole(plan);
        TrackerPlayer player = new(plan);
        Songs.Same(plain.AsSpan(0, 2000), Songs.Next(player, 1000), "before");
        player.PlayNote(1, new TrackerCell(68, 1, 0, 0, 0, 0));
        Assert.False(plain.AsSpan(2000, 20000).SequenceEqual(Songs.Next(player, 10000)));
        Assert.Equal(2, player.VoicesInUse);
        long[] state = player.SaveState();
        TrackerPlayer clean = new(plan);
        clean.Advance(11000, CancellationToken.None);
        Assert.Equal(clean.SaveState(), state);
        player.StopNote(1);
        Songs.Next(player, 1000);
        Assert.Equal(1, player.VoicesInUse);
        Songs.Same(plain.AsSpan(24000), Songs.Next(player, plan.LengthFrames - 12000), "after");
        Assert.Throws<ArgumentOutOfRangeException>(() => player.PlayNote(65, default));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.SetMute(0, true));
    }

    [Fact]
    [Trait("Matrix", "KC-03")]
    public void The_loudest_sound_of_every_channel_is_told_once()
    {
        TrackerPlayer player = new(Songs.Plan(CaseFiles.Module(Head + Song, "peaks"), Cut));
        float[] sound = Songs.Next(player, 4000), peaks = new float[4];
        player.ChannelPeaks(peaks);
        Assert.Equal(sound.Max(x => Math.Abs(x)), peaks[0], 1e-6f);
        Assert.Equal([0f, 0f, 0f], peaks[1..]);
        player.ChannelPeaks(peaks);
        Assert.Equal(0, peaks[0]);
    }

    [Fact]
    [Trait("Matrix", "KC-04")]
    public void Options_outside_their_range_and_states_over_the_limit_are_refused()
    {
        TrackerModule module = CaseFiles.Module(Head + Song, "limits");
        foreach (TrackerPlayOptions wrong in new[]
        {
            Cut with { SampleRate = 7999 }, Cut with { Sequence = 1 }, Cut with { StartOrder = 1 }, Cut with { StereoSeparation = 201 }, Cut with { Profile = "no-such" },
            Cut with { TempoFactor = new Rational(5, 1) }, Cut with { LaneOfChannel = [9] }, Cut with { MaxFrames = 0 }, Cut with { TailSeconds = 601 },
            Cut with { Notes = [new TrackerOutsideNote(5, 1, default, true), new TrackerOutsideNote(4, 1, default, true)] },
            Cut with { Notes = [new TrackerOutsideNote(5, 1, new TrackerCell(61, 1, 0, 0, 0, 0), false, 12001)] },
        })
        {
            Assert.ThrowsAny<ArgumentException>(() => TrackerPlayer.Prepare(module, wrong, TrackerLimits.Default, CancellationToken.None));
        }

        TrackerPlan small = TrackerPlayer.Prepare(module, Cut, TrackerLimits.Default with { MaxStateBytes = 100 }, CancellationToken.None);
        Assert.Equal("AMP5800", Assert.Throws<AmpleException>(() => new TrackerPlayer(small).SaveState()).DiagnosticCode);
    }

    [Fact]
    [Trait("Matrix", "KC-05")]
    public void A_note_from_outside_sounds_higher_by_its_cents_until_the_next_note_or_bend()
    {
        TrackerModule module = CaseFiles.Module(Head + "pattern 0 rows 16 {\n}\nsequence 1 { 0 } speed 6\n", "bends");
        TrackerCell low = new(61, 1, 0, 0, 0, 0), high = low with { Note = 73 };
        float[] octave = With(new TrackerOutsideNote(0, 1, high, false)), plain = With(new TrackerOutsideNote(0, 1, low, false));
        Songs.Near(octave.AsSpan(0, 4000), With(new TrackerOutsideNote(0, 1, low, false, 1200)).AsSpan(0, 4000), 1e-3, "an octave");

        // an empty cell only bends: the note is not struck again, and the bend is there at the next tick
        float[] bent = With(new(0, 1, low, false), new(4000, 1, default, false, 1200));
        Songs.Same(plain.AsSpan(0, 8000), bent.AsSpan(0, 8000), "before the bend");
        Assert.False(plain.AsSpan(10000, 4000).SequenceEqual(bent.AsSpan(10000, 4000)));

        // the bend belongs to the note: the next one has its own
        TrackerPlan plan = Of(new(0, 1, low, false, 700), new(9000, 1, low, false));
        TrackerPlan none = Of(new(0, 1, low, false), new(9000, 1, low, false));
        Songs.Same(Songs.Whole(none).AsSpan(24000, 8000), Songs.Whole(plan).AsSpan(24000, 8000), "the note after it");
        Assert.NotEqual(none.Options.Identity, plan.Options.Identity);

        TrackerPlan Of(params TrackerOutsideNote[] notes) =>
            TrackerPlayer.Prepare(module, Cut with { Tail = TrackerTail.Ring, TailSeconds = 1, PlayPatterns = false, Notes = [.. notes] }, TrackerLimits.Default, CancellationToken.None);
        float[] With(params TrackerOutsideNote[] notes) => Songs.Whole(Of(notes));
    }

    /// <summary>A plugin that only waits: what goes in comes out some frames later. As an instrument it gives a click for a note.</summary>
    private sealed class Waiting(int latency, bool hasState, bool? instrument = null) : ITrackerPlugins
    {
        private readonly float[] line = new float[Math.Max(1, latency) * 2];
        private float click;
        private int at;

        internal List<(long Block, TrackerPluginEvent Event)> Events { get; } = [];

        internal long Blocks { get; private set; }

        public bool Exact => true;

        public bool Has(int slot) => slot == 1;

        public bool? IsInstrument(int slot) => instrument;

        public int Latency(int slot) => latency;

        public void Send(int slot, in TrackerPluginEvent e)
        {
            Events.Add((Blocks, e));
            if (e.Kind == TrackerPluginEventKind.NoteOn) click = 1;
        }

        public void Process(int slot, ReadOnlySpan<float> inputStereo, Span<float> outputStereo, int frames)
        {
            Assert.Equal(512, frames);
            for (int i = 0; i < frames * 2; i++)
            {
                float now = inputStereo[i] + (i < 2 ? click : 0);
                outputStereo[i] = latency == 0 ? now : line[at];
                if (latency == 0) continue;
                line[at] = now;
                at = (at + 1) % line.Length;
            }

            click = 0;
            Blocks++;
        }

        public void Reset(int slot)
        {
            Array.Clear(line);
            at = 0;
            click = 0;
        }

        public byte[]? SaveState(int slot)
        {
            if (!hasState) return null;
            byte[] state = new byte[8 + (line.Length * 4)];
            BinaryPrimitives.WriteInt32LittleEndian(state, at);
            BinaryPrimitives.WriteSingleLittleEndian(state.AsSpan(4), click);
            for (int i = 0; i < line.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(state.AsSpan(8 + (i * 4)), line[i]);
            return state;
        }

        public bool RestoreState(int slot, byte[] state)
        {
            if (state.Length != 8 + (line.Length * 4)) return false;
            at = BinaryPrimitives.ReadInt32LittleEndian(state);
            click = BinaryPrimitives.ReadSingleLittleEndian(state.AsSpan(4));
            for (int i = 0; i < line.Length; i++) line[i] = BinaryPrimitives.ReadSingleLittleEndian(state.AsSpan(8 + (i * 4)));
            return true;
        }
    }

    private static string Plugged(string channel) =>
        Head.Replace("channel 1 pan 128", channel, StringComparison.Ordinal) + "plugin 1 \"wait\" {\n  id 56737450 41424344\n}\n";

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(1500)]
    [Trait("Matrix", "KH-01")]
    public void A_plugin_that_is_late_makes_nothing_late(int latency)
    {
        // channel 1 goes through the plugin and channel 2 does not: the two stay together
        string both = Song.Replace("0 1 C-5 01", "0 1 C-5 01 | 2 G-4 01", StringComparison.Ordinal);
        TrackerPlan plain = Songs.Plan(CaseFiles.Module(Head + both, "plain"), Cut);
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Plugged("channel 1 pan 128 plugin 1") + both, "late"), Cut);
        Assert.Equal(plain.LengthFrames, plan.LengthFrames);
        Assert.False(plan.Capabilities.Exact);
        Assert.True(plan.Capabilities.UsesHostPlugins);
        float[] wanted = Songs.Whole(plain);
        TrackerPlayer player = new(plan, new Waiting(latency, true));
        Songs.Near(wanted, Songs.Next(player, plan.LengthFrames, 333), 1e-6, $"{latency} frames");

        // without a plugin of the machine the sound goes past the slot
        Songs.Near(wanted, Songs.Next(new TrackerPlayer(plan), plan.LengthFrames), 1e-6, "no plugin");
    }

    [Fact]
    [Trait("Matrix", "KH-02")]
    public void The_state_of_a_plugin_goes_with_the_state_of_the_player()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Plugged("channel 1 pan 128 plugin 1") + Song, "state"), Cut);
        float[] whole = Songs.Next(new TrackerPlayer(plan, new Waiting(700, true)), plan.LengthFrames);
        TrackerPlayer first = new(plan, new Waiting(700, true)), second = new(plan, new Waiting(700, true));
        Songs.Next(first, 12345);
        second.RestoreState(first.SaveState());
        Songs.Same(whole.AsSpan(12345 * 2), Songs.Next(second, plan.LengthFrames - 12345), "restored");
        Assert.Equal(first.Now, new TrackerPosition(12344, 0, 0, 0, 2, 1, 0, 6, 1250000));

        // a state for a plugin of another size is refused, and the player goes on with its own
        TrackerPlayer other = new(plan, new Waiting(701, true));
        Songs.Next(other, 5000);
        Assert.Equal("AMP5801", Assert.Throws<AmpleException>(() => other.RestoreState(first.SaveState())).DiagnosticCode);
        Songs.Near(whole.AsSpan(10000, 20000), Songs.Next(other, 10000), 1e-6, "untouched");
        Assert.Equal("AMP5803", Assert.Throws<AmpleException>(() => new TrackerPlayer(plan, new Waiting(5, false)).SaveState()).DiagnosticCode);
    }

    [Theory]
    [Trait("Matrix", "KP-23")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_state_of_an_older_layout_is_refused_and_the_player_finds_the_place_by_playing_on(bool cut)
    {
        string faster = Song.Replace("speed 6", "speed 6 tempo 131", StringComparison.Ordinal);   // a tick of 841.6 frames
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Head + faster, "layout"), Cut with { Ticks = cut ? TrackerTicks.OpenMpt : TrackerTicks.Exact });
        float[] whole = Songs.Next(new TrackerPlayer(plan), plan.LengthFrames);
        TrackerPlayer first = new(plan), second = new(plan);
        Songs.Next(first, 12_345);
        long[] state = first.SaveState(), older = [.. state];
        older[1]--;   // the word of the layout: a state that the version before this one saved

        // refused, and the player stays where it was
        Songs.Next(second, 5_000);
        Assert.Equal("AMP5801", Assert.Throws<AmpleException>(() => second.RestoreState(older)).DiagnosticCode);
        Songs.Same(whole.AsSpan(5_000 * 2, 2_000), Songs.Next(second, 1_000), "after the refusal");

        // the place is found again without the state, and from there it is the same sound as with a good one
        second.Advance(12_345 - 6_000, CancellationToken.None);
        first.RestoreState(state);
        float[] wanted = whole[(12_345 * 2)..];
        Songs.Same(wanted, Songs.Next(second, plan.LengthFrames - 12_345), "played on");
        Songs.Same(wanted, Songs.Next(first, plan.LengthFrames - 12_345), "restored");
    }

    [Fact]
    [Trait("Matrix", "KH-03")]
    public void Notes_of_an_instrument_go_to_its_plugin_at_their_frames()
    {
        const string Instrument = "tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\nsample 1 empty\ninstrument 1 \"\" {\n  plugin 1 midi channel 3 program 5 bank 2 bend 12\n}\n"
            + "plugin 1 \"synth\" {\n  id 56737450 41424344\n}\n";
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Instrument + "pattern 0 rows 8 {\n  0 1 C-5 01\n  2 1 E-5 01\n  4 1 ===\n}\nsequence 1 { 0 } speed 6\n", "synth"), Cut);
        Waiting plugin = new(0, true);
        float[] sound = Songs.Next(new TrackerPlayer(plan, plugin), plan.LengthFrames);
        Assert.Contains(sound, x => x != 0);
        (long Frame, TrackerPluginEventKind Kind, int Channel, int A)[] notes =
        [
            .. plugin.Events.Where(e => e.Event.Kind is TrackerPluginEventKind.NoteOn or TrackerPluginEventKind.NoteOff or TrackerPluginEventKind.ProgramChange)
                .Select(e => (e.Block * 512 + e.Event.Frame, e.Event.Kind, e.Event.Channel, e.Event.A)),
        ];
        Assert.Equal(
        [
            (0, TrackerPluginEventKind.ProgramChange, 3, 4), (0, TrackerPluginEventKind.NoteOn, 3, 60),
            (10584, TrackerPluginEventKind.NoteOff, 3, 60), (10584, TrackerPluginEventKind.NoteOn, 3, 64), (21168, TrackerPluginEventKind.NoteOff, 3, 64),
        ], notes);

        // without the plugin the plan says how many notes nobody plays
        Assert.Contains(plan.Issues, i => i.Message.Contains("2 notes", StringComparison.Ordinal));
        Assert.All(Songs.Whole(plan), x => Assert.Equal(0, x));
    }

    // four rows for the plugin of an instrument: a note, a volume, a glide and a key off with a volume
    private const string Asked = "0 1 C-5 01\n  1 1 ... .. v32\n  2 1 E-5 .. ... G08\n  3 1 === .. v16";

    /// <summary>What a plugin gets in the first four rows: N note:velocity, F note, P program:bank, C controller:value.</summary>
    private static List<TrackerPluginEvent> ToPlugin(string quirk, string channel, string instrument, string rows, string more = "")
    {
        string text = $"tracker 1\nformat it\nprofile impulse-tracker-2.14 {quirk}\nflags instruments\nchannel 1 pan 128 {channel}\nsample 1 empty\n"
            + $"instrument 1 \"\" {{\n  {instrument}\n}}\nplugin 1 \"synth\" {{\n  id 56737450 41424344\n}}\n{more}"
            + $"pattern 0 rows 8 {{\n  {rows}\n}}\nsequence 1 {{ 0 }} speed 6\n";
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(text, quirk), Cut);
        Waiting plugin = new(0, true);
        Songs.Next(new TrackerPlayer(plan, plugin), plan.LengthFrames);
        return [.. plugin.Events.Where(e => e.Block * 512 + e.Event.Frame < 4 * 5292).Select(e => e.Event)];
    }

    [Theory]
    [Trait("Matrix", "KH-04")]
    [InlineData("", "", "plugin 1 midi channel 3 program 1 bank 1", Asked, "P0:0 N60:127 C7:64 F60 C7:32")]
    [InlineData("+plugin-ignore-tone-portamento", "", "plugin 1 midi channel 3 program 1 bank 1", Asked, "P0:0 N60:127 C7:64 F60 N64:64 F64 C7:32")]
    [InlineData("+midi-volume-on-note-off-bug", "", "plugin 1 midi channel 3 program 1 bank 1", Asked, "P0:0 N60:127 C7:64 F60")]
    [InlineData("+midi-cc-bug-emulation", "", "plugin 1 midi channel 3 program 1 bank 1", Asked, "P0:0 N60:127 C32:39 F60 N64:64 F64")]
    [InlineData("+plugin-default-program-and-bank1", "", "plugin 1 midi channel 3 program 1 bank 1", Asked, "N60:127 C7:64 F60 C7:32")]
    [InlineData("", "plugin 1", "midi channel 3", Asked, "")]
    [InlineData("+midi-notes-from-channel-plugin", "plugin 1", "midi channel 3", Asked, "N60:127 C7:64 F60 C7:32")]
    [InlineData("", "", "nna continue plugin 1 midi channel 3", "0 1 C-5 01\n  1 1 E-5 01\n  2 1 ===", "N60:127 N64:127 F64")]
    [InlineData("+legacy-plugin-nna-behaviour", "", "nna continue plugin 1 midi channel 3", "0 1 C-5 01\n  1 1 E-5 01\n  2 1 ===", "N60:127 N64:127 F64 F60")]
    [InlineData("", "", "nna continue plugin 1 midi channel 3", "0 1 C-5 01\n  1 1 E-5 01\n  2 1 ... .. ... S70", "N60:127 N64:127 F60")]
    public void Old_behaviours_change_what_a_plugin_gets(string quirk, string channel, string instrument, string rows, string expected)
    {
        IEnumerable<string> got = ToPlugin(quirk, channel, instrument, rows).Where(e => e.Kind != TrackerPluginEventKind.Bend).Select(e => e.Kind switch
        {
            TrackerPluginEventKind.NoteOn => $"N{e.A}:{e.B}",
            TrackerPluginEventKind.NoteOff => $"F{e.A}",
            TrackerPluginEventKind.ProgramChange => $"P{e.A}:{e.B}",
            TrackerPluginEventKind.Controller => $"C{e.A}:{e.B}",
            _ => e.Kind.ToString(),
        });
        Assert.Equal(expected, string.Join(' ', got));
    }

    [Theory]
    [Trait("Matrix", "KH-05")]
    [InlineData("", "0 1 C-5 01 v64 J37\n  2 1 ===", "N60 N63 F60 N67 F63 N60 F67 N63 F60 N67 F63 N60 F67 F60")]
    [InlineData("", "0 1 C-5 01 v64\n  1 1 ... .. ... J30\n  2 1 E-5 01", "N60 N60 F60 N63 F60 N60 F63 N63 F60 N60 F63 F60 N64")]
    [InlineData("-it-tremor", "0 1 C-5 01 v64 I11", "N60 F60 N60 F60 N60 F60")]
    public void An_arpeggio_and_a_tremor_give_a_plugin_notes(string quirk, string rows, string expected)
    {
        List<TrackerPluginEvent> all = ToPlugin(quirk, "", "plugin 1 midi channel 3 bend 12", rows);
        IEnumerable<string> notes = all.Where(e => e.Kind is TrackerPluginEventKind.NoteOn or TrackerPluginEventKind.NoteOff)
            .Select(e => (e.Kind == TrackerPluginEventKind.NoteOn ? "N" : "F") + e.A);
        Assert.Equal(expected, string.Join(' ', notes));
        Assert.DoesNotContain(all, e => e.Kind == TrackerPluginEventKind.Bend && Math.Abs(e.A - 8192) > 8);
    }

    [Fact]
    [Trait("Matrix", "KH-06")]
    public void A_plugin_that_is_an_instrument_is_as_loud_as_the_module_says()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(Plugged("channel 1 pan 128 plugin 1") + Song, "loud"), Cut);
        double gain = Levels.OfPlugins(plan.Module.Profile);
        Assert.NotEqual(1, gain);
        float[] effect = Songs.Next(new TrackerPlayer(plan, new Waiting(0, true)), plan.LengthFrames);
        float[] instrument = Songs.Next(new TrackerPlayer(plan, new Waiting(0, true, true)), plan.LengthFrames);
        Songs.Near([.. effect.Select(x => (float)(x * gain))], instrument, 1e-6, "an instrument");
        Songs.Near(effect, Songs.Next(new TrackerPlayer(plan, new Waiting(0, true, false)), plan.LengthFrames), 1e-6, "an effect");
    }

    [Theory]
    [Trait("Matrix", "KH-07")]
    [InlineData(0, "")]
    [InlineData(100, "")]
    [InlineData(-1, "sample 1 opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume 64")]
    public void The_global_volume_moves_a_plugin_and_the_FM_chip(int latency, string sample)
    {
        // 80 is full in IT and 40 in S3M
        float[] full = Sound(latency < 0 ? "V40" : "V80"), half = Sound(latency < 0 ? "V20" : "V40");
        Assert.Contains(full, x => Math.Abs(x) > 0.001);
        Songs.Near([.. full.Select(x => x / 2)], half, 1e-6, "half");

        float[] Sound(string volume)
        {
            string text = latency < 0
                ? $"tracker 1\nformat s3m\nchannel 1 pan 128\n{sample}\npattern 0 rows 64 {{\n  0 1 C-5 01 ... {volume}\n}}\nsequence 1 {{ 0 }} speed 6\n"
                : $"tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\nsample 1 empty\ninstrument 1 \"\" {{\n  plugin 1 midi channel 3\n}}\n"
                    + "plugin 1 \"synth\" {\n  id 56737450 41424344\n}\n"
                    + $"pattern 0 rows 8 {{\n  0 1 C-5 01 ... {volume}\n}}\nsequence 1 {{ 0 }} speed 6\n";
            TrackerPlan plan = Songs.Plan(CaseFiles.Module(text, volume), Cut);
            return Songs.Next(new TrackerPlayer(plan, latency < 0 ? null : new Waiting(latency, true, true)), Math.Min(20000, plan.LengthFrames));
        }
    }

    [Fact]
    [Trait("Matrix", "KH-08")]
    public void A_smooth_macro_moves_a_message_for_a_plugin_over_the_row()
    {
        List<TrackerPluginEvent> all = ToPlugin("", "plugin 1", "map C-0..B-9 = 1", "0 1 ... .. ... Z00\n  1 1 ... .. ... \\7F", "macros {\n  sfx 0 \"B001z\"\n}\n");
        Assert.Equal([0, 21, 42, 63, 84, 105, 127], all.Where(e => e.Kind == TrackerPluginEventKind.Controller && e.A == 1).Select(e => e.B));
    }

    [Theory]
    [Trait("Matrix", "KH-09")]
    [InlineData("", "map C-0..B-9 = 1\n  fadeout 100", "F0F080z")]
    [InlineData("plugin 1 \"synth\" {\n  id 56737450 41424344\n}\n", "plugin 1 midi channel 3", "B001z")]
    public void A_song_that_starts_in_the_middle_knows_the_instrument_of_the_rows_before_it(string plugins, string instrument, string macro)
    {
        string text = "tracker 1\nformat it\nflags instruments\nchannel 1 pan 128\n"
            + "sample 1 opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 8363 volume 64\n"
            + $"instrument 1 \"\" {{\n  {instrument}\n}}\n{plugins}macros {{\n  sfx 0 \"{macro}\"\n}}\n"
            + "pattern 0 rows 8 {\n  0 1 C-5 01\n  2 1 ... .. ... Z40\n  3 1 E-5\n}\nsequence 1 { 0 } speed 6\n";
        TrackerModule module = CaseFiles.Module(text, "carry");
        if (plugins.Length == 0)
        {
            // the note of row 3 has no number: it plays the instrument of row 0
            Assert.Contains(Songs.Next(new TrackerPlayer(Songs.Plan(module, Cut with { StartRow = 3 })), 4096), x => Math.Abs(x) > 0.001f);
            return;
        }

        // the macro of row 2, on the channel of the plugin that played; the note of row 0 is missing
        Waiting plugin = new(0, true);
        Songs.Next(new TrackerPlayer(Songs.Plan(module, Cut with { StartRow = 2 }), plugin), 512);
        Assert.Equal((1, 64), Assert.Single(plugin.Events, e => e.Event.Kind == TrackerPluginEventKind.Controller) is var (_, moved) ? (moved.A, moved.B) : default);
        Assert.DoesNotContain(plugin.Events, e => e.Event.Kind == TrackerPluginEventKind.NoteOn);
    }

    [Fact]
    [Trait("Matrix", "KH-09")]
    public void A_song_that_starts_in_the_middle_gives_a_plugin_the_values_of_the_rows_before_it()
    {
        const string Text = "tracker 1\nformat it\nflags instruments\nchannel 1 pan 128 plugin 1\nsample 1 empty\n"
            + "instrument 1 \"\" {\n  plugin 1 midi channel 3 program 5 bank 2\n}\nplugin 1 \"synth\" {\n  id 56737450 41424344\n}\nmacros {\n  sfx 0 \"B001z\"\n}\n"
            + "pattern 0 rows 8 {\n  0 1 ... .. ... Z10\n  1 1 C-5 01\n  2 1 ... .. ... Z40\n}\nsequence 1 { 0 } speed 6\n";
        TrackerModule module = CaseFiles.Module(Text, "chase");
        TrackerPlan whole = Songs.Plan(module, Cut with { Repeats = 1 });

        // from row 4: the program, then the last value of the controller; the note is missing
        Assert.Equal(["ProgramChange 4:1", "Controller 1:64"], First(Songs.Plan(module, Cut with { StartRow = 4 })));
        Assert.Equal(["ProgramChange 4:1", "Controller 1:64"], First(From(0, 4)));

        // from the first row there is nothing before it, but the second time around there is
        Assert.Equal(["Controller 1:16"], First(Songs.Plan(module, Cut)));
        Assert.Equal(["ProgramChange 4:1", "Controller 1:64", "Controller 1:16"], First(From(1, 0)));
        Assert.Equal(["Controller 1:16"], First(From(0, 0)));

        TrackerPlan From(int pass, int row) => TrackerPlayer.PrepareFrom(whole,
            TrackerTimeline.Rows(whole, CancellationToken.None).First(r => r.Pass == pass && r.Row == row).Frame, Cut with { StartRow = row }, TrackerLimits.Default,
            CancellationToken.None);

        static List<string> First(TrackerPlan plan)
        {
            Waiting plugin = new(0, true);
            Songs.Next(new TrackerPlayer(plan, plugin), 512);
            return
            [
                .. plugin.Events.Where(e => e.Event.Kind is TrackerPluginEventKind.NoteOn or TrackerPluginEventKind.ProgramChange or TrackerPluginEventKind.Controller)
                    .Select(e => $"{e.Event.Kind} {e.Event.A}:{e.Event.B}"),
            ];
        }
    }

    [Fact]
    [Trait("Matrix", "KH-04")]
    public void An_old_bend_is_a_little_smaller()
    {
        const string Rows = "0 1 C-5 01\n  1 1 ... .. ... F10\n  2 1 ... .. ... F10";
        int now = Last(""), old = Last("+old-midi-pitch-bends");
        Assert.InRange(now, 8193, 16383);
        Assert.InRange(old - 8192, (now - 8192) * 208 / 255 - 1, (now - 8192) * 208 / 255 + 1);

        static int Last(string quirk) =>
            ToPlugin(quirk, "", "plugin 1 midi channel 3 bend 12", Rows).Last(e => e.Kind == TrackerPluginEventKind.Bend).A;
    }

    [Fact]
    [Trait("Matrix", "KG-05")]
    public void The_settings_of_the_wave_plugin_are_the_piece_that_OpenMPT_keeps()
    {
        // by hand after PluginData of LFOPlugin.cpp: the word, version 0, amplitude 1, offset 0.25, frequency 0.5, wave 2, parameter 7, tempo, polarity, not bypassed,
        // no controller, one shot
        byte[] piece = [.. "LFO "u8, 0, 0, 0, 0, 0, 0, 0x80, 0x3F, 0, 0, 0x80, 0x3E, 0, 0, 0, 0x3F, 2, 0, 0, 0, 7, 0, 0, 0, 1, 1, 0, 0, 1];
        BuiltIn wave = Made(piece);
        Assert.Equal([1, 0.25, 0.5, 1, 2 / 32.0, 1, 0, 1, 0], wave.Knobs);
        Assert.Equal(7, wave.Moves);

        // the word of a VST2 plugin before it makes it another thing, for OpenMPT too
        Assert.Equal(Made([]).Knobs, Made([.. "fEvN"u8, .. piece]).Knobs);

        static BuiltIn Made(byte[] data)
        {
            TrackerPlugin slot = new(1, 0x54504D4F, 0x204F464C) { Data = data };
            return new BuiltIn(BuiltIn.KindOf(slot), slot, 44100, 0);
        }
    }

    [Fact]
    [Trait("Matrix", "KG-05")]
    public void The_settings_of_a_VST2_plugin_go_to_the_host_and_come_back()
    {
        TrackerPlugin plugin = new(1, TrackerPlugin.Vst2, 0x41424344) { Name = "synth", Program = 2 };

        // numbers: a zero, then numbers of 32 bits
        byte[] values = [0, 0, 0, 0, 0, 0, 0x80, 0x3E, 0, 0, 0x40, 0x3F];
        Check(values, [2, 2, 0, 0, 0, 0, 0, 0x80, 0x3E, 0, 0, 0x40, 0x3F], back: values, program: 2);

        // the plugin's own piece behind "fEvN"
        byte[] piece = [0x66, 0x45, 0x76, 0x4E, 9, 8, 7, 6, 5];
        Check(piece, [1, 9, 8, 7, 6, 5], back: piece, program: 2);

        // a bank and a program of Steinberg, high byte first
        byte[] bank = [.. "CcnK"u8, 0, 0, 0, 0, .. "FBCh"u8, 0, 0, 0, 2, .. "ABCD"u8, 0, 0, 0, 1, 0, 0, 0, 1, .. new byte[128], 0, 0, 0, 3, 1, 2, 3];
        Check(bank, [1, 1, 2, 3], back: [0x66, 0x45, 0x76, 0x4E, 1, 2, 3], program: 2);
        byte[] program = [.. "CcnK"u8, 0, 0, 0, 0, .. "FPCh"u8, 0, 0, 0, 1, .. "ABCD"u8, 0, 0, 0, 1, 0, 0, 0, 1, .. new byte[28], 0, 0, 0, 3, 1, 2, 3];
        Check(program, [3, 1, 2, 3], back: [0x66, 0x45, 0x76, 0x4E, 1, 2, 3], program: -1);

        // what cannot go says why
        Assert.Null(TrackerPluginState.ToHostState(plugin with { Data = bank.AsMemory(0, 161) }, "vst2", out TrackerIssue? cut));
        Assert.Equal("AMP7051", cut!.Code);
        Assert.Null(TrackerPluginState.ToHostState(plugin with { Data = values }, "clap", out TrackerIssue? other));
        Assert.Equal("AMP7051", other!.Code);
        Assert.Null(TrackerPluginState.ToHostState(plugin, "vst2", out TrackerIssue? nothing));
        Assert.Null(nothing);
        Assert.Throws<ArgumentException>(() => TrackerPluginState.WithHostState(plugin, "vst2", [9, 1]));
        Assert.Throws<ArgumentException>(() => TrackerPluginState.WithHostState(plugin, "vst3", [1, 1]));

        void Check(byte[] data, byte[] wanted, byte[] back, int program)
        {
            byte[]? state = TrackerPluginState.ToHostState(plugin with { Data = data }, "vst2", out TrackerIssue? why);
            Assert.Null(why);
            Assert.Equal(wanted, state);
            TrackerPlugin again = TrackerPluginState.WithHostState(plugin, "vst2", state!);
            Assert.Equal(back, again.Data.ToArray());
            Assert.Equal(program, again.Program);
        }
    }
}
