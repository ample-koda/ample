namespace Ample.Engine.Segments;

public sealed partial class SegmentJobs
{
    /// <summary>
    /// Makes the exact frames of a whole take at the lowest class and leaves them in the store (<c>pulse.keep</c>): with a store and a checkpoint store on disk, the next
    /// time the song is opened they are read instead of computed. It returns when the take is through; it blocks, so it is for a thread of its own, after playing.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="length">The length of its take in frames.</param>
    /// <param name="token">Stops the work; what was made stays.</param>
    public void KeepExact(string block, long length, CancellationToken token)
    {
        SegmentInput input = new(store, (from, to, obsolete) => KeyOf(block, from, to, () => token.IsCancellationRequested || (obsolete?.Invoke() ?? false)), length, windowBars: 4);
        short[] left = new short[4096], right = new short[4096];
        while (input.Position < length)
        {
            token.ThrowIfCancellationRequested();
            if (refused.TryGetValue(block, out Exception? no)) throw new InvalidOperationException($"{block} cannot be made: {no.Message}", no);
            Pump(block, input, [block], SegmentClass.Background, long.MaxValue);
            if (input.Pull(left, right) == 0) Thread.Sleep(2);
        }
    }
}
