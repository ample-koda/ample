using System.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>One way a merge can go, made into sound.</summary>
/// <param name="Audio">The WAV, or null when it could not be made.</param>
/// <param name="Project">The composition line of the song, or null.</param>
/// <param name="Message">Why there is no sound.</param>
internal sealed record MergeSound(Stream? Audio, ProjectInfo? Project, string Message);

/// <summary>
/// Plays the ways a merge can go before one of them is written, and switches between them at the same bar. It has a player of its own, so the song of the window
/// stays as it was.
/// </summary>
internal sealed class MergePlayer : IDisposable
{
    private readonly Func<string, string, IReadOnlyDictionary<string, string>, CancellationToken, Task<MergeSound>> make;
    private readonly TakePlayer player = new("merge");
    private CancellationTokenSource? stop;
    private Stream? sound;
    private ProjectInfo? project;
    private bool closed;

    /// <summary>Initializes a new instance of the <see cref="MergePlayer"/> class.</summary>
    /// <param name="make">Makes the sound of a version: its name, the song, every file, and what stops it.</param>
    public MergePlayer(Func<string, string, IReadOnlyDictionary<string, string>, CancellationToken, Task<MergeSound>> make) => this.make = make;

    /// <summary>Raised when another version is made or heard, or when the sound stops or goes on.</summary>
    public event Action? Changed;

    /// <summary>Gets or sets the song that is open in the window: it is played when what is chosen is no song itself.</summary>
    public string? OpenSong { get; set; }

    /// <summary>Gets or sets the bar where the first sound starts.</summary>
    public double StartBar { get; set; } = 1;

    /// <summary>Gets the version that is made now, or null.</summary>
    public string? Making { get; private set; }

    /// <summary>Gets the version that is loaded, or null.</summary>
    public string? Heard { get; private set; }

    /// <summary>Gets a value indicating whether the window closed: nothing is made or played any more.</summary>
    public bool Closed => closed;

    /// <summary>Gets a value indicating whether it sounds.</summary>
    public bool Playing => player.Playing;

    /// <summary>Gets the bar that is heard; 1 is the start.</summary>
    public double Bar => !player.Loaded ? StartBar : player.Finished ? 1 : SongPlaces.BarsAt(project, player.Position.TotalSeconds);

    /// <summary>Gets how many bars the sound has; 0 when there is none.</summary>
    public double Bars => player.Loaded ? SongPlaces.BarsAt(project, player.Length.TotalSeconds) - 1 : 0;

    /// <summary>Goes to a bar.</summary>
    /// <param name="bar">The bar.</param>
    public void GoTo(double bar)
    {
        if (player.Loaded) player.Position = TimeSpan.FromSeconds(Math.Max(0, SongPlaces.SecondsAt(project, bar)));
    }

    /// <summary>Pauses, or plays on from there.</summary>
    public void PauseOrResume()
    {
        if (player.Playing) player.Pause();
        else player.Resume();
        Changed?.Invoke();
    }

    /// <summary>Stops the making of a version; what sounds goes on.</summary>
    public void StopMaking() => stop?.Cancel();

    /// <summary>Makes a version and plays it from the bar that is heard. What sounded plays on until then; a version that was still being made gives way.</summary>
    /// <param name="version">The name of the version.</param>
    /// <param name="song">The song.</param>
    /// <param name="files">Every file of the version.</param>
    /// <returns>Why it cannot be heard, or null.</returns>
    public async Task<string?> PlayAsync(string version, string song, IReadOnlyDictionary<string, string> files)
    {
        stop?.Cancel();
        using CancellationTokenSource mine = new();
        stop = mine;
        Making = version;
        Changed?.Invoke();
        Stream? candidate = null;
        try
        {
            MergeSound made = await make(version, song, files, mine.Token);
            candidate = made.Audio;
            if (closed || mine.IsCancellationRequested) return null;
            if (candidate is null) return made.Message;
            Put(ref candidate, made.Project, version);
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or NAudio.MmException
            or System.Runtime.InteropServices.COMException)
        {
            return closed || mine.IsCancellationRequested ? null : "It could not be played: " + ex.Message;
        }
        finally
        {
            if (candidate is not null) await candidate.DisposeAsync();
            if (ReferenceEquals(stop, mine)) (stop, Making) = (null, null);
            if (!closed) Changed?.Invoke();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (closed) return;
        closed = true;
        stop?.Cancel();
        player.Stop();
        player.ReleaseWhenDone(sound);
        player.Dispose();
        sound = null;
    }

    // At the same tempo the same bar is the same moment, and then the two fade into each other.
    // Who owns the stream: the caller until the player reads it, this object from that moment on (the caller's variable is emptied at the same place, so a failure
    // of a later step cannot close a stream that sounds). A player that refused it keeps no reader on it, and then what was loaded before is no longer loaded.
    private void Put(ref Stream? candidate, ProjectInfo? of, string version)
    {
        Stream wav = candidate!;
        Stream? before = sound;
        double from = Math.Max(0, SongPlaces.SecondsAt(of, Bar));
        try
        {
            if (player.Playing && Math.Abs(from - player.Position.TotalSeconds) < 0.002) player.SwapTo(wav, TakePlayer.SwapPoint.Now, 0);
            else player.Play(wav, TimeSpan.FromSeconds(from));
        }
        finally
        {
            if (!player.Loaded) Heard = null;   // Play stops what sounded before it opens the device
        }

        (sound, project, candidate, Heard) = (wav, of, null, version);
        player.ReleaseWhenDone(before);
        if (player.Position >= player.Length) player.Position = TimeSpan.Zero;
    }
}
