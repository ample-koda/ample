using System.Diagnostics;
using Ample.Engine.Segments;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One wait of <c>pulse.mode exact</c> (plan/pulse/exact-wait-dialog.md): from a Play or a jump until the first sound of that place is there.</summary>
internal sealed class ExactWait
{
    private readonly Stopwatch since = Stopwatch.StartNew();
    private Task<long?>? counting;
    private long? remaining;

    internal ExactWait(SongDocument song, string master, bool jump, double? from) => (Song, Master, Jump, From) = (song, master, jump, from);

    internal SongDocument Song { get; }

    internal string Master { get; }

    /// <summary>Gets whether this wait is for a jump (else for a start).</summary>
    internal bool Jump { get; }

    /// <summary>Gets the place that sounded before, in seconds; null: nothing did, so Cancel stops.</summary>
    internal double? From { get; }

    internal TimeSpan Waited => since.Elapsed;

    /// <summary>The block-bars still to be played in, as last counted (off the calling thread); null while that is not known.</summary>
    /// <param name="session">The session, or null while the song opens.</param>
    /// <returns>The count.</returns>
    internal long? Remaining(PulseSession? session)
    {
        if (counting is { IsCompletedSuccessfully: true }) remaining = counting.Result;
        if (session is not null && counting is not { IsCompleted: false })
        {
            long frame = session.Input.SeekFrame;
            counting = Task.Run(() => session.WaitingWork(frame));
        }

        return remaining;
    }
}

public sealed partial class FuseChainHost
{
    private ExactWait? exactWait;
    private string segmentMaster = string.Empty;

    /// <summary>Occurs when a Play or a jump of <c>pulse.mode exact</c> may have to wait.</summary>
    internal event Action<ExactWait>? ExactWaitStarted;

    private void BeginExactWait(SongDocument song, string master, bool jump, double? from)
    {
        segmentMaster = master;
        exactWait = new ExactWait(song, master, jump, from);
        ExactWaitStarted?.Invoke(exactWait);
    }

    // a jump: where Cancel goes back to is the last place that sounded, also when the person jumps again while the first jump still waits
    private void BeginExactJump()
    {
        if (segmentSession is not { Options.Mode: Ample.Language.PulseMode.Exact } open || segmentSong is not { } song) return;
        ExactWait? before = exactWait;
        bool stillWaiting = before is not null && !ExactWaitOver(before);
        double? from = stillWaiting ? before!.From : (double)open.Input.Position / open.SampleRate;
        BeginExactWait(song, segmentMaster, jump: true, from);
    }

    /// <summary>Gets whether there is nothing left to wait for: the sound is there, or that playback is gone.</summary>
    internal bool ExactWaitOver(ExactWait wait)
    {
        if (!ReferenceEquals(wait, exactWait)) return true;
        if (segmentOpening is not null) return false;
        if (segmentSession is { } open && open.Input.BufferedFrames == 0 && !open.Input.FedToEnd && !open.Input.Finished) return false;
        exactWait = null;
        return true;
    }

    /// <summary>Gets where the wait stands: the block-bars left (null: not known) and why it can never end (null: it can).</summary>
    internal (long? Remaining, string? Failure) ExactWaitState(ExactWait wait) => (wait.Remaining(segmentSession), segmentSession?.Failure);

    /// <summary>Plays the place that is waited for in the live tree, for this play only (the song's setting stays).</summary>
    internal async Task PlayExactWaitLiveAsync(ExactWait wait)
    {
        if (!ReferenceEquals(wait, exactWait)) return;
        long frame = segmentSession?.Input.SeekFrame ?? 0;
        StopSegments(keepExact: false);
        await ListenAsync(wait.Song, wait.Master, null, frame);
    }

    /// <summary>Goes back to the place that sounded before the jump.</summary>
    /// <returns>False when there is none: the caller stops playing.</returns>
    internal bool CancelExactJump(ExactWait wait)
    {
        if (!ReferenceEquals(wait, exactWait) || wait.From is not { } from || segmentVoice is not { } sound || segmentSession is not { } open) return false;
        sound.Seek((long)(from * open.SampleRate));
        BeginExactWait(wait.Song, wait.Master, jump: true, from: null);   // should going back have to wait too, Cancel then stops
        return true;
    }
}
