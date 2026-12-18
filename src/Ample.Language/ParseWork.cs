namespace Ample.Language;

/// <summary>
/// Counts the costly steps of the parses that run in one flow of work (an async flow, so a <c>Task.Run</c> started inside it counts too): a test proves with it
/// that a host leaves out what it does not need. Null, the default, counts nothing.
/// </summary>
internal sealed class ParseWork
{
    private static readonly AsyncLocal<ParseWork?> Flow = new();
    private int noteFlows;
    private int migrationChecks;

    /// <summary>Gets or sets the counter of this flow, or null.</summary>
    internal static ParseWork? Current
    {
        get => Flow.Value;
        set => Flow.Value = value;
    }

    /// <summary>Gets how many parses worked out the note pipelines of their song.</summary>
    internal int NoteFlows => Volatile.Read(ref noteFlows);

    /// <summary>Gets how many times a parse checked the migration it offers (one more parse each).</summary>
    internal int MigrationChecks => Volatile.Read(ref migrationChecks);

    internal static void NoteFlow()
    {
        if (Flow.Value is { } work) Interlocked.Increment(ref work.noteFlows);
    }

    internal static void MigrationCheck()
    {
        if (Flow.Value is { } work) Interlocked.Increment(ref work.migrationChecks);
    }
}
