using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>A link made or removed on the board is on the board as soon as the song is checked, without a change of view.</summary>
public sealed class BoardLinkShownTests
{
    private const string Song =
        "composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:0:1:60:96\n}\n\n"
        + "piano p at 1 for 2 {\n  from c.notes -> notes\n}\n\n"
        + "piano q at 1 for 2 {\n}\n";

    private static async Task Run(Action<SongDocument> body)
    {
        string project = Directory.CreateTempSubdirectory("ample-link-shown-").FullName;
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "song.amplet"), Song);
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 120_000);
                body(doc);
            });
            Assert.True(session.FlushRedux(TimeSpan.FromSeconds(60)), "the last steps were not written");   // closing does not wait for them: the folder would go while its journal is open
        }
        finally
        {
            Directory.Delete(project, recursive: true);
        }
    }

    [Fact]
    public Task A_new_link_is_on_the_board_after_the_check() => Run(doc =>
    {
        GraphLink link = new("c", "notes", "q", "notes");
        Assert.DoesNotContain(link, doc.ShownBoard!.Links);
        doc.AddShownLink(link);
        Assert.Contains(link, doc.ShownBoard!.Links);   // at once, before any check
        WpfThread.PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
        Assert.Contains(link, doc.ShownBoard!.Links);
        doc.RemoveShownLink(link);
        Assert.DoesNotContain(link, doc.ShownBoard!.Links);   // at once too
        WpfThread.PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
        Assert.DoesNotContain(link, doc.ShownBoard!.Links);
    });
}
