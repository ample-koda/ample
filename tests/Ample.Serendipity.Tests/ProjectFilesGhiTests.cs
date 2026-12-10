using System.IO;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The pure rules behind G7, G9 and H9 (written while builds were stopped, not run yet): the upload place inside a chosen folder, the MIDI file details,
/// which files the sample watcher follows, and which blocks a changed file makes out of date.
/// </summary>
public sealed class ProjectFilesGhiTests : IDisposable
{
    private static readonly SpecData Spec = LoadSpec();
    private readonly PhysicalFileSystem fs = new();
    private readonly string root = Directory.CreateTempSubdirectory("ample-ghi-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // a temp folder that stays is harmless
        }
    }

    [Fact]
    public void An_upload_goes_into_the_chosen_folder_under_a_safe_name()
    {
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        CopyPlan plan = Assert.IsType<CopyPlan>(FilePickerCopy.PlanIn(fs, root, "samples", @"C:\elsewhere\My Kick (1).WAV"));
        Assert.Equal("samples/My-Kick--1.wav", plan.Relative);
        Assert.False(plan.Taken);
        Assert.StartsWith(Path.Combine(root, "samples"), plan.Full, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(".ample")]
    [InlineData(".AMPLE/takes")]
    [InlineData("../outside")]
    [InlineData("a/../../outside")]
    public void An_upload_never_goes_into_the_private_folder_or_out_of_the_project(string folder)
    {
        Assert.Null(FilePickerCopy.PlanIn(fs, root, folder, "x.wav"));
    }

    [Fact]
    public void An_upload_of_a_name_that_is_taken_says_so()
    {
        File.WriteAllText(Path.Combine(root, "hit.wav"), "old");
        CopyPlan plan = Assert.IsType<CopyPlan>(FilePickerCopy.PlanIn(fs, root, string.Empty, "hit.wav"));
        Assert.True(plan.Taken);
    }

    [Fact]
    public void The_midi_details_count_the_notes_of_each_track_with_its_name_channels_and_range()
    {
        SmfFile file = new(1, 480,
        [
            new SmfTrack([Meta(0, 0x51, [0x07, 0xA1, 0x20]), Meta(0, 0x58, [3, 2, 24, 8])]),
            new SmfTrack(
            [
                Meta(0, 0x03, "Lead\u0007"u8.ToArray()),
                Note(0, SmfEventKind.NoteOn, 0, 60, 100), Note(480, SmfEventKind.NoteOff, 0, 60, 0),
                Note(480, SmfEventKind.NoteOn, 0, 72, 90), Note(960, SmfEventKind.NoteOff, 0, 72, 0),
            ]),
        ]);
        IReadOnlyList<MidiTrackDetail> tracks = MidiDetails.Tracks(file);
        Assert.Equal(0, tracks[0].Notes);
        Assert.Equal("Lead", tracks[1].Name);   // the control character of the file is not shown
        Assert.Equal(2, tracks[1].Notes);
        Assert.Equal([1], tracks[1].Channels);
        Assert.Equal((60, 72), (tracks[1].Lowest, tracks[1].Highest));
        string text = MidiDetails.Text(file, "midi/lead.mid");
        Assert.Contains("120 BPM", text, StringComparison.Ordinal);
        Assert.Contains("meter 3/4", text, StringComparison.Ordinal);
        Assert.Contains("C4 to C5", text, StringComparison.Ordinal);
        Assert.Equal(1.0, MidiDetails.Seconds(file, 960), 6);   // two quarters at 120 BPM
    }

    [Theory]
    [InlineData("samples/kick.wav", true)]
    [InlineData("midi/a.mid", true)]
    [InlineData("song.amplet", false)]
    [InlineData(".ample/takes/x.wav", false)]
    [InlineData("./.ample/x.wav", false)]
    [InlineData("notes.txt.part", false)]
    public void The_watcher_follows_the_files_a_block_reads_and_never_the_private_folder(string relative, bool watched)
    {
        Assert.Equal(watched, SampleWatcher.Watches(relative));
    }

    [Fact]
    public void A_changed_sample_makes_its_reader_and_what_reads_it_out_of_date_and_nothing_else()
    {
        AmpleDocument doc = Song(
            "import-audio k {\n  file samples/kick.wav\n}\n\nimport-audio s {\n  file samples/snare.wav\n}\n\n"
            + "delay echo {\n  from k.audio -> audio\n}\n");
        IReadOnlyList<string> stale = StaleReaders.Of(doc, ["samples/kick.wav"]);
        Assert.Equal(["k", "echo"], stale);
        Assert.Empty(StaleReaders.Of(doc, ["samples/hat.wav"]));
        Assert.Equal(["s"], StaleReaders.Of(doc, ["SAMPLES/snare.wav"]));   // Windows paths ignore case
    }

    [Fact]
    public void A_file_change_shows_out_of_date_on_a_built_block_until_the_next_build()
    {
        BlockBuildStates states = new();
        states.Start("text");
        states.End([("k", "cached", null), ("s", "rendered", null)]);
        states.MarkFileChanged(["k"]);
        Assert.Equal(CardBuildKind.Stale, states.StateOf("k", "text").Kind);
        Assert.Equal(CardBuildKind.Done, states.StateOf("s", "text").Kind);
        states.Start("text");
        states.End([("k", "rendered", null)]);
        Assert.Equal(CardBuildKind.Done, states.StateOf("k", "text").Kind);
    }

    private static SmfEvent Meta(long tick, byte type, byte[] payload) => new(tick, SmfEventKind.Meta, 0, 0, 0, type, payload);

    private static SmfEvent Note(long tick, SmfEventKind kind, int channel, int pitch, int velocity) => new(tick, kind, channel, pitch, velocity, null, []);

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Song(string blocks) =>
        Parser.Parse("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n" + blocks, Spec, new ParseOptions { RequireProjectLine = false });
}
