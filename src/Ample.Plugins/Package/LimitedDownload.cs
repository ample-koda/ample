using System.Buffers;

namespace Ample.Plugins.Package;

/// <summary>
/// Copies an answer from the web to a file and counts while it does (security finding 183): a server need not say how long its answer is, and what it says
/// need not be true, so a check of the size afterwards comes when the disk is already full.
/// </summary>
internal static class LimitedDownload
{
    /// <summary>Copies at most <paramref name="limit"/> bytes to a new file.</summary>
    /// <param name="source">The answer.</param>
    /// <param name="target">The file to make; it must not be there yet. What was written stays when this gives false: the caller removes its own folder.</param>
    /// <param name="limit">The most bytes that are written.</param>
    /// <param name="cancellationToken">Stops the copy.</param>
    /// <returns>True when the whole answer fitted; false when there was more, and then nothing past the limit was written.</returns>
    internal static async Task<bool> ToFileAsync(Stream source, string target, long limit, CancellationToken cancellationToken)
    {
        byte[] chunk = ArrayPool<byte>.Shared.Rent(81_920);
        try
        {
            await using FileStream file = new(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if ((total += read) > limit) return false;
                await file.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }

            return true;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }
}
