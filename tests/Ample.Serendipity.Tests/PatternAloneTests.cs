using System.IO;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>The Pattern play of the Sequencer (Z9): a pattern plays alone, also when it is not on the playlist, like the web's PAT mode (issue 238).</summary>
public sealed class PatternAloneTests
{
    private const string Seq =
        "# two patterns, one placed\n"
        + "sequencer 1\n"
        + "channel kick drum sample=samples/kick.wav\n"
        + "pattern placed bars=1\n"
        + "  kick ................\n"
        + "pattern alone bars=2\n"
        + "  kick x...x...x...x...\n"
        + "playlist\n"
        + "  clip placed track=1 at=1 for=2\n"
        + "  loop at=1 for=2\n";

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public void A_pattern_alone_is_its_only_clip_at_bar_one_without_a_loop_and_keeps_the_rest()
    {
        SequenceFile seq = SequenceFile.Parse(Seq);
        SequenceFile alone = SequenceEdits.IsolatePattern(seq, "alone")!;
        Assert.Equal([new SeqClip("alone", 1, 1, 2)], alone.Clips);
        Assert.Null(alone.Loop);
        Assert.Equal(seq.Channels, alone.Channels);
        Assert.Equal(seq.Patterns.Select(p => p.Name), alone.Patterns.Select(p => p.Name));
        Assert.Equal(alone.Format(), SequenceFile.Parse(alone.Format()).Format());   // the engine reads what it writes
        Assert.Null(SequenceEdits.IsolatePattern(seq, "nope"));
        Assert.Null(SequenceEdits.IsolatePattern(seq, null));
        Assert.Equal(Seq, seq.Format());                                            // the sequence itself is not changed
    }

    [Fact]
    public async Task A_pattern_that_is_not_on_the_playlist_is_built_alone_with_sound_and_the_song_stays_as_it_is()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-patternalone-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
            short[] click = new short[200];
            click[0] = 30000;   // a tiny sample: one loud click
            Directory.CreateDirectory(Path.Combine(project, "samples"));
            File.WriteAllBytes(Path.Combine(project, "samples", "kick.wav"), Wav.Encode(click, 44100));
            Directory.CreateDirectory(Path.Combine(project, "sequences"));
            File.WriteAllText(Path.Combine(project, "sequences", "z9.seq"), Seq);
            string songPath = Path.Combine(project, "z9.amplet");
            string song = "composition \"z9\" { ample 1  tempo 120  master-seed 1 }\nsequencer sq at 1 for 2 {\n  file sequences/z9.seq\n}\n";
            File.WriteAllText(songPath, song);

            (WaveSource? playlist, string playlistMessage) = await session.BuildBlockAsync(songPath, song, "sq");
            Assert.True(playlist is not null, playlistMessage);
            Assert.False(HasSound(session, playlist!), "the playlist plays only the silent pattern");

            string isolated = SequenceEdits.IsolatePattern(SequenceFile.Parse(Seq), "alone")!.Format();
            (WaveSource? alone, string aloneMessage) = await session.BuildBlockAsync(songPath, song, "sq", draft: ("sequence", isolated));
            Assert.True(alone is not null, aloneMessage);
            Assert.NotEqual(playlist!.DataId, alone!.DataId);
            Assert.True(HasSound(session, alone), "the pattern that is not on the playlist sounds when it plays alone");

            (WaveSource? missing, _) = await session.BuildBlockAsync(songPath, song, "no-such-block", draft: ("sequence", isolated));
            Assert.Null(missing);
            Assert.Equal(song, File.ReadAllText(songPath));                                         // the song is not changed
            Assert.Equal(Seq, File.ReadAllText(Path.Combine(project, "sequences", "z9.seq")));      // nor the sequence file
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(true, true, false, "a", "b", SequencerView.PatternSwitchAction.SwapWhilePlaying)]    // Pattern plays: the new tab is built alone and swapped in
    [InlineData(true, true, true, "a", "b", SequencerView.PatternSwitchAction.SwapWhilePlaying)]     // also while a live build runs (the newest wins)
    [InlineData(true, false, true, "a", "b", SequencerView.PatternSwitchAction.BuildAgain)]          // the old pattern was still building: build the new one
    [InlineData(true, false, false, "a", "b", SequencerView.PatternSwitchAction.None)]               // stopped: the next Play builds it
    [InlineData(false, true, false, "a", "b", SequencerView.PatternSwitchAction.None)]               // Song plays the playlist, a tab does not change it
    [InlineData(false, false, true, "a", "b", SequencerView.PatternSwitchAction.None)]
    [InlineData(true, true, false, "a", "a", SequencerView.PatternSwitchAction.None)]                // the same tab again
    [InlineData(true, true, false, null, "a", SequencerView.PatternSwitchAction.SwapWhilePlaying)]
    public void Switching_the_pattern_tab_while_Pattern_plays_builds_the_new_pattern_and_swaps_it_in(
        bool patternMode, bool playing, bool building, string? before, string after, SequencerView.PatternSwitchAction expected)
    {
        Assert.Equal(expected, SequencerView.PatternSwitch(patternMode, playing, building, before, after));
    }

    private static bool HasSound(StudioSession session, WaveSource source)
    {
        using Stream data = session.OpenBlockSound(source, CancellationToken.None);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        StereoBuffer buffer = StereoWav.Decode(ms.ToArray()).Buffer;
        return buffer.Left.Any(s => s != 0) || buffer.Right.Any(s => s != 0);
    }
}
