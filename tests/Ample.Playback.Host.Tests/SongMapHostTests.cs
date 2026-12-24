using Ample.Language;

namespace Ample.Playback.Host.Tests;

/// <summary>A song whose tempo and meter change, in a player such as VLC: its length, and a seek (plan/tracker, T-28).</summary>
public sealed class SongMapHostTests : IDisposable
{
    // two bars of 4/4 at 240, then bars of 3/4 at 120; the only note is on the first beat of bar 3
    private const string Song = """
        composition "Map" { ample 4  tempo 240  tempo 120 at 3  meter 3/4 at 3  master-seed 7 }

        midi-clip line at 1 for 4 {
          notes "3:0:2:60:120"
        }

        synth lead at 1 for 4 {
          from line.notes -> notes
        }

        master out {
          from lead.audio -> audio
        }
        """;

    private readonly string work = Fakes.TempFolder();

    public void Dispose() => Fakes.Delete(work);

    [Fact]
    [Trait("Tracker", "T-28")]
    public async Task The_length_and_a_seek_follow_the_clock_of_the_song()
    {
        string song = Path.Combine(work, "map.amplet");
        await File.WriteAllTextAsync(song, Song);
        AmpleDocument doc = Parser.Parse(Song, SongFacts.Spec(null));
        SongClock clock = SongClock.Of(doc.Project, SongFacts.Rate);
        long bars = clock.Frames(1, 4), third = clock.BarStart(3);
        Assert.Equal(2 * SongFacts.Rate, third);   // eight beats at 240
        SongFacts facts = SongFacts.Of(doc, "map");
        Assert.Equal(bars, facts.Frames);
        Assert.Contains("120-240 BPM", facts.Meta.Single(m => m.Key == "description").Value, StringComparison.Ordinal);

        PlaybackOpenRequest request = new(song, PlaybackMode.Exact)
        {
            TempRoot = Path.Combine(work, "stage"),
            CacheFolder = Path.Combine(work, "cache"),
            CacheBytes = 64L << 20,
        };
        using PlaybackSession session = await PlaybackSession.OpenAsync(request, _ => { }, CancellationToken.None);
        Assert.True(session.Info.Frames >= bars, $"{session.Info.Frames} frames, the bars alone take {bars}");   // a tail may ring on after the last bar
        const int Before = 2000;
        session.Seek(third - Before);
        session.Start();
        List<float> heard = [];
        float[] buffer = new float[1024];
        DateTime limit = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound for a cold start
        while (heard.Count < 8000 && DateTime.UtcNow < limit)
        {
            ReadResult read = session.Read(buffer);
            for (int i = 0; i < read.Frames; i++) heard.Add(Math.Max(Math.Abs(buffer[i * 2]), Math.Abs(buffer[(i * 2) + 1])));
            if (read.Frames == 0) Thread.Yield();
        }

        Assert.True(heard.Count >= 8000, "no sound came after the seek");
        int first = heard.FindIndex(v => v > 1e-3f);
        Assert.InRange(first, Before - 64, Before + 2000);   // the note of bar 3 starts there, after silence
    }
}
