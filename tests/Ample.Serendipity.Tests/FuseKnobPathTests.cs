using System.Diagnostics;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The sound path of a knob in a live chain: the turn of a live block, the read of the song for play, and the build of a tree that is made again.</summary>
public sealed class FuseKnobPathTests(Xunit.Abstractions.ITestOutputHelper output) : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-knobpath-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    private const string Song = "composition \"k\" { ample 1  tempo 120  master-seed 7 }\n\n"
        + "midi-clip theme at 1 for 6 {\n  notes 1:0:1:48:110 1:1:1:55:100 1:2:1:60:100 1:3:1:64:90 2:0:2:41:120 2:2:1:67:100\n}\n\n"
        + "synth lead {\n  from theme.notes -> notes\n}\n\n"
        + "eq tone {\n  low 4\n  from lead.audio -> audio\n}\n\n"
        + "volume level {\n  gain -2\n  from tone.audio -> audio\n}\n\n";

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (IOException) { /* a log file of the session */ }
        return Task.CompletedTask;
    }

    private static int Peak(int[] buffer, int frames)
    {
        int peak = 0;
        for (int i = 0; i < frames * 2; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
        return peak;
    }

    [Fact]
    public async Task A_turn_is_heard_in_the_next_buffer_and_the_numbers_of_the_path_are_printed()
    {
        StudioSession s = session!;
        Stopwatch watch = Stopwatch.StartNew();
        AmpleDocument parsed = s.ParseForPlay(Song);
        double readMs = watch.Elapsed.TotalMilliseconds;   // what Heard() costs on the UI thread when it has to read the song
        FusePlan plan = FusePlan.For(parsed, s.Spec, "level")!;
        List<Stream> opened = [];
        watch.Restart();
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(s, s.FirstSong, Song, parsed, plan, 48000, 2, opened))!;
        double buildMs = watch.Elapsed.TotalMilliseconds;   // the tree made again (without the pause before it)
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            int[] got = new int[480 * 2];
            int before = 0;
            for (int i = 0; i < 20; i++)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 10000));
                int n = voice.Pull(got, 480);
                before = Math.Max(before, Peak(got, n));
            }

            Assert.True(before > 100, "silent before the turn");
            AmpleDocument turned = s.ParseForPlay(Song.Replace("gain -2", "gain -30", StringComparison.Ordinal));
            BlockNode node = turned.Blocks.First(b => b.Name == "level");
            // one turn with the values that play now first: the first step of a session pays the JIT of the whole path once (a cold code path in a VM costs tens of ms),
            // the step the user drags is the one after it
            BlockNode same = s.ParseForPlay(Song).Blocks.First(b => b.Name == "level");
            Func<string, string> current = FuseParameters.Of(same, s.Spec, songVersion: AmpleVersions.Of(turned));
            Assert.True(voice.Turn(same, current, Ample.Audio.Engine.ChannelMode.Of(same, turned)), "the block does not take a turn live");
            watch.Restart();
            bool ok = voice.Turn(node, FuseParameters.Of(node, s.Spec, songVersion: AmpleVersions.Of(turned)), Ample.Audio.Engine.ChannelMode.Of(node, turned));
            double turnMs = watch.Elapsed.TotalMilliseconds;   // the UI thread's part of one knob step (Preview without the parse of Heard)
            Assert.True(ok, "the block does not take the turn live");
            int buffers = 0, after = before;
            for (; buffers < 20 && after > before / 4; buffers++)
            {
                Assert.True(SpinWait.SpinUntil(voice.Ready, 10000));
                int n = voice.Pull(got, 480);
                after = Peak(got, n);
            }

            output.WriteLine(
                $"KNOB-PATH read for play {readMs:0.0} ms; tree built {buildMs:0.0} ms; Turn {turnMs:0.00} ms; "
                + $"heard after {buffers} buffers of 480 frames ({buffers * 10} ms of audio); peak {before} -> {after}");
            Assert.True(after <= before / 4, "the turn was not heard within 20 buffers");
            Assert.True(turnMs < 20, $"one knob step takes {turnMs} ms on the UI thread");
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream o in opened) o.Dispose();
        }
    }
}

/// <summary>The first drag of a block that is not live makes the tree again at once, not after the pause meant for typed edits.</summary>
public sealed class FuseDragRelistenTests
{
    [Fact]
    public void The_drag_path_schedules_the_tree_after_30_ms_and_an_edit_after_400_ms() => WpfThread.Run(() =>
    {
        FuseChainHost host = new(() => null, () => { });
        host.RelistenForDragForTest("lead");
        Assert.Equal(TimeSpan.FromMilliseconds(30), host.LastRelistenWait);
        host.RelistenForEditForTest();
        Assert.Equal(TimeSpan.FromMilliseconds(400), host.LastRelistenWait);
    });
}
