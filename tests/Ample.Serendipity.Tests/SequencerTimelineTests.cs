using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The rest of the sequencer workspace (plan/native-studio-gaps.md I1): sections, markers, the loop, the ruler range and the channel settings (twin of web/lib/seq-model.mjs).</summary>
public sealed class SequencerTimelineTests
{
    private const string File = "sequencer 1\n# the kick\nchannel kick drum sample=samples/kick.wav\nchannel keys gm program=4\npattern a bars=1\n  kick x...x...x...x...\n";

    [Fact]
    public void Sections_markers_and_the_loop_are_added_changed_and_removed_and_the_comments_stay()
    {
        SequenceFile seq = SequenceFile.Parse(File);
        SequenceFile one = SequenceEdits.AddSection(seq, "big drop", 0, 0, "#ff0000");
        Assert.Equal(new SeqSection("big-drop", 1, 1, "#ff0000"), one.Sections.Single() with { Notes = null });
        SequenceFile moved = SequenceEdits.UpdateSection(one, 0, at: 5, bars: 8);
        Assert.Equal((5, 8, "big-drop"), (moved.Sections[0].At, moved.Sections[0].Bars, moved.Sections[0].Name));
        Assert.Same(one, SequenceEdits.UpdateSection(one, 3, name: "x"));   // no such section: unchanged
        Assert.Empty(SequenceEdits.RemoveSection(moved, 0).Sections);
        SequenceFile marked = SequenceEdits.AddMarker(seq, "  ", 3);
        Assert.Equal("marker", marked.Markers[0].Name);
        Assert.Equal("go-on", SequenceEdits.UpdateMarker(marked, 0, "go \"on\"").Markers[0].Name);
        Assert.Empty(SequenceEdits.RemoveMarker(marked, 0).Markers);
        SequenceFile looped = SequenceEdits.SetLoop(seq, (3, 0));
        Assert.Equal((3, 1), (looped.Loop!.At, looped.Loop.Bars));
        Assert.Null(SequenceEdits.SetLoop(looped, null).Loop);
        string text = SequenceEdits.AddMarker(SequenceEdits.AddSection(looped, "intro", 1, 4), "drop", 5).Format();
        Assert.Contains("# the kick", text, StringComparison.Ordinal);   // the comment of the channel stays
        SequenceFile back = SequenceFile.Parse(text);
        Assert.Equal("intro", back.Sections.Single().Name);
        Assert.Equal(5, back.Markers.Single().At);
        Assert.Equal(3, back.Loop!.At);
    }

    [Fact]
    public void The_ruler_range_and_the_hits_of_sections_and_markers()
    {
        Assert.Equal((2, 3), SequenceEdits.RulerRange(2.4, 4.2));
        Assert.Equal((2, 3), SequenceEdits.RulerRange(4.2, 2.4));   // dragged to the left
        Assert.Equal((1, 1), SequenceEdits.RulerRange(-3, 0.5));
        Assert.Equal((3, 1), SequenceEdits.RulerRange(3.0, 3.1));
        SequenceFile seq = SequenceEdits.AddSection(SequenceEdits.AddSection(SequenceFile.Parse(File), "a", 1, 8), "b", 5, 2);
        Assert.Equal(1, SequenceEdits.SectionAt(seq, 5.5));   // the last written wins where they overlap
        Assert.Equal(0, SequenceEdits.SectionAt(seq, 7));
        Assert.Equal(-1, SequenceEdits.SectionAt(seq, 9));
        SequenceFile marks = SequenceEdits.AddMarker(SequenceEdits.AddMarker(seq, "x", 3), "y", 4);
        Assert.Equal(1, SequenceEdits.MarkerNear(marks, 3.8, 0.5));
        Assert.Equal(-1, SequenceEdits.MarkerNear(marks, 6, 0.5));
    }

    [Fact]
    public void The_settings_form_writes_only_what_changed_inside_its_ranges()
    {
        SequenceFile seq = SequenceFile.Parse(File);
        SeqChannel kick = seq.Channels[0], keys = seq.Channels[1];
        Assert.Equal(["sample", "vol", "pan"], SequencerChannels.SettingsOf("drum").Select(s => s.Key));
        Assert.Equal(["file", "program", "bank", "vol", "pan"], SequencerChannels.SettingsOf("gm").Select(s => s.Key));
        Dictionary<string, string> typed = new(StringComparer.Ordinal) { ["sample"] = "samples/kick.wav", ["vol"] = "-99", ["pan"] = "0" };
        (IReadOnlyList<(string Key, string? Value)> changes, string? error) = SequencerChannels.Changes(kick, typed);
        Assert.Null(error);
        Assert.Equal(("vol", "-60"), Assert.Single(changes));   // clamped; the sample and the pan did not change
        (changes, _) = SequencerChannels.Changes(kick, new Dictionary<string, string>(StringComparer.Ordinal) { ["sample"] = string.Empty });
        Assert.Equal(("sample", (string?)null), Assert.Single(changes));   // empty takes it away
        (changes, _) = SequencerChannels.Changes(kick, new Dictionary<string, string>(StringComparer.Ordinal) { ["sample"] = "a \"b\"\nc.wav" });
        Assert.Equal("a bc.wav", Assert.Single(changes).Value);   // quotes and line breaks would break the file
        (changes, _) = SequencerChannels.Changes(keys, new Dictionary<string, string>(StringComparer.Ordinal) { ["program"] = "acoustic grand piano" });
        Assert.Equal(("program", (string?)null), Assert.Single(changes));   // program 0 is the fallback
        Assert.NotNull(SequencerChannels.Changes(keys, new Dictionary<string, string>(StringComparer.Ordinal) { ["program"] = "200" }).Error);
        Assert.NotNull(SequencerChannels.Changes(keys, new Dictionary<string, string>(StringComparer.Ordinal) { ["bank"] = "lots" }).Error);
        Assert.Equal(4, SequencerChannels.ProgramOf("4"));
        Assert.Null(SequencerChannels.ProgramOf("99999999999999999999"));
    }

    [Fact]
    public void What_a_channel_plays_on_its_own_and_what_may_be_dropped_on_it()
    {
        SequenceFile seq = SequenceFile.Parse(File);
        Assert.Equal("samples/kick.wav", SequencerChannels.SoundFile(seq.Channels[0]));
        Assert.Null(SequencerChannels.SoundFile(seq.Channels[1]));
        Assert.Equal(new GmVoice(GmVoice.DefaultFile, 0, 4, false), SequencerChannels.VoiceOf(seq.Channels[1]));
        Assert.Equal(60, SequencerChannels.AuditionPitch(seq.Channels[1]));
        Assert.Equal(36, SequencerChannels.AuditionPitch(new SeqChannel("low", "bass", new Dictionary<string, string>())));
        Assert.Equal(48, SequencerChannels.AuditionPitch(new SeqChannel("lead", "notes", new Dictionary<string, string> { ["shift"] = "-12" })));
        Assert.Equal(("sample", (string?)null), SequencerChannels.DropKey(seq.Channels[0], "samples/snare.wav", false));
        Assert.NotNull(SequencerChannels.DropKey(seq.Channels[0], "samples", true).Problem);
        Assert.NotNull(SequencerChannels.DropKey(seq.Channels[0], "notes.txt", false).Problem);
        Assert.NotNull(SequencerChannels.DropKey(seq.Channels[1], "samples/kick.wav", false).Problem);   // a gm channel plays a SoundFont
        Assert.Equal("file", SequencerChannels.DropKey(seq.Channels[1], "sf/my.SF2", false).Key);
        Assert.Equal("set", SequencerChannels.DropKey(new SeqChannel("lead", "notes", new Dictionary<string, string>()), "sets/pad", true).Key);
    }
}
