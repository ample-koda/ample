namespace Ample.Playback.Host.Tests;

/// <summary>
/// The takebank in a player's temporary stage keeps its database connections open between calls (a build of a big song opened one per take: about 0.9 s of
/// Transcendence, 2026-12-21). Closing the song lets them go, so the stage is deleted and nothing of it stays behind.
/// </summary>
public class StageReleaseTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    public void Dispose()
    {
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    private const string Song = """
        composition "Stage" { ample 3  tempo 240  master-seed 7 }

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

    [Fact]
    public async Task Closing_a_song_deletes_its_stage_with_the_takebank_in_it()
    {
        string song = Path.Combine(work, "stage.amplet");
        File.WriteAllText(song, Song);
        string stage = Path.Combine(work, "stage");
        using (PlaybackSession session = await PlaybackSession.OpenAsync(
            new PlaybackOpenRequest(song, PlaybackMode.Quick) { TempRoot = stage }, null, CancellationToken.None))
        {
            Assert.NotEmpty(Directory.GetFiles(stage, "history.db", SearchOption.AllDirectories));   // the notes were built into the takebank of the stage
        }

        Assert.Empty(Directory.Exists(stage) ? Directory.GetFileSystemEntries(stage) : []);
    }
}
