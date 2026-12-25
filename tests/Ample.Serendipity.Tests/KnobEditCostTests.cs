using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A knob that is turned again must not parse the song on the UI thread: the check of its last write starts at once, without the pause of 400 ms that is meant for typing, and the
/// next write uses the model of that check.
/// </summary>
[Collection(MeasuredAlone.Name)]   // a time budget: measured alone, not next to other classes
public sealed class KnobEditCostTests(ITestOutputHelper output)
{
    private static string Song(int blocks)
    {
        StringBuilder s = new("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n");
        for (int i = 0; i < blocks; i++) s.Append(CultureInfo.InvariantCulture, $"tremolo t{i} {{\n  rate 6\n  depth 70\n}}\n\n");
        return s.ToString();
    }

    private static double Middle(IEnumerable<double> ms) => ms.Order().ElementAt(5);

    [Theory]
    [InlineData(20)]
    [InlineData(400)]
    public async Task Turning_again_does_not_parse_on_the_UI_thread_and_the_check_does_not_wait_as_for_typing(int blocks)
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
                    doc.SetParameter("t0", "depth", step * 5 + "%");
                    ms.Add(w.Elapsed.TotalMilliseconds);
                    Assert.True(doc.CheckDelay < TimeSpan.FromMilliseconds(100), $"the check of a write waits {doc.CheckDelay.TotalMilliseconds} ms, as for typing");
                    // for the check itself, not for a time: on a busy machine it takes longer, and a write before its end does parse
                    WpfThread.PumpUntilChecked(doc);
                }

                string all = $"{blocks} blocks, UI thread per write (ms): " + string.Join(" ", ms.Select(m => m.ToString("0.0", CultureInfo.InvariantCulture)));
                output.WriteLine(all);
                // the middle one of ten: a parse would be in every write, a busy machine is in some
                Assert.True(Middle(ms) < 10, "the writes parse the song on the UI thread: " + all);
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
