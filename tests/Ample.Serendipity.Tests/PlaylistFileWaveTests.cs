using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The clips of a sound file in the Playlist: which part of the file they show, and which of them are silent.</summary>
public sealed class PlaylistFileWaveTests
{
    // a bar is two seconds
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Song(string body) => Parser.Parse(
        "composition \"w\" { ample 4  tempo 120  master-seed 1 }\n\nimport-audio riser at 4 for 4, 10 for 4 {\n  file a.wav\n" + body + "}\n\nmaster out {\n  from riser.audio -> audio\n}\n",
        Spec);

    private static WavePeaks Peaks(double seconds) => new(Enumerable.Repeat(-0.5f, 1000).ToArray(), Enumerable.Repeat(0.5f, 1000).ToArray(), seconds);

    private static List<string?> Silences(string body, double seconds = 5)
    {
        List<string?> said = [];
        WpfThread.Run(() => said.AddRange(Said(body, seconds)));
        return said;
    }

    private static PlaylistView View(string body, double seconds)
    {
        AmpleDocument doc = Song(body);
        PlaylistView view = new();
        view.Show(doc, Spec, []);
        view.Derive();
        view.SetFileWaves(new Dictionary<string, FileWave> { ["riser"] = SongDocument.FileWaveOf(doc.Blocks.First(b => b.Name == "riser"), Peaks(seconds), 120)! });
        return view;
    }

    private static List<string?> Said(string body, double seconds)
    {
        PlaylistView view = View(body, seconds);
        return view.Layout.Lines.SelectMany(l => l.Clips).Where(c => c.Block == "riser").OrderBy(c => c.At).Select(view.SilenceOf).ToList();
    }

    [Fact]
    public void A_clip_after_the_end_of_the_file_is_silent_unless_the_file_begins_again()
    {
        Assert.Equal(new List<string?> { null, "The sound file is over before this clip." }, Silences(string.Empty));
        Assert.Equal(new List<string?> { null, null }, Silences("  placements restart\n"));
        Assert.Equal(new List<string?> { null, null }, Silences("  loop on\n"));
        Assert.Equal(new List<string?> { null, null }, Silences(string.Empty, 13));   // the file is longer than the twelve seconds to the second clip
        Assert.Equal(new List<string?> { null, "The sound file is over before this clip." }, Silences("  end 11\n", 13));
    }

    [Fact]
    public void A_file_with_silent_clips_can_begin_again_in_all_and_one_that_was_cut_in_pieces_cannot()
    {
        List<bool> said = [];
        WpfThread.Run(() => said.AddRange([
            View(string.Empty, 5).OnlyFirstClipSounds("riser"),
            View(string.Empty, 13).OnlyFirstClipSounds("riser"),   // the second clip goes on in the file
            View("  placements restart\n", 5).OnlyFirstClipSounds("riser"),
            View(string.Empty, 5).OnlyFirstClipSounds("other"),
        ]));
        Assert.Equal([true, false, false, false], said);
    }

    [Fact]
    public void A_double_click_makes_a_clip_of_a_sound_file_as_long_as_its_first_one()
    {
        List<int> bars = [];
        WpfThread.Run(() =>
        {
            AmpleDocument doc = Parser.Parse(
                "composition \"w\" { ample 4  tempo 120  master-seed 1 }\n\nimport-audio hit at 1 for 1, 3 for 2 {\n  file a.wav\n}\n\nsynth bass at 1 for 1 {\n}\n\nmixer mix {\n"
                + "  from hit.audio -> audio1\n  from bass.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n",
                Spec);
            PlaylistView view = new();
            view.Show(doc, Spec, []);
            view.Derive();
            int Clicked(string block) => view.ClickedLength(view.Layout.Lines.First(l => l.Clips.Any(c => c.Block == block)), block);
            bars.Add(Clicked("hit"));
            bars.Add(Clicked("bass"));
        });
        Assert.Equal([1, 4], bars);
    }

    [Fact]
    public void A_new_clip_next_to_a_silent_one_stays_on_the_line_and_every_clip_begins_the_file_again()
    {
        string song = "composition \"w\" { ample 4  tempo 120  master-seed 1 }\n\nimport-audio riser at 4 for 4, 10 for 4 {\n  file a.wav\n}\n\nmixer mix {\n  from riser.audio -> audio1\n}\n\n"
            + "master out {\n  from mix.audio -> audio\n}\n";
        SongEditContext context = new(Spec, text => Parser.Parse(text, Spec), () => new ParseOptions());
        SongEditResult made = SongDocument.RepeatClip(song, context, "riser", 16, 4, 0, all: true);
        Assert.True(made.Ok, made.Error);
        Assert.Contains("import-audio riser at 4 for 4, 10 for 4, 16 for 4 {\n  file a.wav\n  placements restart\n", made.Text!.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.DoesNotContain("riser-again", made.Text, StringComparison.Ordinal);
        SongEditResult pieces = SongDocument.RepeatClip(song, context, "riser", 16, 4, 0, all: false);   // a file in pieces: the clips that are there stay as they are
        Assert.Contains("riser-again", pieces.Text!, StringComparison.Ordinal);
    }

    [Fact]
    public void The_wave_is_the_stretch_the_block_plays()
    {
        FileWave Of(string body) => SongDocument.FileWaveOf(Song(body).Blocks.First(b => b.Name == "riser"), Peaks(10), 120)!;
        Assert.Equal(4, Of("  start 2\n  end 6\n").Wave.Seconds, 6);
        Assert.Equal(1, Of("  offset 2 beats\n").Shift, 6);
        Assert.Equal(-1.5, Of("  offset -1.5\n").Shift, 6);
        BlockNode late = Song("  offset 2 beats\n").Blocks.First(b => b.Name == "riser");
        Assert.Equal(-1, SongDocument.FileWaveOf(late, Peaks(10), 120, old: true)!.Shift, 6);   // a 24-bit file in a song of ample 3 (FileStart)
        Assert.True(Of("  placements restart\n").Again);
        Assert.Null(SongDocument.FileWaveOf(Song("  loop on\n  loop_start 1\n").Blocks.First(b => b.Name == "riser"), Peaks(10), 120));
    }

    [Fact]
    public void The_offset_of_a_deep_file_counts_by_the_take_of_the_block_not_only_of_the_song()
    {
        AmpleDocument Ample3(string head, string body) => Parser.Parse(
            "composition \"w\" { ample 3  " + head + "tempo 120  master-seed 1 }\n\nimport-audio riser at 4 for 4 {\n  file a.wav\n  offset 1\n" + body + "}\n\n"
            + "master out {\n  from riser.audio -> audio\n}\n",
            Spec);
        bool Old(AmpleDocument doc) => SongDocument.CountsOld(doc.Blocks.First(b => b.Name == "riser"), doc, 3, deep: true);
        Assert.True(Old(Ample3(string.Empty, string.Empty)), "ample 3, float song: the build counts the offset the old way");
        Assert.True(Old(Ample3("takes 16  ", "  takes float\n")), "a 16-bit song, but the block keeps float: the float path, the old way");
        Assert.False(Old(Ample3(string.Empty, "  takes 16\n")), "a float song, but the block says 16: the 16-bit path counts the offset the new way");
        Assert.False(SongDocument.CountsOld(Ample3(string.Empty, string.Empty).Blocks.First(b => b.Name == "riser"), Ample3(string.Empty, string.Empty), 3, deep: false),
            "a 16-bit file never");
    }

    [Fact]
    public void A_waveform_is_trusted_to_rewrite_clips_only_while_it_was_made_from_the_file_and_the_block_as_they_are()
    {
        BlockNode block = Song(string.Empty).Blocks.First(b => b.Name == "riser");
        DateTime written = new(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);
        string made = SongDocument.WaveStamp(block, @"C:\p\a.wav", written, old: false, 120);
        Assert.Equal(made, SongDocument.WaveStamp(block, @"C:\p\a.wav", written, old: false, 120));
        Assert.NotEqual(made, SongDocument.WaveStamp(block, @"C:\p\a.wav", written.AddSeconds(1), old: false, 120));   // the file was replaced on the disk
        Assert.NotEqual(made, SongDocument.WaveStamp(block, @"C:\p\b.wav", written, old: false, 120));   // another file
        Assert.NotEqual(made, SongDocument.WaveStamp(Song("  end 3\n").Blocks.First(b => b.Name == "riser"), @"C:\p\a.wav", written, old: false, 120));   // a parameter changed
        Assert.NotEqual(made, SongDocument.WaveStamp(block, @"C:\p\a.wav", written, old: true, 120));   // the offset counts the other way now
        Assert.NotEqual(made, SongDocument.WaveStamp(block, @"C:\p\a.wav", written, old: false, 140));   // another tempo
    }
}
