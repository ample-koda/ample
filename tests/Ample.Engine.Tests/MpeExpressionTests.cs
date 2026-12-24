using System.Globalization;
using Ample.Audio.Midi;
using Ample.Engine.Midi;

namespace Ample.Core.Tests;

/// <summary>MPE (ID07): the bend, the controller 74 and the pressure of the member channel of a note become its marks and curves, and back.</summary>
public class MpeExpressionTests
{
    private const int Ppq = 480;

    private static SmfEvent Cc(long tick, int channel, int number, int value) => new(tick, SmfEventKind.ControlChange, channel, number, value, null, []);

    private static SmfEvent Bend(long tick, int channel, int bend) => new(tick, SmfEventKind.PitchBend, channel, bend & 127, bend >> 7, null, []);

    private static SmfFile Mpe(bool zone, params SmfEvent[] extra)
    {
        List<SmfEvent> events = [];
        if (zone) events.AddRange([Cc(0, 0, 101, 0), Cc(0, 0, 100, 6), Cc(0, 0, 6, 14)]);
        events.AddRange(extra);
        events.Add(new SmfEvent(4 * Ppq, SmfEventKind.Meta, 0, 0, 0, 0x2F, []));
        return new SmfFile(1, Ppq, [new SmfTrack([.. events.OrderBy(e => e.Tick)])]);
    }

    private static SmfEvent[] Notes() =>
    [
        Bend(0, 1, 8192), Cc(0, 1, 74, 127), new SmfEvent(0, SmfEventKind.NoteOn, 1, 60, 90, null, []),
        Bend(Ppq, 1, 8192 + 512), Bend(2 * Ppq, 1, 8192), new SmfEvent(2 * Ppq, SmfEventKind.ChannelPressure, 1, 127, 0, null, []),
        new SmfEvent(4 * Ppq, SmfEventKind.NoteOff, 1, 60, 0, null, []),
        new SmfEvent(0, SmfEventKind.NoteOn, 2, 64, 90, null, []), new SmfEvent(Ppq, SmfEventKind.NoteOff, 2, 64, 0, null, []),
    ];

    private static string NoteLine(string module) => module.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').First(l => l.TrimStart().StartsWith("notes ", StringComparison.Ordinal));

    [Fact]
    public void An_mpe_file_gives_its_notes_a_timbre_a_pressure_and_curves()
    {
        string line = NoteLine(MidiModuleConverter.Convert(Mpe(true, Notes()), "mpe").Text);
        Assert.Contains(";timbre=100", line, StringComparison.Ordinal);
        Assert.Contains(";pitchcurve=auto(0:0,1:300,2:0)", line, StringComparison.Ordinal);
        Assert.Contains(";pressurecurve=auto(0:0,1:0,2:100)", line, StringComparison.Ordinal);
        Assert.DoesNotContain(";cut=", line, StringComparison.Ordinal);
        Assert.DoesNotContain(";fine=", line, StringComparison.Ordinal);
        Assert.DoesNotContain(";", line.Split(' ')[^1], StringComparison.Ordinal);   // the second note has no expression
    }

    [Fact]
    public void A_file_without_a_zone_reads_the_bend_and_controller_74_as_before()
    {
        string line = NoteLine(MidiModuleConverter.Convert(Mpe(false, Notes()), "plain").Text);
        Assert.DoesNotContain("curve=", line, StringComparison.Ordinal);
        Assert.DoesNotContain(";timbre=", line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_marks_of_a_note_export_as_events_on_a_member_channel_and_import_again()
    {
        string module = MidiModuleConverter.Convert(Mpe(true, Notes()), "mpe").Text;
        // without the retained events the export has to write the expression itself
        string bare = string.Join('\n', module.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));
        SmfFile exported = SmfReader.Parse(MidiModuleExporter.Export(bare, EngineRig.Spec).Bytes, SmfLimits.Standard);
        IReadOnlyList<SmfEvent> events = exported.Tracks[0].Events;
        SmfEvent on = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60);
        List<SmfEvent> own = [.. events.Where(e => e.Channel == on.Channel && e.Tick <= 4 * Ppq)];
        Assert.Contains(own, e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 74 && e.Data2 == 127);
        Assert.Contains(own, e => e.Kind == SmfEventKind.PitchBend && e.Tick == Ppq && e.Data1 + (e.Data2 << 7) == 8192 + 512);
        Assert.Contains(own, e => e.Kind == SmfEventKind.ChannelPressure && e.Tick == 2 * Ppq && e.Data1 == 127);
        Assert.Contains(events, e => e.Kind == SmfEventKind.ControlChange && e.Channel == 0 && e.Data1 == 6 && e.Data2 == 14);
        Assert.InRange(on.Channel, 1, 14);
        string again = NoteLine(MidiModuleConverter.Convert(exported, "again").Text);
        Assert.Contains("1:0:1920:60:90:", again, StringComparison.Ordinal);   // the same note; only its channel is another member channel
        Assert.Contains(";pitchcurve=auto(0:0,1:300,2:0)", again, StringComparison.Ordinal);
        Assert.Contains(";pressurecurve=auto(0:0,1:0,2:100)", again, StringComparison.Ordinal);
        Assert.Contains(";timbre=100", again, StringComparison.Ordinal);
    }

    [Fact]
    public void A_member_note_with_timbre_and_cut_exports_timbre_as_cc74_and_cut_as_cc71_and_both_come_back()
    {
        string module = MidiModuleConverter.Convert(Mpe(true, Notes()), "mpe").Text;
        string bare = string.Join('\n', module.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));
        string edited = bare.Replace(";timbre=100", ";timbre=100;cut=30", StringComparison.Ordinal);
        Assert.NotEqual(bare, edited);
        MidiModuleExport export = MidiModuleExporter.Export(edited, EngineRig.Spec);
        SmfFile exported = SmfReader.Parse(export.Bytes, SmfLimits.Standard);
        SmfEvent on = exported.Tracks[0].Events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60);
        List<SmfEvent> own = [.. exported.Tracks[0].Events.Where(e => e.Channel == on.Channel && e.Tick <= 4 * Ppq)];
        Assert.Contains(own, e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 74 && e.Data2 == 127);
        Assert.Contains(own, e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 71 && e.Data2 == 38);
        Assert.Contains(export.Warnings, w => w.Contains("CC71", StringComparison.Ordinal));
        string again = NoteLine(MidiModuleConverter.Convert(exported, "again").Text);
        Assert.Contains(";timbre=100", again, StringComparison.Ordinal);
        Assert.Contains(";cut=29", again, StringComparison.Ordinal);
    }

    [Fact]
    public void A_module_with_the_retained_events_exports_the_same_events_again()
    {
        string module = MidiModuleConverter.Convert(Mpe(true, Notes()), "mpe").Text;
        SmfFile exported = SmfReader.Parse(MidiModuleExporter.Export(module, EngineRig.Spec).Bytes, SmfLimits.Standard);
        Assert.Equal(1, exported.Tracks[0].Events.Count(e => e.Kind == SmfEventKind.ChannelPressure));
        Assert.Equal(3, exported.Tracks[0].Events.Count(e => e.Kind == SmfEventKind.PitchBend));
    }

    [Fact]
    public void A_note_with_a_great_many_bend_events_stays_within_the_caps()
    {
        List<SmfEvent> events = [new SmfEvent(0, SmfEventKind.NoteOn, 1, 60, 90, null, [])];
        for (int i = 1; i < 60_000; i++) events.Add(Bend(i, 1, 8192 + (int)(2000 * Math.Sin(i / 700.0))));
        events.Add(new SmfEvent(60_000, SmfEventKind.NoteOff, 1, 60, 0, null, []));
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        string line = NoteLine(MidiModuleConverter.Convert(Mpe(true, [.. events]), "busy").Text);
        // test-pattern-ok: a liveness bound: the capped conversion of 60,000 events must not run away; 10 s is not a budget
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
        string curve = line[(line.IndexOf(";pitchcurve=", StringComparison.Ordinal) + 12)..].Split(' ', ';')[0];
        Assert.InRange(curve.Length, 5, 256);
        Assert.InRange(curve.Count(c => c == ':'), 2, 16);
    }

    [Fact]
    public void The_bend_of_the_manager_channel_is_added_to_the_pitch_curve_of_every_note_of_the_zone()
    {
        SmfEvent[] extra = [Bend(0, 0, 8192 + 4096), .. Notes()];   // the manager range is 2 semitones: +100 cents for the whole zone
        string line = NoteLine(MidiModuleConverter.Convert(Mpe(true, extra), "manager").Text);
        Assert.Contains(";pitchcurve=auto(0:100,1:400,2:100)", line, StringComparison.Ordinal);
        string second = line.Trim().Split(' ')[^1];
        Assert.Contains(";pitchcurve=auto(0:100)", second, StringComparison.Ordinal);
    }

    [Fact]
    public void Key_pressure_gives_a_note_its_pressure_when_the_channel_has_none_also_without_a_zone()
    {
        SmfEvent[] events =
        [
            new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(0, SmfEventKind.NoteOn, 0, 62, 90, null, []),
            new SmfEvent(Ppq, SmfEventKind.PolyphonicPressure, 0, 60, 127, null, []),
            new SmfEvent(2 * Ppq, SmfEventKind.NoteOff, 0, 60, 0, null, []), new SmfEvent(2 * Ppq, SmfEventKind.NoteOff, 0, 62, 0, null, []),
        ];
        string line = NoteLine(MidiModuleConverter.Convert(Mpe(false, events), "key").Text);
        string[] notes = line.Trim().Split(' ');
        Assert.Contains(";pressurecurve=auto(0:0,1:100)", notes[1], StringComparison.Ordinal);   // key 60
        Assert.DoesNotContain(";", notes[2], StringComparison.Ordinal);                           // key 62 has none
    }

    [Fact]
    public void Pressure_is_written_as_key_pressure_for_a_track_without_a_zone_when_the_clip_asks_for_it()
    {
        SmfEvent[] events =
        [
            new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(Ppq, SmfEventKind.PolyphonicPressure, 0, 60, 127, null, []),
            new SmfEvent(2 * Ppq, SmfEventKind.NoteOff, 0, 60, 0, null, []),
        ];
        string module = MidiModuleConverter.Convert(Mpe(false, events), "key").Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string bare = string.Join('\n', module.Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));
        string asked = bare.Replace("  ppq 480\n", "  ppq 480\n  pressure_events key\n", StringComparison.Ordinal);
        Assert.NotEqual(bare, asked);
        IReadOnlyList<SmfEvent> keyed = SmfReader.Parse(MidiModuleExporter.Export(asked, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        Assert.Contains(keyed, e => e.Kind == SmfEventKind.PolyphonicPressure && e.Channel == 0 && e.Data1 == 60 && e.Data2 == 127);
        Assert.DoesNotContain(keyed, e => e.Kind == SmfEventKind.ChannelPressure);
        Assert.DoesNotContain(keyed, e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 6 && e.Data2 == 14);   // no zone for a pressure alone
        IReadOnlyList<SmfEvent> channel = SmfReader.Parse(MidiModuleExporter.Export(bare, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        Assert.Contains(channel, e => e.Kind == SmfEventKind.ChannelPressure);
        Assert.DoesNotContain(channel, e => e.Kind == SmfEventKind.PolyphonicPressure);
    }

    [Fact]
    public void A_bend_curve_of_the_clip_is_written_as_the_bend_of_the_manager_channel_and_only_then()
    {
        // a file that is not MPE yet gets its zone from the note, and with a bend curve in the clip the manager bend as well
        SmfEvent[] plain = [new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(Ppq, SmfEventKind.NoteOff, 0, 60, 0, null, [])];
        string module = MidiModuleConverter.Convert(Mpe(false, plain), "p").Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string withNote = module.Replace("notes 1:0:480:60:90:0:0:0:0", "notes 1:0:480:60:90:0:0:0:0;timbre=100", StringComparison.Ordinal);
        Assert.NotEqual(module, withNote);
        string noBend = string.Join('\n', withNote.Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));
        string withBend = noBend.Replace("  ppq 480\n", "  ppq 480\n  bend auto(1:0, 2:100)\n", StringComparison.Ordinal);
        IReadOnlyList<SmfEvent> without = SmfReader.Parse(MidiModuleExporter.Export(noBend, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        IReadOnlyList<SmfEvent> with = SmfReader.Parse(MidiModuleExporter.Export(withBend, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        Assert.DoesNotContain(without, e => e.Kind == SmfEventKind.PitchBend && e.Channel == 0);
        Assert.Contains(with, e => e.Kind == SmfEventKind.PitchBend && e.Channel == 0 && e.Data1 + (e.Data2 << 7) == 16383);
    }

    [Fact]
    public void A_place_of_the_wheel_that_was_written_as_a_percent_with_two_decimals_goes_out_as_it_came_in()
    {
        // a percent in hundredths is off by at most 0.005, which is 0.41 of a place of the wheel: it rounds back to its own place
        int[] places = [0, 1, 8191, 8193, 10923, 16382, 16383, .. Enumerable.Range(0, 442).Select(i => i * 37), 8192];
        string Percent(int place) => (place >= 16383 ? 100m : Math.Round((place - 8192) * 100m / 8192, 2, MidpointRounding.AwayFromZero)).ToString("0.##", CultureInfo.InvariantCulture);
        string curve = string.Join(", ", places.Select((p, i) => (1 + (i / 4m)).ToString("0.##", CultureInfo.InvariantCulture) + ":" + Percent(p) + " hold"));
        SmfEvent[] plain = [new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(Ppq, SmfEventKind.NoteOff, 0, 60, 0, null, [])];
        string module = MidiModuleConverter.Convert(Mpe(false, plain), "p").Text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("notes 1:0:480:60:90:0:0:0:0", "notes 1:0:480:60:90:0:0:0:0;timbre=100", StringComparison.Ordinal)
            .Replace("  ppq 480\n", "  ppq 480\n  bend auto(" + curve + ")\n", StringComparison.Ordinal);
        MidiModuleExport made = MidiModuleExporter.Export(Bare(module), EngineRig.Spec);
        IReadOnlyList<SmfEvent> events = SmfReader.Parse(made.Bytes, SmfLimits.Standard).Tracks[0].Events;
        List<SmfEvent> wheel = [.. events.Where(e => e.Kind == SmfEventKind.PitchBend && e.Channel == 0)];
        Assert.Equal(places, wheel.Select(e => e.Data1 + (e.Data2 << 7)));
        Assert.Equal(Enumerable.Range(0, places.Length).Select(i => (long)i * Ppq), wheel.Select(e => e.Tick));   // held: one event a beat, no glide between
        Assert.DoesNotContain(made.Warnings, w => w.Contains("bend curve", StringComparison.Ordinal));
    }

    [Fact]
    public void A_bend_curve_with_a_segment_shape_is_written_with_a_warning()
    {
        // the manager bend is written in straight lines between the points: a shaped segment (exp, sine, ...) must not become straight without a word
        SmfEvent[] plain = [new SmfEvent(0, SmfEventKind.NoteOn, 0, 60, 90, null, []), new SmfEvent(Ppq, SmfEventKind.NoteOff, 0, 60, 0, null, [])];
        string module = MidiModuleConverter.Convert(Mpe(false, plain), "p").Text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("notes 1:0:480:60:90:0:0:0:0", "notes 1:0:480:60:90:0:0:0:0;timbre=100", StringComparison.Ordinal);
        string clip = string.Join('\n', module.Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));
        MidiModuleExport straight = MidiModuleExporter.Export(clip.Replace("  ppq 480\n", "  ppq 480\n  bend auto(1:0, 2:100)\n", StringComparison.Ordinal), EngineRig.Spec);
        MidiModuleExport shaped = MidiModuleExporter.Export(clip.Replace("  ppq 480\n", "  ppq 480\n  bend auto(1:0 exp 40, 2:100)\n", StringComparison.Ordinal), EngineRig.Spec);
        Assert.DoesNotContain(straight.Warnings, w => w.Contains("shape", StringComparison.Ordinal));
        Assert.Contains(shaped.Warnings, w => w.Contains("shape", StringComparison.Ordinal));
    }

    private static string Bare(string module) =>
        string.Join('\n', module.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));

    private static SmfEvent On(long tick, int channel, int key) => new(tick, SmfEventKind.NoteOn, channel, key, 90, null, []);

    private static SmfEvent Off(long tick, int channel, int key) => new(tick, SmfEventKind.NoteOff, channel, key, 0, null, []);

    [Fact]
    public void A_note_after_another_on_the_same_member_channel_does_not_keep_its_bend_or_timbre()
    {
        // the first note ends bent up and bright, the second has only a pressure: the export puts both on the first free member channel
        SmfEvent[] notes =
        [
            Cc(0, 1, 74, 127), On(0, 1, 60), Bend(Ppq / 2, 1, 8192 + 512), Off(Ppq, 1, 60),
            new SmfEvent(2 * Ppq, SmfEventKind.ChannelPressure, 2, 127, 0, null, []), On(2 * Ppq, 2, 64), Off(3 * Ppq, 2, 64),
        ];
        SmfFile exported = SmfReader.Parse(MidiModuleExporter.Export(Bare(MidiModuleConverter.Convert(Mpe(true, notes), "seq").Text), EngineRig.Spec).Bytes, SmfLimits.Standard);
        IReadOnlyList<SmfEvent> events = exported.Tracks[0].Events;
        SmfEvent first = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60), second = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 64);
        Assert.Equal(first.Channel, second.Channel);   // the case this test is about
        string[] again = NoteLine(MidiModuleConverter.Convert(exported, "again").Text).Trim().Split(' ');
        string later = again.Single(n => n.Contains(":64:", StringComparison.Ordinal));
        Assert.DoesNotContain(";timbre=", later, StringComparison.Ordinal);
        Assert.DoesNotContain("pitchcurve", later, StringComparison.Ordinal);
        Assert.Contains(";pressure=100", later, StringComparison.Ordinal);
    }

    [Fact]
    public void A_curve_whose_first_point_is_after_the_start_holds_that_value_from_the_start()
    {
        SmfEvent[] notes = [Cc(0, 1, 74, 0), On(0, 1, 60), Off(Ppq, 1, 60), On(2 * Ppq, 2, 64), Off(4 * Ppq, 2, 64)];
        string module = Bare(MidiModuleConverter.Convert(Mpe(true, notes), "late").Text);
        int at = module.IndexOf(":64:90:", StringComparison.Ordinal);
        int stop = module.IndexOfAny([' ', '\n'], at);
        string changed = module[..stop] + ";timbrecurve=auto(1:100,2:0)" + module[stop..];
        IReadOnlyList<SmfEvent> events = SmfReader.Parse(MidiModuleExporter.Export(changed, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        SmfEvent second = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 64);
        SmfEvent startTimbre = events.Last(e => e.Kind == SmfEventKind.ControlChange && e.Data1 == 74 && e.Channel == second.Channel && e.Tick <= second.Tick);
        Assert.Equal(127, startTimbre.Data2);   // AMPLE holds the first value (100 %) before the first point; the channel had 0 from the note before
    }

    [Fact]
    public void Member_channels_are_shared_by_all_tracks_and_by_the_channels_of_other_expression()
    {
        // two tracks with a bright note at the same time: a member channel each, never the same one
        List<SmfEvent> zone = [Cc(0, 0, 101, 0), Cc(0, 0, 100, 6), Cc(0, 0, 6, 14)];
        SmfTrack Track(int key) => new([.. zone, Cc(0, 1, 74, 127), On(0, 1, key), Off(Ppq, 1, key), new SmfEvent(Ppq, SmfEventKind.Meta, 0, 0, 0, 0x2F, [])]);
        SmfFile two = new(1, Ppq, [Track(60), Track(64)]);
        SmfFile exported = SmfReader.Parse(MidiModuleExporter.Export(Bare(MidiModuleConverter.Convert(two, "two").Text), EngineRig.Spec).Bytes, SmfLimits.Standard);
        int a = exported.Tracks[0].Events.First(e => e.Kind == SmfEventKind.NoteOn).Channel, b = exported.Tracks[1].Events.First(e => e.Kind == SmfEventKind.NoteOn).Channel;
        Assert.NotEqual(a, b);

        // a member note and a note with a pan at the same time in one track: the pan gets a channel no member note uses
        SmfEvent[] notes = [Cc(0, 1, 74, 127), On(0, 1, 60), Off(2 * Ppq, 1, 60), On(0, 2, 64), Off(2 * Ppq, 2, 64)];
        string module = Bare(MidiModuleConverter.Convert(Mpe(true, notes), "pan").Text);
        int at = module.IndexOf(":64:90:", StringComparison.Ordinal);
        int stop = module.IndexOfAny([' ', '\n'], at);
        string panned = module[..stop] + ";pan=50" + module[stop..];
        IReadOnlyList<SmfEvent> events = SmfReader.Parse(MidiModuleExporter.Export(panned, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;
        Assert.NotEqual(events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60).Channel, events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 64).Channel);
    }

    [Theory]
    [InlineData(14, 2, true, false)]   // the zone shrinks after the first note: the first keeps the manager bend, the second has none
    [InlineData(0, 14, false, true)]   // the zone is set only after the first note: it does not reach back
    [InlineData(14, 0, true, false)]   // the zone is switched off after the first note
    public void A_note_belongs_to_the_zone_in_force_where_it_starts(int first, int later, bool firstBent, bool laterBent)
    {
        static SmfEvent[] Zone(long tick, int count) => [Cc(tick, 0, 101, 0), Cc(tick, 0, 100, 6), Cc(tick, 0, 6, count)];
        SmfEvent[] events =
        [
            .. Zone(0, first), Bend(0, 0, 8192 + 4096), On(0, 5, 60), Off(Ppq, 5, 60),
            .. Zone(2 * Ppq, later), On(3 * Ppq, 5, 64), Off(4 * Ppq, 5, 64),
        ];
        string[] notes = NoteLine(MidiModuleConverter.Convert(Mpe(false, events), "zones").Text).Trim().Split(' ');
        Assert.Equal(firstBent, notes.Single(n => n.Contains(":60:", StringComparison.Ordinal)).Contains(";pitchcurve=auto(0:100)", StringComparison.Ordinal));
        Assert.Equal(laterBent, notes.Single(n => n.Contains(":64:", StringComparison.Ordinal)).Contains(";pitchcurve=auto(0:100)", StringComparison.Ordinal));
    }
}
