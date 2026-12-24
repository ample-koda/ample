using System.Reflection;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What is played along with the song while the list of its rows is not there yet: it waits, and lands on the row that was heard. The test holds the lock of the list, so nothing
/// depends on how fast a machine is. The twin of web/lib/test/tracker-record-row.test.mjs.
/// </summary>
[Collection("Tracker editor (shared settings)")]
public sealed class TrackerRowsHeldTests
{
    [Theory, Trait("Tracker", "S-UI-22")]
    [InlineData(false, "z")]
    [InlineData(true, "z")]
    [InlineData(true, "midi")]
    [InlineData(false, "chord")]
    [InlineData(true, "chord")]
    public void What_is_played_along_lands_on_the_row_that_is_heard(bool held, string how) => Held(held, $"v{(held ? 10 : 20) + how.Length}", (rig, list) =>
    {
        rig.View.Controller.Set(g => g with { Channel = how == "chord" ? 1 : 4, Column = TrackerColumn.Note });
        string before = rig.Text;
        int heard = Heard(rig);
        rig.OneStep(() =>
        {
            Strike(rig, how);
            if (held)
            {
                rig.Idle();
                Assert.Equal(before, rig.Text);   // nothing at the cursor, and nothing on a row that is a guess
                Assert.Equal(12, rig.View.Controller.Grid.Row);   // there is no row to follow yet
                list.LetGo();
            }

            WpfThread.PumpUntil(() => rig.Text != before, leastMs: 0);
        });
        int channel = rig.View.Controller.Grid.Channel;
        int row = Enumerable.Range(0, 12).Single(r => !rig.Cell(r, channel).IsEmpty);
        Assert.InRange(row, heard, heard + 1);
        if (how == "chord") Assert.Equal("C-5 E-5 G-5", string.Join(' ', Enumerable.Range(1, 3).Select(c => CellCodec.NoteName(rig.Cell(row, c).Note))));
        Assert.True(rig.Cell(12, 4).IsEmpty);

        // Follow puts the cursor on the row that sounds as soon as that row is shown; the note that was written does not take it anywhere else
        WpfThread.PumpUntil(() => rig.View.Grid.Playing is { } sounds && rig.View.Controller.Grid.Row == sounds.Row, leastMs: 0);
        Assert.NotEqual(12, rig.View.Controller.Grid.Row);
    });

    [Fact, Trait("Tracker", "S-UI-22")]
    public void The_end_of_a_note_waits_with_the_note()
    {
        bool was = TrackerEditorSettings.Shared.RecordOff;
        TrackerEditorSettings.Shared.RecordOff = true;
        try
        {
            Held(true, "v31", (rig, list) =>
            {
                Strike(rig, "down");
                _ = rig.Output.Listen(0.3);
                rig.View.PlayedMidi(new LiveMidiMessage("Keys", LiveMidiKind.NoteOff, 1, 60, 0, 0));
                rig.Idle();
                Assert.DoesNotContain(Enumerable.Range(0, 16), r => !rig.Cell(r, 4).IsEmpty);
                list.LetGo();
                int[] Rows() => [.. Enumerable.Range(0, 16).Where(r => !rig.Cell(r, 4).IsEmpty)];
                WpfThread.PumpUntil(() => Rows().Length == 2, leastMs: 0);
                Assert.Equal(TrackerNote.Off, rig.Cell(Rows()[1], 4).Note);
            });
        }
        finally
        {
            TrackerEditorSettings.Shared.RecordOff = was;
        }
    }

    [Fact, Trait("Tracker", "S-UI-22")]
    public void A_change_of_the_text_does_not_end_the_walk_of_what_still_sounds() => Held(true, "v32", (rig, list) =>
    {
        rig.Do(new TrackerEditCommand.SetCell(0, 14, 2, "E-5", "01", "v33"));   // the music goes over to another one while the list is held
        list.LetGo();
        WpfThread.PumpUntil(() => list.Rows.IsKnown, leastMs: 0);
        Assert.NotEmpty(list.Rows.Rows);
    });

    [Fact, Trait("Tracker", "S-UI-22")]
    public void When_the_music_stops_or_the_row_is_gone_it_is_said_and_nothing_is_written()
    {
        Held(true, "v34", (rig, list) =>
        {
            string before = rig.Text;
            Strike(rig, "z");
            rig.View.Stop();
            Assert.Contains("The note was not written: the music stopped", rig.View.StatusText, StringComparison.Ordinal);
            list.LetGo();
            rig.Idle();
            Assert.Equal(before, rig.Text);
        });
        Held(true, "v35", (rig, list) =>
        {
            _ = rig.Output.Listen(0.3);
            Assert.True(Heard(rig) >= 2);
            Strike(rig, "z");
            rig.Do(new TrackerEditCommand.PatternResize(0, 2));
            string before = rig.Text;
            list.LetGo();
            WpfThread.PumpUntil(() => rig.View.StatusText.Contains("the row that sounded is not in the music any more", StringComparison.Ordinal), leastMs: 0);
            Assert.Equal(before, rig.Text);
        });
    }

    private static int Heard(TrackerStudioRig rig) => (int)(rig.View.Sound!.Heard / TrackerSongs.Row);

    private static void Strike(TrackerStudioRig rig, string how)
    {
        if (how == "z")
        {
            rig.Press("z");
            return;
        }

        foreach (int pitch in how == "chord" ? new[] { 60, 64, 67 } : [60]) rig.View.PlayedMidi(new LiveMidiMessage("Keys", LiveMidiKind.NoteOn, 1, pitch, 127, 0));
        rig.View.PlayedChord();
        rig.Idle();
    }

    // The song plays, the cursor stands on row 12 of channel 4, and with held the list of rows cannot be made. mark: a volume that makes a text of its own, because the plan of a text that
    // played before has its rows already.
    private static void Held(bool held, string mark, Action<TrackerStudioRig, HeldList> check) => TrackerStudioRig.File("tiny", rig =>
    {
        rig.Do(new TrackerEditCommand.Clear(new TrackerSelection(0, 0, 1, TrackerColumn.Note, 15, 4, TrackerColumn.Param)));
        rig.Do(new TrackerEditCommand.SetCell(0, 15, 1, "C-5", "01", mark));
        // the list of the view is the one of the plan, so its lock can be taken before the view asks for it
        TrackerController controller = rig.View.Controller;
        TrackerMusic song = new TrackerMusicMaker(rig.Root, 44_100).Song(
            controller.Document!.Load.Loaded!, controller.Host.Node(controller.Document!.Host), controller.Grid.Sequence, null, CancellationToken.None);
        using HeldList list = new(song.When, held);
        try
        {
            rig.At(12, 4);
            controller.Set(g => g with { Follow = true });
            TrackerStudioRig.Wait(rig.View.PlaySongAsync());
            if (!held) WpfThread.PumpUntil(() => song.When.IsKnown, leastMs: 0);
            Assert.Equal(!held, song.When.IsKnown);
            _ = rig.Output.Listen(0.4);
            controller.Set(g => g with { Row = 12, Channel = 4, Column = TrackerColumn.Note });
            check(rig, list);
        }
        finally
        {
            list.LetGo();
            rig.View.Stop();
        }
    });

    /// <summary>Holds the lock of a list of rows on a thread of its own until it is let go.</summary>
    private sealed class HeldList : IDisposable
    {
        private readonly ManualResetEventSlim go = new();
        private readonly Thread? holder;

        internal HeldList(TrackerRowList rows, bool held)
        {
            Rows = rows;
            if (!held) return;
            Lock gate = (Lock)typeof(TrackerRowList).GetField("gate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(rows)!;
            using ManualResetEventSlim taken = new();
            holder = new Thread(() =>
            {
                lock (gate)
                {
                    taken.Set();
                    go.Wait(TimeSpan.FromSeconds(60));
                }
            });
            holder.Start();
            Assert.True(taken.Wait(TimeSpan.FromSeconds(20)));
        }

        internal TrackerRowList Rows { get; }

        internal void LetGo()
        {
            go.Set();
            holder?.Join();
        }

        public void Dispose()
        {
            LetGo();
            go.Dispose();
        }
    }
}
