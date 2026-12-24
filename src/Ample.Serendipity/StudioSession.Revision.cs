namespace Ample.Serendipity;

/// <summary>
/// The project as it was at a revision of its history, for the look-only mode: the same project settings, plugins and libraries, but every text (the imported
/// components, the modules, the lyrics, <c>ample.lock</c>) comes from the revision. Such a session writes nothing: it has no journal, takes no lock and builds nothing.
/// </summary>
public sealed partial class StudioSession
{
    /// <summary>What a session of a revision answers to everything that would write or build.</summary>
    public const string LookOnlyRefusal = "You are looking at an older state, read-only: nothing can change here and nothing is built. Exit the preview first.";

    private readonly IReadOnlyDictionary<string, string>? revision;

    /// <summary>Gets a value indicating whether this session shows an older state and refuses to write or build.</summary>
    public bool ReadOnly => revision is not null;

    /// <summary>Makes a session that reads this project as it was at a revision.</summary>
    /// <param name="files">The files of the revision by project path.</param>
    /// <returns>The session; dispose it when the look is over.</returns>
    public StudioSession AtRevision(IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new StudioSession(ProjectRoot, FirstSong, Spec, files) { ObservationSession = ObservationSession };
    }

    /// <summary>Gives a text of the revision this session shows.</summary>
    /// <param name="relative">The project path.</param>
    /// <returns>The text, or null when the revision has no such file.</returns>
    internal string? RevisionText(string relative) => revision?.GetValueOrDefault((relative ?? string.Empty).Replace('\\', '/').TrimStart('/'));

    private void RefuseInRevision()
    {
        if (ReadOnly) throw new InvalidOperationException(LookOnlyRefusal);
    }

    /// <summary>The journal of a session that records nothing.</summary>
    private sealed class NoReduxSink : IReduxSink
    {
        public ValueTask WriteAsync(IReadOnlyList<ReduxStep> batch, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
