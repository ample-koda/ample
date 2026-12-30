using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The time of the start, read from the Studio's own start trace (AMPLE_STUDIO_TRACE_STARTUP, StartupTrace.cs): the board of the starter song is drawn and the UI
/// thread is idle well within a limit, and no single step holds the UI thread for seconds. The limits are far above what was measured (a Debug build on the
/// development PC settled in about 3 s with its longest step near 0.3 s), so a slow test machine does not fail them; a start that waits on a thread below normal
/// priority (5 to 6 s in one step on a busy CPU) does.
/// </summary>
[StudioCloses]
public sealed partial class StartupTimeUiTests
{
    // milliseconds since the process started; about five times the measured Debug start
    private const double SettledLimitMs = 20000;

    // the longest operation of the UI thread during the start; ten times the measured one
    private const double LongestStepLimitMs = 3000;

    [UiFact]
    public void The_start_settles_in_time_and_no_step_holds_the_UI_thread_for_seconds()
    {
        string trace = Path.Combine(Path.GetTempPath(), "ample-start-trace-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            using StudioApp studio = StudioApp.Start(environment: new Dictionary<string, string> { ["AMPLE_STUDIO_TRACE_STARTUP"] = trace });
            studio.WaitForTab("song.amplet");
            bool written = FlaUI.Core.Tools.Retry.WhileFalse(() => File.Exists(trace), TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(200)).Result;
            UiAssert.True(written, "the start trace was not written");
            string[] lines = File.ReadAllLines(trace);
            string all = string.Join(Environment.NewLine, lines);
            double board = MarkAt(lines, "board drawn") ?? throw new Xunit.Sdk.XunitException("no board drawn mark:" + Environment.NewLine + all);
            double settled = MarkAt(lines, "settled (idle after the board)") ?? throw new Xunit.Sdk.XunitException("the start did not settle:" + Environment.NewLine + all);
            Assert.True(settled < SettledLimitMs, $"the start settled after {settled:0} ms (limit {SettledLimitMs:0}):{Environment.NewLine}{all}");
            Match longest = LongestStep().Match(all);
            Assert.True(longest.Success, "no end line:" + Environment.NewLine + all);
            double step = double.Parse(longest.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(step < LongestStepLimitMs, $"one step held the UI thread {step:0} ms (limit {LongestStepLimitMs:0}):{Environment.NewLine}{all}");
            // the jump warm-up waits for the start: it begins after the board is drawn, or after the trace was written
            if (MarkAt(lines, "Fuse warm-up started") is { } warm) Assert.True(warm >= board, $"the warm-up started at {warm:0} ms, before the board ({board:0} ms)");
            // the plugin folders are read once, off the UI thread; the read may end after the file was written, its line is then added at the end
            string[] Approvals() => [.. File.ReadAllLines(trace).Where(l => l.Contains("phase", StringComparison.Ordinal) && l.Contains("plugin approvals", StringComparison.Ordinal))];
            string[] approvals = [];
            FlaUI.Core.Tools.Retry.WhileFalse(() => (approvals = Approvals()).Length > 0, TimeSpan.FromSeconds(30), TimeSpan.FromMilliseconds(200));
            Assert.True(approvals.Length == 1, $"expected one plugin approvals phase, found {approvals.Length}:{Environment.NewLine}{StudioApp.TextOf(trace)}");
            Assert.EndsWith("bg)", approvals[0]);
        }
        finally
        {
            File.Delete(trace);
        }
    }

    private static double? MarkAt(string[] lines, string name)
    {
        string tail = "  mark  " + name + "  ";
        string? line = lines.FirstOrDefault(l => l.Contains(tail, StringComparison.Ordinal));
        return line is null ? null : double.Parse(line[..line.IndexOf(" ms", StringComparison.Ordinal)].Trim(), CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"longest (\d+) ms")]
    private static partial Regex LongestStep();
}
