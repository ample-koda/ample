using Ample.Audio.Engine;
using System.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The files of instruments of another project that Keep copies into this one. They are read in the background as soon as the plan of a take asks for them; until then the plan says so.
/// Used on one thread, that of the window; only the reading itself is elsewhere.
/// </summary>
internal sealed class TakeFiles
{
    private sealed record Key(string Song, string Text, string Block, string To);

    private readonly Dictionary<Key, Task<(BlockFileScan? Scan, string? Why)>> read = [];
    private CancellationTokenSource stop = new();

    /// <summary>Raised when the files of an instrument were read, or could not be.</summary>
    public event Action? Ready;

    /// <summary>Gets the reads that run (for a test).</summary>
    internal Task Reading => Task.WhenAll(read.Values);

    /// <summary>The files of an instrument; the first question starts the reading.</summary>
    /// <param name="origin">Its song, of another project.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="to">The folder of the project that gets it.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The files, or why there are none (yet).</returns>
    public (BlockFileScan? Scan, string? Why) Of(TakeOrigin origin, string block, string to, SpecData spec)
    {
        Key key = new(origin.Song, origin.Text, block, to);
        if (!read.TryGetValue(key, out Task<(BlockFileScan? Scan, string? Why)>? reading))
        {
            BlockPasteSource source = new(origin.Document, [block]);
            string from = origin.Root!;
            CancellationToken token = stop.Token;
            read[key] = reading = Task.Run(() => Read(source, spec, from, to, block, token), CancellationToken.None);
            // fire-and-forget-ok: Read gives every failure back as a reason
            _ = TellAsync(reading, token);
        }

        return reading.IsCompletedSuccessfully ? reading.Result : (null, $"Reading the files of {block}.");
    }

    /// <summary>Writes files into the project, all of them or none, and looks once more at the files that are used as they are.</summary>
    /// <param name="copies">The files.</param>
    /// <param name="uses">The files of this project that are used as they are.</param>
    /// <param name="to">The folder of the project.</param>
    /// <returns>What was made, for <see cref="BlockFileScan.TakeBack"/>, or why not.</returns>
    public static (IReadOnlyList<string> Made, string? Error) Write(IReadOnlyList<BlockFileCopy> copies, IReadOnlyList<BlockFileUse> uses, string to)
    {
        try
        {
            return (BlockFileScan.WriteAndCheck(copies, uses, to, CancellationToken.None), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            return ([], ex.Message);
        }
    }

    /// <summary>Files that were just written are not copied again by the plans that were made before.</summary>
    /// <param name="copies">The files.</param>
    public void Wrote(IReadOnlyList<BlockFileCopy> copies)
    {
        foreach (Task<(BlockFileScan? Scan, string? Why)> done in read.Values.Where(r => r.IsCompletedSuccessfully)) done.Result.Scan?.Wrote(copies);
    }

    /// <summary>Forgets what was read: the next question looks at the disk again.</summary>
    public void Forget()
    {
        if (read.Count == 0) return;
        read.Clear();
        stop.Cancel();
        stop.Dispose();
        stop = new CancellationTokenSource();
    }

    private static (BlockFileScan? Scan, string? Why) Read(BlockPasteSource source, SpecData spec, string from, string to, string block, CancellationToken token)
    {
        try
        {
            if (!Directory.Exists(from)) return (null, $"The project of {block} is not there any more: Clip only.");
            return (BlockFileScan.Of(source, spec, from, to, StudioSession.FindAmpleRoot(), token), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or OperationCanceledException)
        {
            return (null, $"The files of {block} could not be read ({ex.Message.TrimEnd('.')}): Clip only.");
        }
    }

    private async Task TellAsync(Task reading, CancellationToken token)
    {
        await reading.ConfigureAwait(true);
        if (!token.IsCancellationRequested) Ready?.Invoke();
    }
}
