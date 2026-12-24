using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The ruler of the sequencer workspace and its channel settings (plan/native-studio-gaps.md I1).</summary>
public sealed class SequencerTimelineTests
{
    private const string File = "sequencer 1\n# the kick\nchannel kick drum sample=samples/kick.wav\nchannel keys gm program=4\npattern a bars=1\n  kick x...x...x...x...\n";

    [Fact]
    public void The_ruler_range_and_the_hits_of_sections_and_markers()
    {
        Assert.Equal((2, 3), SequenceReads.RulerRange(2.4, 4.2));
        Assert.Equal((2, 3), SequenceReads.RulerRange(4.2, 2.4));   // dragged to the left
        Assert.Equal((1, 1), SequenceReads.RulerRange(-3, 0.5));
        Assert.Equal((3, 1), SequenceReads.RulerRange(3.0, 3.1));
        SequenceFile seq = SequenceFile.Parse(File + "playlist\n  section a at=1 for=8\n  section b at=5 for=2\n");
        Assert.Equal(1, SequenceReads.SectionAt(seq, 5.5));   // the last written wins where they overlap
        Assert.Equal(0, SequenceReads.SectionAt(seq, 7));
        Assert.Equal(-1, SequenceReads.SectionAt(seq, 9));
        SequenceFile marks = SequenceFile.Parse(File + "playlist\n  marker x at=3\n  marker y at=4\n");
        Assert.Equal(1, SequenceReads.MarkerNear(marks, 3.8, 0.5));
        Assert.Equal(-1, SequenceReads.MarkerNear(marks, 6, 0.5));
    }

    [Fact]
    public void The_settings_form_writes_only_what_changed_and_refuses_a_number_out_of_range()
    {
        SequenceFile seq = SequenceFile.Parse(File);
        SeqChannel kick = seq.Channels[0], keys = seq.Channels[1];
        Assert.Equal(["sample", "swing", "vol", "pan"], SequencerChannels.SettingsOf("drum").Select(s => s.Key));
        Assert.Equal(["file", "program", "bank", "swing", "vol", "pan"], SequencerChannels.SettingsOf("gm").Select(s => s.Key));
        Dictionary<string, string> typed = new(StringComparer.Ordinal) { ["sample"] = "samples/kick.wav", ["vol"] = "-3.5", ["pan"] = "0" };
        (IReadOnlyList<(string Key, string? Value)> changes, string? error) = SequencerChannels.Changes(kick, typed);
        Assert.Null(error);
        Assert.Equal(("vol", "-3.5"), Assert.Single(changes));   // as it was typed; the sample and the pan did not change
        (changes, error) = SequencerChannels.Changes(kick, new Dictionary<string, string>(StringComparer.Ordinal) { ["vol"] = "-99" });
        Assert.Empty(changes);
        Assert.Equal("vol takes a number from -60 to 12, not \"-99\".", error);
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
