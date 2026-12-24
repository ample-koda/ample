using System.IO;
using Ample.Audio.IO;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Studio writes the takes of a build plain and packs them afterwards (owner, 2026-12-19, plan D): the automatic clean-up after a build packs them,
/// a take that is open for playback stays plain on Windows and is packed by a later run, and the sound does not change.
/// </summary>
public sealed class StudioPacksTakesTests
{
    private const string Song = """
        composition "pack" { ample 3  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        master out {
          from lead.audio -> audio
        }
        """;

    private static byte[] Read(Takebank bank, string dataId)
    {
        using Stream s = bank.OpenData(dataId);
        using MemoryStream copy = new();
        s.CopyTo(copy);
        return copy.ToArray();
    }

    [Fact]
    public async Task A_build_leaves_its_takes_plain_and_the_run_after_it_packs_them_also_one_that_was_playing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-pack-" + Guid.NewGuid().ToString("N"));
        StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
        try
        {
            BuildOutcome outcome = await session.BuildAsync(session.FirstSong, Song);
            Assert.True(outcome.Audio is not null, outcome.Message);
            Takebank bank = Takebank.Open(new PhysicalFileSystem(), new SystemClock(), session.ProjectRoot);
            string master = bank.GetTake(outcome.MasterTakeId!).Data[0].DataId;
            Assert.True(bank.IsPlainWav(master));   // before: packed during the build
            byte[] before = Read(bank, master);

            await session.KeepUnderLimitAsync(CancellationToken.None);   // the master is still open for playback
            if (OperatingSystem.IsWindows()) Assert.True(bank.IsPlainWav(master));
            await outcome.Audio!.DisposeAsync();

            await session.KeepUnderLimitAsync(CancellationToken.None);   // tried again: nothing holds it now
            Assert.False(bank.IsPlainWav(master));
            Assert.Equal(before, Read(bank, master));
        }
        finally
        {
            session.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
