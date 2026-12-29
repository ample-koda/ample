using System.IO;
using System.Windows;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A new sound in the Studio is connected in the change that adds it, the rack writes the song, and a kept sequence is written back into it (issues 2, 5, 9, 32, 36 and 37).</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class NewSoundTests
{
    private const string Song = "composition \"n\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "drums beat at 1 for 4 {\n  pattern kick:x...x...x...x... snare:....x.......x...\n}\n\n"
        + "sequencer sq at 1 for 4 {\n  sequence {\n    # the band\n    sequencer 1\n    channel kick drum sample=samples/kick.wav\n    pattern a bars=1\n      kick x...x...x...x...\n"
        + "    playlist\n      clip a track=1 at=1 for=4\n  }\n}\n\n"
        + "mixer console {\n  inputs 4\n  from beat.audio -> audio1\n  from sq.audio -> audio2\n}\n\nmaster out {\n  from console.audio -> audio\n}\n";

    private static void Settle(SongDocument doc) => WpfThread.PumpUntilChecked(doc);

    private static async Task Run(Action<SongDocument> body, string connect = "on")
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-new-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "new.amplet"), Song);
                Window window = new() { Width = 900, Height = 600, Content = doc, ShowActivated = false };
                window.Show();
                StudioBehaviour.Attach(new StudioSettings());
                StudioBehaviour.Set("sound.connect", connect);
                try
                {
                    WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                    body(doc);
                }
                finally
                {
                    StudioBehaviour.Attach(null);
                    window.Close();
                }
            });
        }
        finally
        {
            try { Directory.Delete(project, true); } catch (IOException) { }
        }
    }

    [Fact]
    public Task A_new_instrument_plays_into_the_mixer_and_one_undo_takes_both_away() => Run(doc =>
    {
        doc.AddBlock("synth");
        Settle(doc);
        Assert.Contains(doc.Parsed!.Blocks.First(b => b.Name == "console").Froms, f => f.Block == "synth");
        Assert.DoesNotContain(doc.Parsed.Diagnostics, d => d.Code == "L007");
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task For_somebody_who_never_chose_a_new_instrument_stays_loose_as_it_always_was() => Run(
        doc =>
        {
            doc.AddBlock("synth");
            Settle(doc);
            Assert.Equal(2, doc.Parsed!.Blocks.First(b => b.Name == "console").Froms.Count);
        },
        Workflow.FirstValue("sound.connect", Workflow.Ample));

    [Fact]
    public Task An_effect_is_not_connected_by_itself() => Run(doc =>
    {
        doc.AddBlock("tremolo");
        Settle(doc);
        Assert.Equal(2, doc.Parsed!.Blocks.First(b => b.Name == "console").Froms.Count);
    });

    [Fact]
    public Task Steps_of_the_rack_are_one_change_and_leave_the_other_voice() => Run(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow kick = rack.View.Rows.First(r => r is { Kind: RackRowKind.Voice, Name: "kick" });
        rack.SetSteps(kick, [kick.Steps![1], kick.Steps[2], kick.Steps[3]], 'x', painted: true);
        Assert.Contains("pattern kick:xxxxx...x...x... snare:....x.......x...", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task A_channel_of_a_kept_sequence_is_written_in_the_song_with_its_comments() => Run(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow kick = rack.View.Rows.First(r => r is { Kind: RackRowKind.Channel, Name: "kick" });
        rack.SetSteps(kick, [kick.Steps![2]], 'X', painted: false);
        Assert.Contains("      kick x.X.x...x...x...", doc.Text, StringComparison.Ordinal);
        Assert.Contains("    # the band", doc.Text, StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(Song, doc.Text);
    });

    [Fact]
    public Task A_step_in_the_file_of_a_sequence_is_a_step_of_the_undo_of_the_song() => Run(doc =>
    {
        const string sequence = "# the band\nsequencer 1\nchannel kick drum sample=samples/kick.wav\npattern a bars=1\n  kick x...x...x...x...\nplaylist\n  clip a track=1 at=1 for=4\n";
        string folder = Path.Combine(doc.ProjectRoot, "sequences"), file = Path.Combine(folder, "a.ampleseq");
        Directory.CreateDirectory(folder);
        File.WriteAllText(file, sequence);
        string Now()
        {
            Task written = doc.FilesWritten();
            WpfThread.PumpUntil(() => written.IsCompleted, 0, 60_000);
            return File.ReadAllText(file);
        }

        doc.SetParameter("beat", "swing", "10%");   // a step of the song, before the one of the file
        string song = doc.Text;
        doc.AddSource("\nsequencer filed at 1 for 4 {\n  file sequences/a.ampleseq\n}\n", "Added a sequencer.");
        Settle(doc);
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow kick = rack.View.Rows.First(r => r is { Kind: RackRowKind.Channel, Block: "filed" });
        rack.SetSteps(kick, [kick.Steps![1]], 'x', painted: true);
        rack.SetSteps(kick, [kick.Steps[2]], 'x', painted: true);   // at once, before the first write is done
        Assert.Contains("  kick xxx.x...x...x...", Now(), StringComparison.Ordinal);
        Assert.Contains("# the band", Now(), StringComparison.Ordinal);
        doc.Undo();
        Assert.Contains("  kick xx..x...x...x...", Now(), StringComparison.Ordinal);
        doc.Undo();
        Assert.Equal(sequence, Now());
        doc.Undo();   // the same Undo goes on in the song
        Assert.Equal(song, doc.Text);
        doc.Redo();
        doc.Redo();
        Assert.Contains("  kick xx..x...x...x...", Now(), StringComparison.Ordinal);
        File.WriteAllText(file, sequence + "# somebody else\n");
        doc.Undo();
        Assert.EndsWith("# somebody else\n", Now(), StringComparison.Ordinal);   // never written over
    });

    [Fact]
    public Task A_sequence_that_was_changed_in_another_place_is_not_written_over() => Run(doc =>
    {
        string before = doc.KeptSequence("sq")!;
        doc.SetParameter("sq", "lanes", "lane1=kick");   // another parameter: the sequence is the same
        Assert.True(doc.WriteKeptSequence("sq", before, before.Replace("x...x...x...x...", "xxxxxxxxxxxxxxxx", StringComparison.Ordinal), "all"));
        string now = doc.Text;
        Assert.False(doc.WriteKeptSequence("sq", before, before, "old"));
        Assert.Equal(now, doc.Text);
    });

    [Fact]
    public Task The_strip_of_a_row_changes_places_and_the_level_is_that_of_the_mixer() => Run(doc =>
    {
        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        RackRow beat = rack.View.Rows.First(r => r is { Kind: RackRowKind.Block, Name: "beat" });
        Assert.Equal(("console", 0), beat.Mixer);
        rack.SetStrip(beat, pan: false, -6);
        Assert.Contains("gains", doc.Text, StringComparison.Ordinal);
        Settle(doc);
        rack.Draw();
        rack.MoveStrip(rack.View.Rows.First(r => r.Name == "beat"), 1);
        Settle(doc);
        BlockNode console = doc.Parsed!.Blocks.First(b => b.Name == "console");
        Assert.Contains("0 -6", console.Parameters.First(p => p.Name == "gains").Value, StringComparison.Ordinal);   // the level went along
    });

    [Fact]
    public Task One_hit_of_a_voice_is_a_song_that_builds_and_never_touches_the_text() => Run(doc =>
    {
        (string Text, string Key) hit = SongDocument.OneHit(doc.Text, doc.Session.Parse, "beat", "snare")!.Value;
        AmpleDocument one = doc.Session.Parse(hit.Text);
        BlockNode beat = one.Blocks.First(b => b.Name == "beat");
        Assert.Equal("snare:x...............", beat.Parameters.First(p => p.Name == "pattern").Value);
        Assert.Equal([(1, 1)], beat.Parts.Select(p => (p.At, p.Length)));
        Assert.DoesNotContain(one.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(Song, doc.Text);
        Assert.NotEqual(hit.Key, SongDocument.OneHit(doc.Text, doc.Session.Parse, "beat", "kick")!.Value.Key);
        Assert.Null(SongDocument.OneHit(doc.Text, doc.Session.Parse, "sq", "kick"));
    });

    [Fact]
    public Task A_click_on_a_voice_plays_what_the_build_has_in_its_first_beat() => Run(doc =>
    {
        const int PerBar = 88200, Beat = PerBar / 16 * 4;   // 44100 Hz, 120 BPM; a step is a whole number of frames, so the second beat begins at 22048
        short[] Bar(string text)
        {
            AmpleDocument parsed = AmpleVersions.ForBuild(doc.Session.Parse(text));
            Ample.Audio.Engine.RenderRequest request = new(parsed.Blocks.First(b => b.Name == "beat"), doc.Session.Spec.Templates["drums"], 44100, PerBar, 1, 1, new HashSet<int> { 1 },
                new Dictionary<string, byte[]>(), 1, doc.Session.ProjectRoot)
            { AmpleVersion = AmpleVersions.Of(parsed) };
            IReadOnlyList<Ample.Audio.Engine.RenderOutput> made = Ample.Audio.Engine.BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None)
                .AsTask().GetAwaiter().GetResult();
            return Ample.Audio.Engine.ChannelAudio.Decode(made.First(o => o.Role == "audio").Data).Buffer.Left;
        }

        // in the first beat of the song only the kick plays: the click must sound the same, sample for sample
        short[] build = Bar(doc.Text)[..Beat], click = Bar(SongDocument.OneHit(doc.Text, doc.Session.Parse, "beat", "kick")!.Value.Text)[..Beat];
        Assert.Contains(build, s => s != 0);
        Assert.Equal(build, click);
    });

    [Fact]
    public Task A_sound_dropped_on_the_playlist_of_the_sequencer_is_a_clip_there_and_a_text_file_changes_nothing() => Run(doc =>
    {
        string folder = Path.Combine(doc.Session.ProjectRoot, "samples"), sound = Path.Combine(folder, "ping.wav"), words = Path.Combine(folder, "words.txt");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(sound, Wav(3));
        File.WriteAllText(words, "hello");
        KeptSequenceWindow window = new(doc, "sq");
        try
        {
            void Drop(string file, int at, int track)
            {
                // as in the Studio, where a drop comes from the window: what is after an await goes on on this thread
                SynchronizationContext? before = SynchronizationContext.Current;
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                Task put;
                try { put = window.View.DropSoundAsync(file, at, track); }
                finally { SynchronizationContext.SetSynchronizationContext(before); }
                WpfThread.PumpUntil(() => put.IsCompleted, 0, 60_000);
                Assert.True(put.IsCompletedSuccessfully, put.Exception?.ToString());
                Settle(doc);
            }

            Drop(words, 5, 3);
            Assert.Equal(Song, doc.Text);
            Drop(sound, 5, 3);   // three seconds are two bars at 120
            Assert.Contains("channel ping loop file=samples/ping.wav bars=2", doc.Text, StringComparison.Ordinal);
            Assert.Matches(@"clip \S+ track=3 at=5 for=2", doc.Text);
            Assert.Contains("# the band", doc.Text, StringComparison.Ordinal);
            doc.Undo();   // the channel, the pattern and the clip are one step
            Assert.Equal(Song, doc.Text);
        }
        finally
        {
            window.Close();
        }
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task A_sound_dropped_on_the_playlist_plays_at_once_and_with_alt_after_connect(bool alt) => Run(
        doc =>
        {
            string folder = Path.Combine(doc.Session.ProjectRoot, "samples"), sound = Path.Combine(folder, "ping.wav");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(sound, Wav(3));
            SynchronizationContext? before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
            Task put;
            try { put = doc.DropOnPlaylistAsync(sound, 3, null, alt); }
            finally { SynchronizationContext.SetSynchronizationContext(before); }
            WpfThread.PumpUntil(() => put.IsCompleted, 0, 60_000);
            Assert.True(put.IsCompletedSuccessfully, put.Exception?.ToString());
            Settle(doc);
            bool Plays() => doc.Parsed!.Blocks.First(b => b.Name == "console").Froms.Any(f => f.Block == "ping");
            Assert.Equal((3, 2), doc.Parsed!.Blocks.First(b => b.Name == "ping").Parts.Select(p => (p.At, p.Length)).Single());
            Assert.Equal(!alt, Plays());
            if (alt)
            {
                doc.ConnectSound("ping");   // what the menu of the loose block does
                Settle(doc);
                Assert.True(Plays());
                doc.Undo();
                Settle(doc);
                Assert.False(Plays());
            }

            doc.Undo();   // the block, its file, its bars and its cable are one step
            Assert.Equal(Song, doc.Text);
        },
        Workflow.FirstValue("sound.connect", Workflow.Ample));

    [Fact]
    public void A_loose_block_has_a_menu_that_connects_it() => WpfThread.Run(() =>
    {
        PlaylistView view = new();
        List<string> asked = [];
        view.ConnectRequested += asked.Add;
        System.Windows.Controls.MenuItem connect = view.LooseItems("ping")[0];
        Assert.Equal("Connect to the mixer", connect.Header);
        connect.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Assert.Equal(["ping"], asked);
    });

    // silence of some seconds: 44.1 kHz, 16 bit, mono
    private static byte[] Wav(int seconds)
    {
        int data = seconds * 88200;
        using MemoryStream file = new();
        using BinaryWriter write = new(file);
        write.Write("RIFF"u8);
        write.Write(36 + data);
        write.Write("WAVEfmt "u8);
        write.Write(16);
        write.Write((short)1);
        write.Write((short)1);
        write.Write(44100);
        write.Write(88200);
        write.Write((short)2);
        write.Write((short)16);
        write.Write("data"u8);
        write.Write(data);
        write.Write(new byte[data]);
        write.Flush();
        return file.ToArray();
    }

    [Fact]
    public Task The_rack_writes_a_length_and_a_swing_of_a_voice_and_of_a_channel() => Run(doc =>
    {
        IReadOnlyList<DrumVoice> voices = StepPatterns.ParseDrums("kick:x...x... snare:....x...", 8, 4).Voices;
        (IReadOnlyList<DrumVoice> longer, int none) = ChannelRackSong.WithLength(voices, 8, 16);
        Assert.Equal((0, "kick:x...x........... snare:....x..........."), (none, StepPatterns.FormatDrums(longer, 4)));
        (IReadOnlyList<DrumVoice> shorter, int lost) = ChannelRackSong.WithLength(voices, 8, 4);
        Assert.Equal((2, "kick:x... snare:...."), (lost, StepPatterns.FormatDrums(shorter, 4)));

        SongDocument.SongRackPanel rack = new(doc);
        rack.Draw();
        rack.SetOwnSwing(rack.View.Rows.First(r => r is { Block: "sq", Name: "kick" }), 30);
        Settle(doc);
        Assert.Contains("channel kick drum sample=samples/kick.wav swing=30", doc.Text, StringComparison.Ordinal);
        rack.Draw();
        Assert.Equal(30, rack.View.Rows.First(r => r is { Block: "sq", Name: "kick" }).Swing);
        rack.SetOwnSwing(rack.View.Rows.First(r => r is { Block: "beat", Name: "snare" }), 25);
        Settle(doc);
        Assert.Contains("snare:....x.......x...@s25", doc.Text, StringComparison.Ordinal);
        rack.Draw();
        rack.SetOwnSwing(rack.View.Rows.First(r => r is { Block: "beat", Name: "snare" }), null);
        Settle(doc);
        Assert.DoesNotContain("@s25", doc.Text, StringComparison.Ordinal);
    });

    [Fact]
    public Task The_pattern_that_is_open_in_the_rack_has_its_block_its_first_bar_and_its_length() => Run(doc =>
    {
        OpenPattern open = doc.PatternInRack()!;   // nothing is chosen: the first block with patterns
        Assert.Equal(("beat", DrumPatternSet.Main, (int?)1, 1), (open.Block, open.Pattern, open.At, open.Bars));
        // the same for a sequence: the first clip that plays the pattern, and null for one that no clip plays
        SequenceFile seq = SequenceFile.Parse(doc.KeptSequence("sq")!);
        BlockNode sq = doc.Parsed!.Blocks.First(b => b.Name == "sq");
        Assert.Equal(1, ChannelRackSong.FirstBar(sq, "a", seq));
        Assert.Null(ChannelRackSong.FirstBar(sq, "other", seq));
    });
}
