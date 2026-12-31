using System.Collections.Concurrent;
using System.Text.Json;
using Ample.Core.Abstractions;

namespace Ample.Storage.BlackBox;

/// <summary>
/// Who made a new file, and the one lock under which a file of a project is written, made or taken away by a command. A file that <see cref="NewFileCommand"/>
/// made stays the file of its maker until any other command writes, replaces, moves or deletes it; that ends under the same lock as the write itself, so
/// <see cref="RemoveNewFileCommand"/> never takes away a file that somebody wrote. The claims live as long as the process: after a restart a new file that was
/// left stays.
/// </summary>
public static class NewFiles
{
    private static readonly StringComparer Paths = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
    private static readonly SemaphoreSlim[] Locks = [.. Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1))];
    private static readonly ConcurrentDictionary<string, string> Claims = new(Paths);

    /// <summary>Gets or sets what a test runs while a command holds the lock of a path, before it does its work (the full path).</summary>
    internal static Action<string>? WhileHeld { get; set; }

    /// <summary>Holds the lock of a path for a command that changes the file, and ends the claim on it: somebody else has it now.</summary>
    /// <param name="full">The full path.</param>
    /// <param name="cancellationToken">Stops the wait.</param>
    /// <returns>The lock; dispose it after the change.</returns>
    internal static async ValueTask<IDisposable> WriterAsync(string full, CancellationToken cancellationToken)
    {
        IDisposable held = await HoldAsync(full, cancellationToken).ConfigureAwait(false);
        Claims.TryRemove(full, out _);
        return held;
    }

    /// <summary>Ends the claim on a path, and on every path under it (a folder that moves).</summary>
    /// <param name="full">The full path of the file or folder.</param>
    internal static void End(string full)
    {
        Claims.TryRemove(full, out _);
        string under = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        foreach (string path in Claims.Keys)
        {
            if (path.StartsWith(under, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)) Claims.TryRemove(path, out _);
        }
    }

    internal static async ValueTask<IDisposable> HoldAsync(string full, CancellationToken cancellationToken)
    {
        SemaphoreSlim one = Locks[(Paths.GetHashCode(full) & int.MaxValue) % Locks.Length];
        await one.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            WhileHeld?.Invoke(full);
        }
        catch
        {
            one.Release();
            throw;
        }

        return new Held(one);
    }

    /// <summary>
    /// Whether a record is of a making or a removal of a new file that was refused: it changed nothing, so there is nothing to put back. Its pre-image can be
    /// older than the file that made it refuse (a file that appeared in between), and putting that back would delete or empty a file of somebody else.
    /// </summary>
    /// <param name="start">The start record that is asked to be put back.</param>
    /// <param name="all">The records of the journal.</param>
    /// <returns>True when nothing may be put back from it.</returns>
    public static bool ChangedNothing(JournalRecord start, IEnumerable<JournalRecord> all)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(all);
        if (start.Kind is not ("file.write" or "file.delete") || !start.PayloadJson.Contains("\"made\":true", StringComparison.Ordinal)) return false;
        return all.Any(r => r.Correlation == start.Correlation && r.Phase == "failed");
    }

    internal static string Claim(string full) => Claims[full] = Guid.NewGuid().ToString("N");

    internal static bool IsOf(string full, string created) =>
        created.Length > 0 && Claims.TryGetValue(full, out string? word) && string.Equals(word, created, StringComparison.Ordinal);

    private sealed class Held(SemaphoreSlim one) : IDisposable
    {
        private SemaphoreSlim? held = one;

        public void Dispose() => Interlocked.Exchange(ref held, null)?.Release();
    }
}

/// <summary>
/// Makes a text file that is not there, empty. A file that is there, also an empty one, is not touched (AMP5280): the file system itself refuses to make a file
/// twice, so a writer outside this program is not written over either.
/// </summary>
public sealed class NewFileCommand(string relativePath) : ICommand
{
    /// <summary>Gets the word that shows who made the file, for <see cref="RemoveNewFileCommand"/>.</summary>
    public string Created { get; private set; } = string.Empty;

    /// <inheritdoc />
    public string Kind => "file.write";

    /// <inheritdoc />
    public string PayloadJson => JsonSerializer.Serialize(new { path = relativePath, length = 0, made = true });

    /// <inheritdoc />
    /// <remarks>What is really there, as a write records it: a making that is refused because the file exists must not leave a record that says it did not.</remarks>
    public ValueTask<string?> PreImageAsync(CommandContext context, CancellationToken cancellationToken) =>
        new WriteFileCommand(relativePath, string.Empty).PreImageAsync(context, cancellationToken);

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        string full = CommandPath.Resolve(context, relativePath);
        using IDisposable held = await NewFiles.HoldAsync(full, cancellationToken).ConfigureAwait(false);
        context.Fs.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!context.Fs.TryCreateNew(full)) throw new AmpleException("AMP5280", $"{relativePath} is there already; nothing was written. Read the files again.");
        Created = NewFiles.Claim(full);
    }
}

/// <summary>
/// Takes away a file that <see cref="NewFileCommand"/> made, only while it is as it was made: the word fits (no command wrote it since) and it is empty. The look
/// and the removal are one step under the lock of the path. Anything else leaves the file and fails with the reason (AMP5280).
/// </summary>
public sealed class RemoveNewFileCommand(string relativePath, string created) : ICommand
{
    /// <inheritdoc />
    public string Kind => "file.delete";

    /// <inheritdoc />
    public string PayloadJson => JsonSerializer.Serialize(new { path = relativePath, made = true });

    /// <inheritdoc />
    /// <remarks>What is really there: a removal that is refused because the file has a text keeps that text in its record.</remarks>
    public ValueTask<string?> PreImageAsync(CommandContext context, CancellationToken cancellationToken) =>
        new WriteFileCommand(relativePath, string.Empty).PreImageAsync(context, cancellationToken);

    /// <inheritdoc />
    public async ValueTask ExecuteAsync(CommandContext context, CancellationToken cancellationToken)
    {
        string full = CommandPath.Resolve(context, relativePath);
        using IDisposable held = await NewFiles.HoldAsync(full, cancellationToken).ConfigureAwait(false);
        string? why = !NewFiles.IsOf(full, created) ? "it was not made by this request, or was written since"
            : !context.Fs.FileExists(full) ? "it is gone already"
            : (await context.Fs.ReadAllTextAsync(full, cancellationToken).ConfigureAwait(false)).Length != 0 ? "it has a text now"
            : null;
        if (why is not null) throw new AmpleException("AMP5280", why);
        context.Fs.DeleteFile(full);
        NewFiles.End(full);
    }
}
