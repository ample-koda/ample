using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Play in Pulse on a real song as the window does it (the host on the WPF thread, a silent device): the time from Play to the first sound, the longest
/// stall of the UI thread, and what the transport time does before there is sound. Set AMPLE_PULSE_SONG; the song is copied into a temp folder first.
/// </summary>
[Trait("Category", "Benchmark")]
[Collection(SharedChainAlone.Name)]
public sealed class PulseHostColdStartBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [SongFileFact("AMPLE_PULSE_SONG")]
    [Trait("Category", "Benchmark")]
    public async Task Play_in_Pulse_on_a_real_song_from_an_empty_cache()
    {
        string original = Environment.GetEnvironmentVariable("AMPLE_PULSE_SONG")!;
        string folder = Path.Combine(Path.GetTempPath(), "ample-pulsehost-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string copy = Path.Combine(folder, "song.amplet");
            File.Copy(original, copy);
            string text = File.ReadAllText(copy);
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
            string songPath = session.FirstSong;
            await File.WriteAllTextAsync(songPath, text);
            WpfThread.Run(() => Run(session, songPath, text));
        }
        finally
        {
            try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        }
    }

    private void Run(StudioSession session, string songPath, string text)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        FuseChainHost? before = FuseChainHost.Shared;
        StudioAudioOutput.Shared.SilentDevice = true;
        FuseChainHost host = new(() => session, () => { });
        Stopwatch clock = Stopwatch.StartNew();
        List<string> log = [];
        host.Logged += (level, line, _) =>
        {
            lock (log) log.Add($"{clock.ElapsedMilliseconds,6} ms {level}: {line}");
        };
        host.StatusChanged += line =>
        {
            lock (log) log.Add($"{clock.ElapsedMilliseconds,6} ms status: {line}");
        };
        FuseChainHost.Shared = host;
        SongDocument song = new(session, songPath, text);
        try
        {
            clock.Restart();
            DateTime startedUtc = DateTime.UtcNow;
            Assert.True(host.PlayPulse(song));
            double lastTick = 0, longestStall = 0, stallAt = 0, playingAt = -1, soundAt = -1, timeMovedAt = -1, stallSum = 0;
            int stalls100 = 0;
            while (clock.Elapsed.TotalSeconds < 16)
            {
                DispatcherFrame frame = new();
                DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(10) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
                double now = clock.Elapsed.TotalMilliseconds;
                double gap = now - lastTick - 10;
                if (gap > 100) { stalls100++; stallSum += gap; }
                if (gap > longestStall) { longestStall = gap; stallAt = lastTick; }
                lastTick = now;
                if (playingAt < 0 && host.Playing) playingAt = now;
                if (timeMovedAt < 0 && host.PositionSeconds > 0.05) timeMovedAt = now;
                if (soundAt < 0 && StudioAudioOutput.Shared.Peak > 0.0001f) soundAt = now;
            }

            output.WriteLine($"HOST-COLD host.Playing at {playingAt:0} ms, transport time first > 0.05 s at {timeMovedAt:0} ms, first sound at {soundAt:0} ms");
            output.WriteLine($"HOST-COLD UI thread: longest stall {longestStall:0} ms (started at {stallAt:0} ms), {stalls100} stalls over 100 ms, {stallSum:0} ms in them");
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            PulseProject? pp = typeof(FuseChainHost).GetField("pulseProject", hidden)!.GetValue(host) as PulseProject;
            double passMs = ((pp?.PassEnded ?? startedUtc) - startedUtc).TotalMilliseconds;
            output.WriteLine($"HOST-COLD pass ended at {passMs:0} ms, take jobs queued {pp?.JobsQueued}, waiting {host.PulseWaiting}");
            lock (log) foreach (string l in log.Where(l => !l.Contains("has no take yet", StringComparison.Ordinal)).Take(60)) output.WriteLine(l);
            lock (log) output.WriteLine($"HOST-COLD {log.Count} log lines in all");
        }
        finally
        {
            host.Stop();
            FuseChainHost.Shared = before;
            StudioAudioOutput.Shared.SilentDevice = false;
        }
    }
}
