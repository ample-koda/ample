using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sounds that a merge window made, and the one place where a sound that is ready may touch the song of the main window. Opening a take and building a version
/// both take time: when they are done the person may have stopped it, pressed another one or closed the window, and then the song of the window stays as it is.
/// </summary>
/// <param name="open">Opens the take of an earlier build; null when it is gone.</param>
/// <param name="still">Whether the window is still there on the project it was opened on.</param>
/// <param name="takeOver">Stops the song of the main window for the first sound of the merge.</param>
internal sealed class MergeTakes(Func<string, Stream?> open, Func<bool> still, Action<string> takeOver)
{
    private readonly Dictionary<string, (string Take, ProjectInfo? Project)> made = new(StringComparer.Ordinal);   // a version that was built is not built again

    /// <summary>Keeps the take of a version that was built.</summary>
    /// <param name="version">The version.</param>
    /// <param name="take">The take of its master.</param>
    /// <param name="project">The composition line of the song.</param>
    public void Keep(string version, string take, ProjectInfo? project) => made[version] = (take, project);

    /// <summary>The sound of a version that was built before.</summary>
    /// <param name="version">The version.</param>
    /// <param name="song">The song.</param>
    /// <param name="stop">Gives it up.</param>
    /// <returns>The sound, or null when the version was not built or its take is gone.</returns>
    /// <exception cref="OperationCanceledException">It was given up; the take that was opened is closed.</exception>
    public async Task<MergeSound?> AgainAsync(string version, string song, CancellationToken stop)
    {
        if (!made.TryGetValue(version, out (string Take, ProjectInfo? Project) known)) return null;
        return await Task.Run(() => open(known.Take), stop).ConfigureAwait(true) is { } again ? Give(again, known.Project, string.Empty, song, stop) : null;
    }

    /// <summary>Hands a sound that is ready to the player: the song of the main window stops for it, unless it was given up meanwhile.</summary>
    /// <param name="audio">The sound; it is closed when it is not handed on.</param>
    /// <param name="project">The composition line of the song.</param>
    /// <param name="message">What the build said.</param>
    /// <param name="song">The song.</param>
    /// <param name="stop">Gives it up.</param>
    /// <returns>The sound; the caller owns it.</returns>
    /// <exception cref="OperationCanceledException">It was given up, or the window is gone.</exception>
    public MergeSound Give(Stream audio, ProjectInfo? project, string message, string song, CancellationToken stop)
    {
        try
        {
            if (stop.IsCancellationRequested || !still()) throw new OperationCanceledException(stop);
            takeOver(song);
        }
        catch
        {
            audio.Dispose();   // nobody else has it yet
            throw;
        }

        return new MergeSound(audio, project, message);
    }
}
