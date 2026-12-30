using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// #3152: the volume, expression and pan of a clip in the live tree of Fuse: every block after the instrument gives the samples of the build, a clip placed later keeps the
/// place of its curves, two clips each have their own, and a volume that is changed while it plays is heard.
/// </summary>
public sealed class FuseClipLevelsTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-clip-levels-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    // the curve of the lead starts in bar 2, where its clip is placed; the piano goes dry into the mixer
    private static string Song(int ample, string lead, string low) => $$"""
        composition "levels" { ample {{ample}}  tempo 120  master-seed 7 }

        midi-clip melody at 2 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        {{lead}}
        }

        midi-clip bottom at 1 for 3 {
          notes 1:0:2:48:110 2:0:2:55:100 3:0:2:48:100
        {{low}}
        }

        synth tune at 2 for 2 {
          from melody.notes -> notes
        }

        piano keys at 1 for 3 {
          from bottom.notes -> notes
        }

        eq tone {
          low 6
          from tune.audio -> audio
        }

        mixer blend {
          inputs 2
          from tone.audio -> audio1
          from keys.audio -> audio2
        }

        master final {
          tail off
          from blend.audio -> audio
        }
        """;

    private const string Curves = "  volume auto(1:0, 3:-24)\n  expression -2.5\n  pan auto(1:-80, 3:80)\n", Fixed = "  volume -6\n  pan -35\n";

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private async Task<short[][]> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        Assert.Equal(16, reader.WaveFormat.BitsPerSample);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (2 * channels);
        return [.. Enumerable.Range(0, 2).Select(c => Enumerable.Range(0, frames).Select(f => BitConverter.ToInt16(bytes, ((f * channels) + Math.Min(c, channels - 1)) * 2)).ToArray())];
    }

    private async Task<(FuseChainVoice Voice, FusePlan Plan, List<Stream> Opened)> LiveAsync(string song, string target, int rate)
    {
        AmpleDocument parsed = session!.ParseForPlay(song);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        Assert.Equal(string.Empty, plan.Why);
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        Assert.Contains(voice.Tree(), v => (v.Input is PlacedInput p ? p.Inner : v.Input) is InstrumentInput);   // live, not from its take
        return (voice, plan, opened);
    }

    private static int[] Pull(FuseChainVoice voice, int frames)
    {
        int[] got = new int[frames * 2];
        bool waiting = FuseWorkers.BeginWait();   // for this thread only: after an await a test may be on another one
        try
        {
            for (int at = 0; at < frames; at += 441)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
                int n = Math.Min(441, frames - at);
                Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
            }
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
        }

        return got;
    }

    [Theory]
    [InlineData(1, "tone")]
    [InlineData(1, "keys")]
    [InlineData(1, "blend")]
    [InlineData(2, "blend")]
    public async Task The_live_tree_is_the_build(int ample, string target)
    {
        string song = Song(ample, Curves, Fixed);
        short[][] expected = await TakeOf(song, target), plain = await TakeOf(Song(ample, string.Empty, string.Empty), target);
        Assert.NotEqual(plain[0], expected[0]);
        int rate = FuseChainHost.ChainRate(session!.Parse(song)), frames = expected[0].Length;
        (FuseChainVoice voice, _, List<Stream> opened) = await LiveAsync(song, target, rate);
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = Pull(voice, frames);
            int diff = Enumerable.Range(0, frames).FirstOrDefault(i => got[2 * i] != expected[0][i] || got[(2 * i) + 1] != expected[1][i], -1);
            Assert.True(diff < 0, diff < 0 ? string.Empty : $"{target} at {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}, build {expected[0][diff]} {expected[1][diff]}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // the whole song is the build of the new text from the frame the edit is taken; a pan makes a mono piano stereo, and then the tree is made again
    [Fact]
    public async Task A_volume_changed_while_it_plays_is_heard_and_a_new_pan_asks_for_a_new_tree()
    {
        string song = Song(1, string.Empty, "  volume -6"), softer = Song(1, string.Empty, "  volume -20"), panned = Song(1, string.Empty, "  volume -6\n  pan 50");
        short[][] after = await TakeOf(softer, "keys");
        int rate = FuseChainHost.ChainRate(session!.Parse(song));
        (FuseChainVoice voice, FusePlan plan, List<Stream> opened) = await LiveAsync(song, "keys", rate);
        try
        {
            const int At = 441 * 60;
            Pull(voice, At);
            (bool refused, _) = await FuseChainHost.RenoteAsync(session!, songPath, panned, session!.ParseForPlay(panned), plan, voice, ["bottom"], rate);
            Assert.False(refused);
            (bool done, string why) = await FuseChainHost.RenoteAsync(session!, songPath, softer, session!.ParseForPlay(softer), plan, voice, ["bottom"], rate);
            Assert.True(done, why);
            int[] got = Pull(voice, 44100);
            Assert.All(Enumerable.Range(0, 44100), i => Assert.Equal(after[0][At + i], got[2 * i]));
            Assert.Contains(after[0].Skip(At).Take(44100), s => s != 0);
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // #3570: the piano roll writes a clip on one line over several lines at the first edit; that edit is new notes alone, and it is heard without a new tree
    [Theory]
    [InlineData("midi-clip bottom at 1 for 3 { notes 1:0:2:48:110 2:0:2:60:100 3:0:2:52:100 }")]
    [InlineData("midi-clip bottom at 1 for 3 {\n  notes 1:0:2:48:110 2:0:2:60:100 3:0:2:52:100\n}")]
    public async Task New_notes_in_a_clip_on_one_line_are_heard_while_it_plays(string edited)
    {
        string plain = Song(1, string.Empty, string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal);
        int from = plain.IndexOf("midi-clip bottom", StringComparison.Ordinal), to = plain.IndexOf('}', from) + 1;
        string With(string clip) => plain[..from] + clip + plain[to..];
        string song = With("midi-clip bottom at 1 for 3 { notes 1:0:2:48:110 2:0:2:55:100 3:0:2:48:100 }"), now = With(edited);
        AmpleDocument parsed = session!.ParseForPlay(now);
        IReadOnlyCollection<string>? clips = FuseChainHost.ClipsOnly(session.ParseForPlay(song), parsed);
        Assert.Equal(["bottom"], clips);
        short[][] before = await TakeOf(song, "keys"), after = await TakeOf(now, "keys");
        int rate = FuseChainHost.ChainRate(session.Parse(song));
        (FuseChainVoice voice, FusePlan plan, List<Stream> opened) = await LiveAsync(song, "keys", rate);
        try
        {
            const int At = 441 * 60;
            Pull(voice, At);
            (bool done, string why) = await FuseChainHost.RenoteAsync(session, songPath, now, parsed, plan, voice, clips!, rate);
            Assert.True(done, why);
            int[] got = Pull(voice, rate * 3);
            Assert.All(Enumerable.Range(0, rate * 3), i => Assert.Equal(after[0][At + i], got[2 * i]));
            Assert.NotEqual(before[0].Skip(At).Take(rate * 3), after[0].Skip(At).Take(rate * 3));   // the new note is in what was heard
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }
}
