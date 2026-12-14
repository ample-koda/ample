using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A <see cref="SongDocument.TextChanged"/> subscriber that throws during an edit of the Studio or an undo (the App goes on after a dispatcher exception) does
/// not stop undo and Redux for that song (D5, issue 2524): before, the flag that tells the Studio's own writes from typing stayed up, and typing was no undo
/// step and reached Redux no more until the song was opened again.
/// </summary>
public sealed class EditAfterThrowingSubscriberTests
{
    private const string Song = "composition \"t\" { ample 2  tempo 100  master-seed 5 }\n\n"
        + "midi-clip c at 1 for 2 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "synth a {\n  from c.notes -> notes\n}\n\n"
        + "mixer mix {\n  from a.audio -> audio1\n}\n\n"
        + "master master {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public async Task Typing_after_an_edit_and_an_undo_whose_subscriber_threw_is_still_an_undo_step_and_a_Redux_step()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-edit-throws-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        session.Redux.Level = ReduxLevel.Everything;   // this session's own setting: every typing group is a step
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "throws.amplet"), Song);
            void Checked() => WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
            long Steps() => session.Redux.Written + session.Redux.Pending;
            Checked();
            bool throwOnce = false;
            doc.TextChanged += () =>
            {
                if (!throwOnce) return;
                throwOnce = false;
                throw new InvalidOperationException("a subscriber of TextChanged failed");
            };

            // a graphical edit whose subscriber throws: the text is in, the throw reaches the caller (as the dispatcher's handler)
            throwOnce = true;
            Assert.Throws<InvalidOperationException>(() => doc.SetParameter("mix", "pan", "10"));
            string edited = doc.Text;
            Assert.Contains("  pan 10\n", edited, StringComparison.Ordinal);
            Checked();

            Type(doc, edited, Steps);
            doc.Undo();
            Assert.Equal(edited, doc.Text);   // the typing was an undo step of its own

            // an undo whose subscriber throws
            Checked();
            throwOnce = true;
            Assert.Throws<InvalidOperationException>(doc.Undo);
            Assert.Equal(Song, doc.Text);
            Checked();
            Type(doc, Song, Steps);
            doc.Undo();
            Assert.Equal(Song, doc.Text);   // the typing after the throwing undo was an undo step too
        });
    }

    // types a comment line at the end (as the keyboard does: no edit of the Studio around it) and checks it is one Redux step
    private static void Type(SongDocument doc, string from, Func<long> steps)
    {
        doc.FlushRedux();
        long before = steps();
        string typed = from + "# typed\n";
        doc.SourceEditor.ReplaceChanged(typed);
        Assert.Equal(typed, doc.Text);
        doc.FlushRedux();
        Assert.Equal(before + 1, steps());
        WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
    }
}
