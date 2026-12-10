using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The song log rows (O2) and the sound check of a built song (O3).</summary>
public sealed class SongLogAndSoundCheckTests
{
    private static LogEvent Event(long seq, EventLevel level, string message, int line = 3, string? code = null, string origin = "song") =>
        new(seq, level, "k" + seq, new SourceSite(origin, line, 2, 4), code, message, null, null, []);

    private static readonly string[] AllLevels = ["error", "warning", "info", "debug", "trace"];

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public void The_same_event_is_one_row_with_a_count_and_a_filter_hides_its_level()
    {
        LogEvent[] events = [Event(1, EventLevel.Info, "hi"), Event(2, EventLevel.Info, "hi"), Event(3, EventLevel.Warning, "careful", line: 7), Event(4, EventLevel.Debug, "d")];
        IReadOnlyList<SongLogRow> rows = SongLogModel.Rows(events, new HashSet<string>(AllLevels));
        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows[0].Count);
        Assert.Equal(7, rows[1].Line);
        Assert.Equal(["warning", "info"], SongLogModel.Rows(events, new HashSet<string> { "warning", "info" }).Select(r => r.Level).OrderByDescending(l => l, StringComparer.Ordinal));
        Assert.Equal(2, SongLogModel.Counts(events)["info"]);
    }

    [Fact]
    public void The_budget_notice_shows_whatever_the_filter_and_a_component_event_has_no_line()
    {
        LogEvent[] events = [Event(1, EventLevel.Info, "left out 40 events", code: SongLogModel.BudgetCode), Event(2, EventLevel.Warning, "in a component", origin: "component:x")];
        IReadOnlyList<SongLogRow> rows = SongLogModel.Rows(events, new HashSet<string>());
        Assert.Single(rows);
        Assert.True(rows[0].Budget);
        SongLogRow component = SongLogModel.Rows(events, new HashSet<string> { "warning" })[1];
        Assert.Equal(0, component.Line);
        Assert.Contains("in x", component.Where, StringComparison.Ordinal);
        Assert.Equal(0, SongLogModel.Counts(events)["info"]);   // the notice is not counted
    }

    [Fact]
    public async Task The_sound_check_of_a_built_song_gives_the_master_levels_and_of_an_unbuilt_one_says_which_blocks_have_no_take()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-soundcheck-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string text = File.ReadAllText(session.FirstSong);
            SoundCheckResult before = await session.SoundCheckAsync(session.FirstSong, text);
            Assert.True(before.Ok, before.Message);
            Assert.True(before.NotBuilt > 0, "nothing is built yet");
            BuildOutcome built = await session.BuildAsync(session.FirstSong, text);
            built.Audio?.Dispose();
            Assert.NotNull(built.Observations);
            SoundCheckResult after = await session.SoundCheckAsync(session.FirstSong, text);
            Assert.True(after.Ok, after.Message);
            Assert.Equal(0, after.NotBuilt);
            Assert.NotNull(after.Master);
            Assert.InRange(after.Master!.PeakDbfs, -120, 0.5);
            Assert.Equal(text, File.ReadAllText(session.FirstSong));   // a check never changes the song
            SoundCheckResult broken = await session.SoundCheckAsync(session.FirstSong, text + "\n@@@ not a song");
            Assert.False(broken.Ok);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
