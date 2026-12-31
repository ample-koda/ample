using System.IO;
using Ample.Audio.Midi;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>A take or a clip as a MIDI file, and the clip a take went into in the view that is open.</summary>
public sealed class MidiExportTests
{
    private const string Song = """
        composition "song" { ample 3  tempo 145  master-seed 1  meter 3/4 }
        midi-clip lead at 5 for 2 {
          ppq 1000000
          bars 2
          notes "1:0:1:60:100 1:2:1:64:90;tie=1 2:0:0.5:64:90;tie=1"
        }
        gm piano {
          from lead.notes -> notes
        }
        midi-clip beat {
          bars 1
          notes "1:0:0.25:36:120"
        }
        gm kit {
          channel 9
          from beat.notes -> notes
        }
        """;

    private static readonly string[] FarAndNear = ["c40", "c1"];
    private static readonly bool[] LinesOnly = [false], LinesAndTracks = [false, true];

    private static SmfFile Read(byte[] bytes) => SmfReader.Parse(bytes, SmfLimits.Standard);

    private static (long Start, long End, int Pitch, int Velocity)[] Notes(SmfFile file, int track) =>
        [.. MidiNotePairer.Pair(file.Tracks[track], track).Notes.Select(n => (n.StartTick, n.EndTick, n.Pitch, n.Velocity)).Order()];

    [Fact]
    public void A_take_in_the_song_begins_at_its_first_kept_bar_with_the_tempo_and_the_controllers()
    {
        KeptPart melody = new(
            LiveTarget.Melody, null, [new KeptNote(16.25, 0.5, 60, 110), new KeptNote(17, 2, 45, 119), new KeptNote(18, 1, 45, 80)],
            [new KeptLane(1, 5, [(16.5, 70)]), new KeptLane(TakeLane.Bend, 8192, [(17, 12000)])], 16, 24, true);
        KeptPart drums = new(LiveTarget.Drums, null, [new KeptNote(16, 0.1, 36, 127)], [], 16, 24, true);
        ProjectInfo line = new("song", 145, 1, 0);
        SmfFile file = Read(MidiExport.Write(MidiExport.Tracks([melody, drums]), line, bendRange: 12));

        Assert.Equal((960, 3), (file.TicksPerQuarter, file.Tracks.Count));
        Assert.Equal(413793, Assert.Single(file.TempoMap).MicrosecondsPerQuarter);   // 60,000,000 / 145
        Assert.Equal([(240L, 720L, 60, 110), (960L, 1920L, 45, 119), (1920L, 2880L, 45, 80)], Notes(file, 1));   // a key that is struck again ends the note before it
        Assert.All(file.Tracks[1].Events.Where(e => e.Kind != SmfEventKind.Meta), e => Assert.Equal(0, e.Channel));
        Assert.All(file.Tracks[2].Events.Where(e => e.Kind != SmfEventKind.Meta), e => Assert.Equal(9, e.Channel));
        Assert.Contains(file.Tracks[1].Events, e => (e.Tick, e.Kind, e.Data1, e.Data2) == (480, SmfEventKind.ControlChange, 1, 70));
        Assert.Contains(file.Tracks[1].Events, e => (e.Tick, e.Kind, e.Data1, e.Data2) == (0, SmfEventKind.ControlChange, 6, 12));
        Assert.Contains(file.Tracks[1].Events, e => (e.Tick, e.Kind, (e.Data2 << 7) + e.Data1) == (960, SmfEventKind.PitchBend, 12000));
    }

    [Fact]
    public void A_clip_begins_at_its_own_bar_1_and_a_tied_note_is_one_note()
    {
        AmpleDocument doc = Parser.Parse(Song, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        (MidiExportTrack? lead, string? why) = MidiExport.OfClip(doc, "lead", null);
        Assert.Null(why);
        SmfFile file = Read(MidiExport.Write([lead!], doc.Project));
        Assert.Equal([(0L, 960L, 60, 100), (1920L, 3360L, 64, 90)], Notes(file, 1));
        SmfTimeSignature meter = Assert.Single(file.TimeSignatures);
        Assert.Equal((3, 2), (meter.Numerator, meter.DenominatorPower));
        Assert.False(lead!.Drums);
        Assert.True(MidiExport.OfClip(doc, "beat", null).Track!.Drums);
        Assert.Null(MidiExport.OfClip(doc, "nothing", null).Track);
    }

    [Fact]
    public void A_note_over_the_bar_line_is_one_note_of_the_file()
    {
        string song = Song.Replace("ample 3", "ample 4", StringComparison.Ordinal).Replace("1:2:1:64:90;tie=1 2:0:0.5:64:90;tie=1", "1:2:1.5:64:90", StringComparison.Ordinal);
        AmpleDocument doc = Parser.Parse(song, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());
        SmfFile file = Read(MidiExport.Write([MidiExport.OfClip(doc, "lead", null).Track!], doc.Project));
        Assert.Equal([(0L, 960L, 60, 100), (1920L, 3360L, 64, 90)], Notes(file, 1));
    }

    [Fact]
    public async Task A_clip_far_away_comes_into_view_in_the_playlist_the_tracks_and_the_piano_roll()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-far-clip-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());   // a check goes on on this thread, as in the Studio
                IEnumerable<string> pairs = Enumerable.Range(1, 40).Select(i =>
                    $"\nmidi-clip c{i} at {i * 6} for 1 {{\n  bars 1\n  notes \"1:0:1:60:100\"\n}}\ngm g{i} {{\n  from c{i}.notes -> notes\n}}\n");
                string mix = "\nmixer mix {\n" + string.Concat(Enumerable.Range(1, 40).Select(i => $"  from g{i}.audio -> audio{i}\n")) + "}\nmaster out {\n  from mix.audio -> audio\n}\n";
                SongDocument doc = new(session, Path.Combine(folder, "far.amplet"), "composition \"far\" { ample 3  tempo 120  master-seed 1 }\n" + string.Concat(pairs) + mix);
                System.Windows.Window window = new() { Content = doc, Width = 900, Height = 420, Left = -9000, Top = 0, ShowInTaskbar = false, ShowActivated = false };
                try
                {
                    window.Show();
                    WpfThread.PumpUntilChecked(doc);
                    foreach (bool tracks in doc.Tracks is null ? LinesOnly : LinesAndTracks)
                    {
                        doc.ViewIndex = 5;
                        doc.ShowTracksMode(tracks);
                        WpfThread.PumpUntil(() => (tracks ? doc.Tracks!.ActualHeight : doc.Playlist.ActualHeight) > 0, 0, 60_000);
                        foreach (string clip in FarAndNear)
                        {
                            doc.ShowInThisView(clip);
                            Assert.Equal(clip, tracks ? doc.Tracks!.ChosenInView() : doc.Playlist.ChosenInView());
                        }
                    }

                    doc.ViewIndex = 3;
                    foreach (string clip in FarAndNear)
                    {
                        doc.ShowInThisView(clip);
                        Assert.Equal(clip, doc.RollShows);
                    }

                    // the whole way: a take that is kept while the playlist is open and far away
                    doc.ViewIndex = 5;
                    doc.ShowTracksMode(false);
                    doc.ShowInThisView("c40");
                    KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
                    panel.ToggleRecord();
                    panel.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                    panel.Takes.Hear(Played.Off(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                    panel.ToggleRecord();
                    string kept = panel.KeepReviewed();
                    WpfThread.PumpUntil(() => doc.Playlist.ChosenInView() == kept, 0, 20_000, $"{kept} in view, chosen is {doc.Playlist.SelectedBlock}");
                    Assert.Equal(kept, doc.Playlist.ChosenInView());
                    panel.Closed();
                }
                finally
                {
                    window.Content = null;
                    window.Close();
                    doc.Close();
                }
            });
        }

        TestFolders.DeleteWhenFree(folder);
    }

    [Fact]
    public async Task The_open_view_goes_to_the_clip_of_a_kept_take_and_the_take_can_be_exported_first()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-midi-out-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                string song = Song + string.Concat(Enumerable.Range(0, 80).Select(i => $"\n# line {i}")) + "\n";
                SongDocument doc = new(session, Path.Combine(folder, "song.amplet"), song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                doc.ViewIndex = 1;
                string file = Path.Combine(folder, "out.mid");
                KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { }, AskMidiFile = _ => file });
                panel.ToggleRecord();
                panel.Takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                panel.Takes.Hear(Played.Off(System.Diagnostics.Stopwatch.GetTimestamp(), 60));
                panel.ToggleRecord();
                panel.ExportMidi();
                Assert.Equal(60, Assert.Single(Notes(Read(File.ReadAllBytes(file)), 1)).Pitch);
                Assert.True(panel.IsReviewing);   // the take is still there
                Assert.Equal(song, doc.Text);

                string clip = panel.KeepReviewed();
                Assert.StartsWith("played-notes", clip, StringComparison.Ordinal);
                WpfThread.PumpUntil(() => doc.SourceLine.StartsWith("midi-clip " + clip, StringComparison.Ordinal), 0, 60_000);
                Assert.Equal(1, doc.ViewIndex);

                doc.AskMidiFile = _ => file;
                doc.ExportMidi("lead");
                Assert.Equal(2, Notes(Read(File.ReadAllBytes(file)), 1).Length);
                panel.Closed();
                doc.Close();
            });
            Assert.True(session.FlushRedux(TimeSpan.FromSeconds(30)));   // the end of a session writes in the background: nothing may hold a file when the folder goes
        }

        TestFolders.DeleteWhenFree(folder);
    }
}
