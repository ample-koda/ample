namespace Ample.Playback.Host;

/// <summary>
/// Runs two independent steps of the start of a song at the same time: a read of the project (its manifest) while the song is read and parsed. Neither
/// step uses the other's result, so the sound is the same and only the wait is shorter.
/// </summary>
public static class Overlap
{
    /// <summary>Starts <paramref name="background"/> on the pool, runs <paramref name="foreground"/> here, and returns both results.</summary>
    /// <typeparam name="TBackground">The result of the background step.</typeparam>
    /// <typeparam name="TForeground">The result of the foreground step.</typeparam>
    /// <param name="background">The step that starts first and runs beside the other one.</param>
    /// <param name="foreground">The step that runs on this thread.</param>
    /// <returns>The two results.</returns>
    /// <remarks>When the foreground step throws, the background step is still waited for (it is never left running or unobserved) and the foreground error is thrown.</remarks>
    public static async Task<(TBackground Background, TForeground Foreground)> BothAsync<TBackground, TForeground>(
        Func<Task<TBackground>> background, Func<TForeground> foreground)
    {
        ArgumentNullException.ThrowIfNull(background);
        ArgumentNullException.ThrowIfNull(foreground);
        Task<TBackground> started = Task.Run(background);
        TForeground now;
        try
        {
            now = foreground();
        }
        catch
        {
            try
            {
                await started.ConfigureAwait(false);
            }
            catch (Exception) when (started.IsFaulted || started.IsCanceled)
            {
                // the foreground error is the one that matters; the background one is not lost to the caller's log, it is only second
            }

            throw;
        }

        return (await started.ConfigureAwait(false), now);
    }
}
