using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>A knob that is turned again before the check of its last write has run must not parse the song on the UI thread.</summary>
[Collection(MeasuredAlone.Name)]   // a time budget: measured alone, not next to other classes
public sealed class KnobEditCostTests(ITestOutputHelper output)
{
    private static string Song(int blocks)
    {
        StringBuilder s = new("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n");
        for (int i = 0; i < blocks; i++) s.Append(CultureInfo.InvariantCulture, $"tremolo t{i} {{\n  rate 6\n  depth 70\n}}\n\n");
        return s.ToString();
    }

    [Theory]
    [InlineData(20)]
    [InlineData(400)]
    public async Task Turning_again_before_the_check_does_not_parse_on_the_UI_thread(int blocks)
    {
        string project = Directory.CreateTempSubdirectory("ample-knob-cost-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "song.amplet"), Song(blocks));
                WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 120_000);
                List<double> ms = [];
                for (int step = 1; step <= 10; step++)
                {
                    Stopwatch w = Stopwatch.StartNew();
                    doc.SetParameter("t0", "depth", step * 5 + "%");   // ten writes, a moment apart: what a knob does
                    ms.Add(w.Elapsed.TotalMilliseconds);
                    WpfThread.PumpUntil(() => true, 300, 5_000);   // a knob is turned again after a moment, not in the same millisecond
                }

                output.WriteLine($"{blocks} blocks, UI thread per write (ms): " + string.Join(" ", ms.Select(m => m.ToString("0", CultureInfo.InvariantCulture))));
                Assert.True(ms.Skip(1).Max() < 20, "the writes after the first parse the song on the UI thread: " + string.Join(" ", ms));
            });
        }
        finally
        {
            try
            {
                Directory.Delete(project, recursive: true);
            }
            catch (IOException)
            {
                // the session still holds a log file; the folder is in the temp folder
            }
        }
    }
}
