using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>Gives the UI thread back for a moment in the middle of long work: input and the frames go first, but not for ever.</summary>
internal static class UiTurn
{
    /// <summary>The longest wait for a quiet moment. After it the work goes on between the frames.</summary>
    internal static readonly TimeSpan Longest = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// A timer for what is written, saved or checked when the hand rests. A timer without a priority has that of <see cref="DispatcherPriority.Background"/>, and a
    /// screen that moves all the time leaves no turn for it: the change is then seen but not in the song. This one has the priority of input.
    /// </summary>
    /// <param name="rest">How long the hand rests first.</param>
    /// <returns>The timer of the calling thread, not started.</returns>
    internal static DispatcherTimer Rest(TimeSpan rest) => new(DispatcherPriority.Input) { Interval = rest };

    /// <summary>
    /// Waits for a quiet moment (<see cref="DispatcherPriority.Background"/>). On a slow machine, or while something on the screen moves all the time, the frames
    /// can take every moment there is: after <see cref="Longest"/> the wait gets the priority of ordinary work, so what waits for it does end.
    /// </summary>
    /// <param name="ui">The dispatcher of the calling thread.</param>
    /// <returns>A task that ends on the UI thread.</returns>
    internal static async Task NextAsync(Dispatcher ui)
    {
        DispatcherOperation turn = ui.InvokeAsync(static () => { }, DispatcherPriority.Background);
        DispatcherTimer late = new(DispatcherPriority.Normal, ui) { Interval = Longest };
        late.Tick += (_, _) =>
        {
            late.Stop();
            if (turn.Status == DispatcherOperationStatus.Pending) turn.Priority = DispatcherPriority.Normal;
        };
        late.Start();
        try
        {
            await turn;
        }
        finally
        {
            late.Stop();
        }
    }
}
