using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The curves of <see cref="RoomCurves"/> (delay time and feedback, reverb size and decay, distortion mix) in the Studio: its build of an ample 4 song
/// follows them on a float take, <c>curves ample-legacy-v0.3.0</c> keeps the ample 3 reading (a distortion's mix at 100 %), and the live tree plays
/// what the build made, bit for bit, with either word.
/// </summary>
public sealed class FuseRoomCurvesTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-room-live-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    // word: the curves line of all three effects ("" for none); mix: the distortion's mix (a curve, or a fixed value)
    private static string Song(string word, string mix = "auto(1:10, 3:90)")
    {
        string line = word.Length > 0 ? "  curves " + word + "\n" : string.Empty;
        return "composition \"room live\" { ample 4  tempo 120  master-seed 7 }\n\n"
            + "midi-clip melody at 1 for 2 {\n  notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120\n}\n\n"
            + "synth lead {\n  wave saw\n  from melody.notes -> notes\n}\n\n"
            + "distortion dirt {\n  drive 18 dB\n  mix " + mix + "\n" + line + "  from lead.audio -> audio\n}\n\n"
            + "delay echo {\n  time auto(1:80, 3:300)\n  feedback auto(1:20, 3:70)\n  mix 40 %\n" + line + "  from dirt.audio -> audio\n}\n\n"
            + "reverb room {\n  size auto(1:20, 3:95)\n  decay auto(1:30, 3:90)\n  mix 40 %\n" + line + "  from echo.audio -> audio\n}\n\n"
            + "master final {\n  from room.audio -> audio\n}\n";
    }

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("dirt")]
    [InlineData("echo")]
    [InlineData("room")]
    public async Task The_studio_build_follows_the_curves_in_ample_4_and_the_word_keeps_the_old_reading(string block)
    {
        (int[][] follow, bool isFloat) = await TakeOf(Song(string.Empty), block);
        Assert.True(isFloat, block + " makes a float take in ample 4");
        (int[][] written, _) = await TakeOf(Song(RoomCurves.Follow), block);
        (int[][] legacy, _) = await TakeOf(Song(RoomCurves.Legacy), block);
        Assert.True(Same(follow, written), "curves follow is the default of ample 4");
        Assert.False(Same(follow, legacy), block + ": the old reading sounds the same as the curve");
    }

    [Fact]
    public async Task The_old_reading_of_a_distortion_plays_its_mix_at_100_percent()
    {
        (int[][] legacy, _) = await TakeOf(Song(RoomCurves.Legacy), "dirt");
        (int[][] full, _) = await TakeOf(Song(RoomCurves.Legacy, "100 %"), "dirt");
        Assert.True(Same(legacy, full));
    }

    [Theory]
    [InlineData("", "dirt")]
    [InlineData("", "room")]
    [InlineData("ample-legacy-v0.3.0", "dirt")]
    [InlineData("ample-legacy-v0.3.0", "room")]
    public async Task The_live_tree_plays_what_the_build_made(string word, string target)
    {
        string song = Song(word);
        AmpleDocument parsed = session!.Parse(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, target, new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        (int[][] expected, bool wasFloat) = await TakeOf(song, target);
        int frames = expected[0].Length;
        List<Stream> opened = [];
        FuseChainVoice pulled = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, rate, 2, opened))!;
        Assert.Equal(wasFloat, pulled.GiveFloat());
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[frames * 2];
            // these blocks play from their takes: a pull gives what the take has read ahead (never silence in its place), so read on until it is there
            System.Diagnostics.Stopwatch stalled = System.Diagnostics.Stopwatch.StartNew();
            for (int at = 0; at < frames;)
            {
                Assert.True(SpinWait.SpinUntil(pulled.Ready, 5000), $"the takes did not read ahead at frame {at}");
                int n = Math.Min(441, frames - at);
                int now = pulled.Pull(got.AsSpan(at * 2, n * 2), n);
                if (now > 0) stalled.Restart();
                // test-pattern-ok: a hang limit (10 s without a single frame), not a time budget
                Assert.True(stalled.Elapsed < TimeSpan.FromSeconds(10), $"no frames after frame {at} for 10 s");
                at += now;
            }

            Assert.Contains(expected[0], s => Math.Abs(BitConverter.Int32BitsToSingle(s)) > 0.03);   // a sound, not silence
            int whole = frames - pulled.LatencyFrames;   // the last look-ahead frames need what comes after the take, and there the live tree begins its next lap
            int diff = Enumerable.Range(0, whole).FirstOrDefault(i => Differs(got[2 * i], expected[0][i]) || Differs(got[(2 * i) + 1], expected[^1][i]), -1);
            Assert.True(diff < 0, diff < 0 ? string.Empty
                : $"{target} differs from the build first at frame {diff}: live {got[2 * diff]} {got[(2 * diff) + 1]}, build {expected[0][diff]} {expected[^1][diff]}");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            pulled.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    // bit for bit, but -0 is 0: an echo that rings out ends there, and a sum that starts at 0 gives +0
    private static bool Differs(int live, int build) => live != build && ((live | build) & int.MaxValue) != 0;

    private static bool Same(int[][] a, int[][] b) => a.Length == b.Length && a.Zip(b).All(p => p.First.AsSpan().SequenceEqual(p.Second));

    private async Task<(int[][] Channels, bool Float)> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        int width = isFloat ? 4 : 2;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        int frames = got / (width * channels);
        int[][] result = [.. Enumerable.Range(0, channels).Select(_ => new int[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
            {
                int at = ((f * channels) + c) * width;
                result[c][f] = isFloat ? BitConverter.ToInt32(bytes, at) : BitConverter.ToInt16(bytes, at);
            }
        }

        return (result, isFloat);
    }
}
