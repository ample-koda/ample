using System.IO;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>Work that gives the UI thread back for input and frames gets its turn again, also when these take every moment there is.</summary>
public sealed class UiTurnTests
{
    private const string Song = "composition \"turn\" { ample 3  tempo 120  master-seed 1 }\n\ntremolo t {\n  rate 4\n}\n";

    // work at the priority of input that is always there: nothing of a lower priority gets a turn
    private static Flood Busy()
    {
        Flood flood = new(Dispatcher.CurrentDispatcher);
        flood.Next();
        return flood;
    }

    [Fact]
    public void A_wait_for_a_quiet_moment_ends_when_there_is_none() => WpfThread.Run(() =>
    {
        using IDisposable busy = Busy();
        bool quiet = false;
        _ = Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => quiet = true);
        Task turn = Start();
        WpfThread.PumpUntil(() => turn.IsCompleted, 0, 20_000);
        Assert.False(quiet, "there was a quiet moment: the test proves nothing");
        busy.Dispose();
        WpfThread.PumpUntil(() => quiet, 0, 20_000);
    });

    [Fact]
    public async Task A_song_is_checked_to_the_end_while_the_screen_takes_all_the_time()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-turn-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SongDocument doc = new(session, Path.Combine(project, "turn.amplet"), Song);
            WpfThread.PumpUntilChecked(doc);
            using IDisposable busy = Busy();
            doc.SetParameter("t", "rate", "5");
            WpfThread.PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking && doc.ViewsAreCurrent, 0, 30_000, "the check of the change");
        });
    }

    // on the thread with a dispatcher context, as an event of the Studio has it
    private static Task Start()
    {
        Task? turn = null;
        Dispatcher.CurrentDispatcher.Invoke(() => turn = UiTurn.NextAsync(Dispatcher.CurrentDispatcher), DispatcherPriority.Send);
        return turn!;
    }

    private sealed class Flood(Dispatcher ui) : IDisposable
    {
        private bool over;

        public void Next()
        {
            if (over) return;
            _ = ui.BeginInvoke(DispatcherPriority.Input, Next);
        }

        public void Dispose() => over = true;
    }
}
