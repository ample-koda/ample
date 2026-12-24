using Ample.Audio.IO;
using Ample.Storage.Takes;

namespace Ample.Playback.Host.Tests;

/// <summary>
/// A block that plays from its take in exact (a macro voice here, Plaits and STK in Transcendence: about 5 s of every open, 2026-12-21) is built once: after the first
/// sound its take goes to the host's cache, and the next open of the song finds it there. The kept takes clean themselves up past their cap, oldest first.
/// </summary>
public class HostTakesTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    // a lone song (no project around it): its plans must be the same at every open, or a kept take is never found
    private const string Song = """
        composition "Kept" { ample 3  tempo 240  master-seed 7 }

        midi-clip phrase {
          chords Am F
          bars 2
        }

        macro string {
          engine string
          gain -8 dB
          from phrase.notes -> notes
        }

        master master {
          from string.audio -> audio
        }
        """;

    private async Task<List<string>> OpenAsync(string song, string cache)
    {
        List<string> log = [];
        TaskCompletionSource kept = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void Told(string line)
        {
            lock (log) log.Add(line);
            if (line.StartsWith("kept takes:", StringComparison.Ordinal)) kept.TrySetResult();
        }

        PlaybackOpenRequest request = new(song, PlaybackMode.Exact) { TempRoot = Path.Combine(work, "stage"), CacheFolder = cache, CacheBytes = 64L << 20 };
        using PlaybackSession session = await PlaybackSession.OpenAsync(request, Told, CancellationToken.None);
        session.Start();
        float[] buffer = new float[2048 * 2];
        DateTime limit = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound for a cold start
        while (DateTime.UtcNow < limit && session.Read(buffer).State != ReadState.Data) Thread.Yield();
        // the copy runs after the first sound and always says what it did
        await kept.Task.WaitAsync(TimeSpan.FromSeconds(120));   // test-pattern-ok: liveness bound, not a speed claim
        return log;
    }

    private static List<string> Lines(List<string> log, string part)
    {
        lock (log) return [.. log.Where(l => l.Contains(part, StringComparison.Ordinal))];
    }

    [Fact]
    public async Task The_second_open_of_a_lone_song_finds_its_takes_made()
    {
        string song = Path.Combine(work, "kept.amplet");
        File.WriteAllText(song, Song);
        string cache = Path.Combine(work, "cache");
        List<string> first = await OpenAsync(song, cache);
        Assert.Contains(first, l => l.Contains("string plays from its take", StringComparison.Ordinal));
        Assert.Contains(first, l => l.StartsWith("Pulse: 0 of ", StringComparison.Ordinal));   // the first open renders every take
        Assert.Contains(first, l => l.StartsWith("kept takes: ", StringComparison.Ordinal) && !l.StartsWith("kept takes: 0 copied", StringComparison.Ordinal));

        List<string> second = await OpenAsync(song, cache);
        string found = Assert.Single(Lines(second, "found made"));
        string[] words = found.Split(' ');   // "Pulse: <cached> of <all> takes found made"
        Assert.Equal(words[3], words[1]);   // every take of the second open came from the cache
    }

    [Fact]
    public async Task An_open_that_is_stopped_keeps_the_takes_it_finished_for_the_next_try()
    {
        string song = Path.Combine(work, "kept.amplet");
        File.WriteAllText(song, Song);
        string cache = Path.Combine(work, "cache");
        List<string> stopped = [];
        using CancellationTokenSource player = new();
        PlaybackOpenRequest request = new(song, PlaybackMode.Exact) { TempRoot = Path.Combine(work, "stage"), CacheFolder = cache, CacheBytes = 64L << 20 };
        void Told(string line)
        {
            lock (stopped) stopped.Add(line);
            if (line.Contains("takes found made", StringComparison.Ordinal)) player.Cancel();   // the takes are rendered, the song is not open yet
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PlaybackSession.OpenAsync(request, Told, player.Token));
        Assert.Contains(stopped, l => l.StartsWith("kept takes: ", StringComparison.Ordinal) && !l.StartsWith("kept takes: 0 copied", StringComparison.Ordinal));

        string found = Assert.Single(Lines(await OpenAsync(song, cache), "found made"));
        string[] words = found.Split(' ');
        Assert.Equal(words[3], words[1]);
    }

    [Fact]
    public async Task Past_its_cap_the_oldest_takes_go_with_their_files()
    {
        string song = Path.Combine(work, "kept.amplet");
        File.WriteAllText(song, Song);
        string cache = Path.Combine(work, "cache");
        _ = await OpenAsync(song, cache);
        {
            Takebank kept = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), HostTakes.Folder(cache));
            List<TakeRecord> before = [.. kept.ListTakes().Where(t => !t.Tombstoned)];
            Assert.True(before.Count >= 2, $"{before.Count} takes kept");
            TakeRecord newest = before.OrderByDescending(t => t.Created).ThenBy(t => t.TakeId, StringComparer.Ordinal).First();
            long newestSize = newest.Data.Select(d => d.DataId).Distinct(StringComparer.Ordinal).Sum(kept.SizeOfData);
            int dropped = HostTakes.Trim(kept, newestSize);
            Assert.Equal(before.Count - 1, dropped);
            TakeRecord left = Assert.Single(kept.ListTakes(), t => !t.Tombstoned);
            Assert.Equal(newest.TakeId, left.TakeId);
            HashSet<string> named = [.. left.Data.Select(d => d.DataId)];
            foreach (TakeRecord gone in before.Where(t => t.TakeId != newest.TakeId))
            {
                Assert.All(gone.Data.Where(d => !named.Contains(d.DataId)), d => Assert.False(kept.DataExists(d.DataId), d.DataId));
            }
        }

        // a dropped take that is copied again is taken back: its id is the same, so it would stay dropped and never be found
        List<string> again = await OpenAsync(song, cache);
        Assert.Contains(again, l => l.StartsWith("kept takes: ", StringComparison.Ordinal));
        Takebank after = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), HostTakes.Folder(cache));
        Assert.True(after.ListTakes().Count(t => !t.Tombstoned) >= 2);
    }
}
