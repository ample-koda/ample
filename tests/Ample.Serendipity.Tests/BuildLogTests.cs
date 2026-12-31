using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The build log and the progress of the status bar (plan/native-studio-build-log.md BL1-BL3).</summary>
public sealed class BuildLogTests
{
    private static readonly DateTimeOffset Noon = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_blocks_of_a_run_come_in_the_order_they_first_reported_with_their_state()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Export", Noon);
        run.Report("kick", "rendering", 0.5);
        run.Report("intro/pad", "queued", 0);
        run.Finish("kick", "rendered");
        run.Report("intro/pad", "rendering", 0.25);
        Assert.Equal(
            [new BuildRun.BlockState("kick", "rendered", 1, true), new BuildRun.BlockState("intro/pad", "rendering", 0.25, false)],
            run.Blocks());
    }

    [Fact]
    public void A_build_gives_a_header_a_line_per_block_the_failure_the_slowest_blocks_and_a_summary()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Build and play", Noon);
        run.Report("sq", "queued", 0);
        run.Report("mix", "queued", 0);
        run.Report("space", "queued", 0);
        run.Finish("sq", "rendered");
        run.Finish("space", "failed");
        BuildReport report = new(
            [
                new BlockResult("sq", "rendered", "t1", null, 2.5) { RenderSeconds = 2.2 },
                new BlockResult("space", "failed", null, "AMP5351: gain is not a number"),
                new BlockResult("mix", "cached", "t3", null, 0.01),
            ],
            null,
            1,
            1)
        { ElapsedSeconds = 2.6 };
        run.End(report);

        IReadOnlyList<BuildLogLine> lines = log.LinesAfter(0);
        Assert.Equal("header", lines[0].Level);
        Assert.StartsWith("Build and play: song.amplet, ", lines[0].Text, StringComparison.Ordinal);
        Assert.Equal(["sq: rendered", "space: failed", "space: AMP5351: gain is not a number", "mix: from the cache"], lines.Skip(1).Take(4).Select(l => l.Text));
        Assert.Equal(["info", "error", "error", "info"], lines.Skip(1).Take(4).Select(l => l.Level));
        Assert.Equal("space", lines[2].Block);
        Assert.Equal("Slowest: sq 2.5 s (render 2.2 s)", lines[5].Text);
        Assert.Equal("Built in 2.6 s: 1 from the cache, 1 rendered, 1 failed.", lines[6].Text);
        Assert.Equal("error", lines[6].Level);
        Assert.True(run.Ended);
        Assert.Null(log.Progress());   // no build runs: the status bar hides its progress
        run.Finish("late", "rendered");   // a report after the end is ignored
        Assert.Equal(7, log.LinesAfter(0).Count);
    }

    // Misses has every block that was not in the cache, also one that was stopped
    [Fact]
    public void A_stopped_build_counts_what_was_cancelled_apart_and_has_no_failure()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Build and play", Noon);
        run.End(new BuildReport(
            [
                new BlockResult("notes", "rendered", "t1", null, 0.01),
                new BlockResult("keys", "cancelled", null, "The build was cancelled before this block completed."),
                new BlockResult("master", "cancelled", null, "Required input 'audio' from 'keys' was cancelled."),
            ],
            null,
            0,
            3)
        { ElapsedSeconds = 2.6 });
        BuildLogLine last = log.LinesAfter(0)[^1];
        Assert.Equal(("warning", "Stopped after 2.6 s: 0 from the cache, 1 rendered, 2 cancelled."), (last.Level, last.Text));
        Assert.DoesNotContain(log.LinesAfter(0), l => l.Level == "error");
    }

    [Fact]
    public void A_block_that_rendered_again_says_why_and_where_its_time_went()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Build", Noon);
        BlockResult block = new("sq", "rendered", "t1", null, 1.5) { LoadSeconds = 0.1, RenderSeconds = 1.3, StoreSeconds = 0.1, Why = "its text changed" };
        run.End(new BuildReport([block], null, 0, 1) { ElapsedSeconds = 1.6 });
        Assert.Contains(log.LinesAfter(0), l => l.Text == "sq: rendered in 1.50 s (load 0.10, render 1.30, store 0.10) because its text changed" && l.Block == "sq");
    }

    [Fact]
    public void The_progress_counts_done_blocks_and_the_fraction_of_the_ones_that_render_and_names_the_furthest()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Build and play", Noon);
        Assert.Equal("Building song.amplet…", log.Progress()!.Text);   // nothing queued yet
        run.Report("a", "queued", 0);
        run.Report("b", "rendering", 0.5);
        run.Report("c", "rendering", 0.25);
        run.Report("d", "queued", 0);
        run.Finish("a", "cached");
        BuildProgress progress = log.Progress()!;
        Assert.Equal((1, 4, "b"), (progress.Done, progress.Total, progress.Current));
        Assert.Equal((1 + 0.5 + 0.25) / 4, progress.Fraction, 6);
        Assert.Equal("Building song.amplet: 1 of 4 blocks, 44 % (b)", progress.Text);
        run.Report("a", "rendering", 0.9);   // a done block stays done
        Assert.Equal(1, log.Progress()!.Done);
        run.Fail("Build stopped.", stopped: true);
        Assert.Null(log.Progress());
        Assert.Equal("warning", log.LinesAfter(0)[^1].Level);
    }

    // a line of the keys opens a run of its own and ends it at once: the bar of the build that goes on disappeared
    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // the build has not said which blocks it makes yet
    public void The_bar_of_a_build_stays_when_a_run_of_one_line_ends(bool blocks)
    {
        BuildLog log = new();
        BuildRun song = log.Begin("song.amplet", "Build and play", Noon);
        if (blocks) song.Report("a", "rendering", 0.5);
        BuildRun line = log.Begin("lead", "Live", Noon);
        line.Note("info", "The effects after lead wait for loud (normalize).", "lead");
        if (blocks) Assert.Equal("song.amplet", log.Progress()!.Title);   // also while the line is written
        line.Close();
        Assert.Equal("song.amplet", log.Progress()!.Title);
        song.Close();
        Assert.Null(log.Progress());
    }

    [Fact]
    public void Of_two_builds_the_one_with_the_most_blocks_is_shown_and_then_the_other()
    {
        BuildLog log = new();
        BuildRun song = log.Begin("song.amplet", "Build and play", Noon), take = log.Begin("kick", "Fuse", Noon);
        song.Report("a", "queued", 0);
        take.Report("kick", "rendering", 0.5);
        Assert.Equal("kick", log.Progress()!.Title);   // as many blocks: the newest
        song.Report("b", "queued", 0);
        Assert.Equal("song.amplet", log.Progress()!.Title);
        song.Fail("Build stopped.", stopped: true);
        Assert.Equal("kick", log.Progress()!.Title);
        take.Close();
        Assert.Null(log.Progress());
    }

    [Fact]
    public void A_run_that_is_only_lines_is_no_progress()
    {
        BuildLog log = new();
        BuildRun fuse = log.Begin("Fuse", "Fuse", Noon, build: false);
        fuse.Note("info", "The song plays.");
        Assert.Null(log.Progress());
        Assert.Equal(2, log.LinesAfter(0).Count);
    }

    [Fact]
    public void The_window_goes_on_reading_the_lines_of_a_build_after_another_run_ended() => WpfThread.Run(() =>
    {
        BuildLog log = new();
        List<string> shown = [];
        BuildLogClock clock = new(() =>
        {
            shown = [.. log.LinesAfter(0).Select(l => l.Text)];
            return log.Progress() is not null;
        });
        BuildRun song = log.Begin("song.amplet", "Build and play", Noon);
        clock.Start();
        BuildRun other = log.Begin("lead", "Live", Noon);
        clock.Start();
        other.Close();
        clock.Read();
        Assert.True(clock.Goes, "the clock stopped while the build runs");
        song.Finish("a", "rendered");
        clock.Read();
        Assert.Contains("a: rendered", shown);
        song.Close();
        clock.Read();
        Assert.False(clock.Goes);
    });

    [Fact]
    public void Warnings_of_the_song_carry_their_line_and_only_new_lines_are_handed_out()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Live build", Noon);
        long seen = log.LinesAfter(0)[^1].Seq;
        long version = log.Version;
        run.Problems([new Diagnostic("AMP2098", Severity.Warning, 7, 3, 7, "gain is rounded", string.Empty, null, null)]);
        BuildLogLine warning = Assert.Single(log.LinesAfter(seen));
        Assert.Equal(("warning", 7, "AMP2098 line 7: gain is rounded"), (warning.Level, warning.Line, warning.Text));
        Assert.True(log.Version > version);
        log.Clear();
        Assert.Equal(0, log.Count);
        run.Fail("Not built: the song has errors.");
        Assert.Single(log.LinesAfter(0));   // a running build goes on writing after a clear
    }

    [Fact]
    public void The_log_keeps_at_most_its_cap_of_lines_and_drops_the_oldest()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("big.amplet", "Build and play", Noon);
        for (int i = 0; i < BuildLog.MaxLines + 10; i++) run.Finish("b" + i, "rendered");
        IReadOnlyList<BuildLogLine> lines = log.LinesAfter(0);
        Assert.Equal(BuildLog.MaxLines, lines.Count);
        Assert.Equal($"b{BuildLog.MaxLines + 9}: rendered", lines[^1].Text);
    }

    [Fact]
    public void Reports_from_many_threads_at_once_lose_nothing()
    {
        BuildLog log = new();
        BuildRun run = log.Begin("song.amplet", "Build and play", Noon);
        Parallel.For(0, 400, i =>
        {
            run.Report("b" + i, "rendering", 0.5);
            run.Finish("b" + i, "rendered");
        });
        Assert.Equal(401, log.LinesAfter(0).Count);
        Assert.Equal((400, 400), (log.Progress()!.Done, log.Progress()!.Total));
    }
}
