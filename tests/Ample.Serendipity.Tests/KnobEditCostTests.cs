using System.Globalization;
using System.IO;
using System.Text;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A knob that is turned again finds the model of its last write, so no write parses the song on the UI thread (400 blocks: 60 to 100 ms a time). The parses are
/// counted, not timed: a busy machine makes a write slower, not more expensive (issue 3230).
/// </summary>
public sealed class KnobEditCostTests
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
    public async Task Turning_again_does_not_parse_on_the_UI_thread(int blocks)
    {
        string project = Directory.CreateTempSubdirectory("ample-knob-cost-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "song.amplet"), Song(blocks));
                WpfThread.PumpUntilChecked(doc, 120_000);
                int ui = Environment.CurrentManagedThreadId, here = 0, elsewhere = 0;
                session.BeforeParse = () =>
                {
                    if (Environment.CurrentManagedThreadId == ui) here++;
                    else Interlocked.Increment(ref elsewhere);
                };
                for (int step = 1; step <= 10; step++)
                {
                    long before = doc.Revision;
                    doc.SetParameter("t0", "depth", step * 5 + "%");   // ten writes, a moment apart: what a knob does
                    Assert.True(doc.Revision > before, "the write changed nothing");
                    // the check of a write starts at once, not after the pause meant for typing (400 ms and more): so the next turn finds its model
                    Assert.True(doc.CheckDelay <= TimeSpan.FromMilliseconds(50), $"the check of a write waits {doc.CheckDelay.TotalMilliseconds} ms");
                    WpfThread.PumpUntilChecked(doc, 120_000);
                }

                // an undo and a redo are shown as fast as the edit
                foreach (Action step in new Action[] { doc.Undo, doc.Redo })
                {
                    long before = doc.Revision;
                    step();
                    Assert.True(doc.Revision > before, "the step changed nothing");
                    Assert.True(doc.CheckDelay <= TimeSpan.FromMilliseconds(50), $"the check of an undo waits {doc.CheckDelay.TotalMilliseconds} ms");
                    WpfThread.PumpUntilChecked(doc, 120_000);
                }

                session.BeforeParse = null;
                Assert.True(here == 0, $"{here} parses on the UI thread in ten writes");
                Assert.True(elsewhere >= 10, $"only {elsewhere} parses off the UI thread: the writes were not checked");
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
