using Ample.Audio.Midi;
using Ample.Engine.Midi;

namespace Ample.Core.Tests;

/// <summary>External review 5, findings 11, 12 and 13: member channels of the MIDI export and the MPE state of the import.</summary>
public class MpeExportReviewTests
{
    private const int Ppq = 480;

    private static SmfEvent Cc(long tick, int channel, int number, int value) => new(tick, SmfEventKind.ControlChange, channel, number, value, null, []);

    private static SmfEvent On(long tick, int channel, int key) => new(tick, SmfEventKind.NoteOn, channel, key, 90, null, []);

    private static SmfEvent Off(long tick, int channel, int key) => new(tick, SmfEventKind.NoteOff, channel, key, 0, null, []);

    private static SmfEvent End(long tick) => new(tick, SmfEventKind.Meta, 0, 0, 0, 0x2F, []);

    private static SmfEvent[] Zone() => [Cc(0, 0, 101, 0), Cc(0, 0, 100, 6), Cc(0, 0, 6, 14)];

    private static string Bare(string module) =>
        string.Join('\n', module.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(l => !l.StartsWith("# source-event ", StringComparison.Ordinal)));

    // adds a field to the note of a pitch in a module text
    private static string With(string module, int pitch, string field)
    {
        int at = module.IndexOf($":{pitch}:90:", StringComparison.Ordinal);
        int stop = module.IndexOfAny([' ', '\n'], at);
        return module[..stop] + field + module[stop..];
    }

    private static IReadOnlyList<SmfEvent> Export(string module) => SmfReader.Parse(MidiModuleExporter.Export(module, EngineRig.Spec).Bytes, SmfLimits.Standard).Tracks[0].Events;

    [Fact]
    public void A_slide_on_a_member_note_moves_its_bend_ramp_to_the_member_channel()
    {
        SmfFile file = new(1, Ppq, [new SmfTrack([.. Zone(), On(0, 0, 60), Off(4 * Ppq, 0, 60), On(Ppq, 0, 62), Off(2 * Ppq, 0, 62), End(4 * Ppq)])]);
        string module = Bare(MidiModuleConverter.Convert(file, "slide").Text);
        module = With(With(module, 60, ";timbre=100"), 62, ";slide=1");
        IReadOnlyList<SmfEvent> events = Export(module);
        SmfEvent on = events.Single(e => e.Kind == SmfEventKind.NoteOn);
        Assert.NotEqual(0, on.Channel);
        int[] bendChannels = [.. events.Where(e => e.Kind == SmfEventKind.PitchBend && e.Tick >= Ppq).Select(e => e.Channel).Distinct()];
        Assert.Equal([on.Channel], bendChannels);
    }

    [Fact]
    public void A_later_member_note_does_not_inherit_the_pan_release_and_cut_of_the_note_before()
    {
        SmfFile file = new(1, Ppq, [new SmfTrack([.. Zone(), Cc(0, 1, 74, 127), On(0, 1, 60), Off(Ppq, 1, 60), Cc(2 * Ppq, 2, 74, 127), On(2 * Ppq, 2, 64), Off(3 * Ppq, 2, 64), End(4 * Ppq)])]);
        string module = Bare(MidiModuleConverter.Convert(file, "state").Text);
        module = With(module, 60, ";pan=50;rel=2000;cut=40");
        IReadOnlyList<SmfEvent> events = Export(module);
        SmfEvent first = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 60), second = events.First(e => e.Kind == SmfEventKind.NoteOn && e.Data1 == 64);
        Assert.Equal(first.Channel, second.Channel);
        string[] again = NoteLineOfText(MidiModuleConverter.Convert(SmfReader.Parse(MidiModuleExporter.Export(module, EngineRig.Spec).Bytes, SmfLimits.Standard), "again").Text).Trim().Split(' ');
        string later = again.Single(n => n.Contains(":64:", StringComparison.Ordinal));
        Assert.DoesNotContain(";pan=", later, StringComparison.Ordinal);
        Assert.DoesNotContain(";rel=", later, StringComparison.Ordinal);
        Assert.DoesNotContain(";cut=", later, StringComparison.Ordinal);
    }

    private static string NoteLineOf(SmfFile file) => NoteLineOfText(MidiModuleConverter.Convert(file, "scope").Text);

    private static string NoteLineOfText(string text) => text.Split('\n').Last(l => l.TrimStart().StartsWith("notes ", StringComparison.Ordinal));

    private static SmfFile TwoTracks(int format)
    {
        SmfTrack manager = new([.. Zone(), End(4 * Ppq)]);
        SmfTrack members = new([Cc(0, 1, 74, 127), new SmfEvent(0, SmfEventKind.PitchBend, 1, 0, 80, null, []), On(0, 1, 60), Off(Ppq, 1, 60), End(4 * Ppq)]);
        return new SmfFile(format, Ppq, [manager, members]);
    }

    [Fact]
    public void The_zone_of_one_track_makes_the_member_notes_of_another_track_of_a_format_1_file_MPE()
    {
        string line = NoteLineOf(TwoTracks(1));
        Assert.Contains(";timbre=100", line, StringComparison.Ordinal);
        Assert.Contains("pitchcurve", line, StringComparison.Ordinal);
        Assert.DoesNotContain(";fine=", line, StringComparison.Ordinal);
    }

    [Fact]
    public void The_tracks_of_a_format_2_file_are_separate_sequences_and_do_not_share_a_zone()
    {
        string line = NoteLineOf(TwoTracks(2));
        Assert.DoesNotContain(";timbre=", line, StringComparison.Ordinal);
        Assert.DoesNotContain("pitchcurve", line, StringComparison.Ordinal);
    }
}
