using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>What a tree asks of the project while it is made: a look in the takes, the notes of a block. Each has an end, or it lives on after its project is closed.</summary>
public sealed partial class FuseChainHost
{
    /// <summary>Said of what was ended: nobody waits for it any more.</summary>
    private const string Ended = "Stopped.";

    // the end of the clips of a set
    private static readonly AsyncLocal<CancellationToken?> ClipStop = new();

    /// <summary>What is asked for in this flow from here on is of a set of clips, and ends with it.</summary>
    /// <param name="stop">Ends it.</param>
    internal static void BuildsOfClips(CancellationToken stop) => ClipStop.Value = stop;

    // the Stop of the tree of the song that is being made. A Stop gives the next Play a new token, so a tree that read it again at each look went on after its own Stop
    private static readonly AsyncLocal<CancellationToken?> SongStop = new();

    /// <summary>What is asked for in this flow from here on is of one tree of the song: the next Stop ends all of it.</summary>
    /// <param name="current">The project.</param>
    internal static void BuildsOfThisTree(IFuseProject current) => SongStop.Value = NextStop(current);

    // Pulse and the songs in it are the song of the project under them: that is the one Stop knows
    private static CancellationToken NextStop(IFuseProject current) => BuildsOf(current is PulseProject pulse ? pulse.Inner : current).Token;

    // the keys and the clips end what they asked for themselves; what the song asked for ends at Stop. None ends what is another's
    private static CancellationToken StopOf(IFuseProject current) => LiveStop.Value ?? ClipStop.Value ?? SongStop.Value ?? NextStop(current);

    /// <summary>Whether something failed because it was ended: told to stop, or begun just after its project was closed.</summary>
    /// <param name="error">What was thrown.</param>
    /// <param name="stop">What ends it.</param>
    /// <returns>True when it is no failure.</returns>
    internal static bool IsEnd(Exception error, CancellationToken stop) => stop.IsCancellationRequested && error is OperationCanceledException or ObjectDisposedException;

    // the take of a block when it is there; null also when the look was ended, and the tree it was for is not used then
    private static async Task<WaveSource?> LookAsync(IFuseProject current, string path, string text, string block, string? port = null)
    {
        CancellationToken stop = StopOf(current);
        try
        {
            return await Task.Run(() => current.CachedBlockAsync(path, text, block, port, stop), stop);
        }
        catch (Exception ex) when (IsEnd(ex, stop))
        {
            return null;
        }
    }

    // the notes or the control a block makes
    private static async Task<(byte[]? Data, int Bars, string Message)> DataAsync(IFuseProject current, string path, string text, string block, string output)
    {
        CancellationToken stop = StopOf(current);
        try
        {
            return await Task.Run(() => current.BuildBlockDataAsync(path, text, block, output, stop), stop);
        }
        catch (Exception ex) when (IsEnd(ex, stop))
        {
            return (null, 0, Ended);
        }
    }
}
