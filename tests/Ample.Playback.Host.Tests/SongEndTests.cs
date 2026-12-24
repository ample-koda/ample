namespace Ample.Playback.Host.Tests;

/// <summary>
/// A song that plays to its end says so: VLC kept "playing" at the last second of a 30 s song for good, because the host never
/// reported the end (2026-12-21, measured in VLC 3.0.24 with plan/vlc test song t30).
/// </summary>
public class SongEndTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    private const string Song = """
        composition "End" { ample 3  tempo 240  master-seed 7 }

        midi-clip phrase {
          chords Am F
          bars 2
        }

        synth pad {
          wave saw
          gain -12 dB
          from phrase.notes -> notes
        }

        master master {
          from pad.audio -> audio
        }
        """;

    [Theory]
    [InlineData(PlaybackMode.Exact)]
    [InlineData(PlaybackMode.Quick)]
    public async Task A_song_played_to_the_end_reports_the_end(PlaybackMode mode)
    {
        string song = Path.Combine(work, "end.amplet");
        File.WriteAllText(song, Song);
        using PlaybackSession session = await PlaybackSession.OpenAsync(
            new PlaybackOpenRequest(song, mode) { TempRoot = Path.Combine(work, "stage") }, null, CancellationToken.None);
        session.Start();
        float[] buffer = new float[4096 * 2];
        long frames = 0;
        ReadResult last;
        DateTime deadline = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound; the song lasts 2 s
        do
        {
            last = session.Read(buffer);
            if (last.State == ReadState.Data) frames += last.Frames;
            else Thread.Yield();
        }
        while (last.State != ReadState.Ended && DateTime.UtcNow < deadline);

        Assert.True(last.State == ReadState.Ended, $"{last.State} after {frames} of {session.Info.Frames} frames");
        Assert.Equal(88200, frames);   // ample build of this song: 2 bars at 240 bpm, 88,200 frames; the last piece is shorter than a chunk
    }

    // the renderer of exact runs ahead of the play head: it reached the end of the song before the session knew where the build cuts the tail, and kept 72,742 quiet
    // frames behind the cut in more than half of the opens (2026-12-23)
    [Fact]
    public async Task A_song_with_a_tail_ends_at_the_same_frame_in_every_open()
    {
        string song = Path.Combine(work, "tail.amplet");
        File.WriteAllText(song, """
            composition "Tail" { ample 2  tempo 120  master-seed 7 }

            midi-clip phrase at 1 for 10 {
              chords Am F C G Am F C G Am F
            }

            piano keys at 1 for 10 {
              from phrase.notes -> notes
            }

            mixer mix {
              from keys.audio -> audio1
            }

            delay echo {
              time 300 ms
              feedback 40 %
              from mix.audio -> audio
            }

            master master {
              from echo.audio -> audio
            }
            """);
        List<long> ends = [];
        for (int open = 0; open < 6; open++)
        {
            using PlaybackSession session = await PlaybackSession.OpenAsync(
                new PlaybackOpenRequest(song, PlaybackMode.Exact) { TempRoot = Path.Combine(work, "stage" + open) }, null, CancellationToken.None);
            session.Start();
            float[] buffer = new float[4096 * 2];
            long frames = 0;
            ReadResult last;
            DateTime deadline = DateTime.UtcNow.AddSeconds(120);   // test-pattern-ok: liveness bound; the song lasts 20 s and is read as fast as it is made
            do
            {
                last = session.Read(buffer);
                if (last.State == ReadState.Data) frames += last.Frames;
                else Thread.Yield();
            }
            while (last.State != ReadState.Ended && DateTime.UtcNow < deadline);

            Assert.True(last.State == ReadState.Ended, $"{last.State} after {frames} frames");
            ends.Add(frames);
        }

        Assert.All(ends, frames => Assert.Equal(BuiltFrames, frames));
    }

    // ample build of the song above
    private const long BuiltFrames = 961_475;
}
