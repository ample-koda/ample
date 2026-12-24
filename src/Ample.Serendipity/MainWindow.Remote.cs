using System.IO;
using System.Text.Json;
using System.Windows;
using Ample.Serendipity.Remote;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity;

/// <summary>
/// The native Studio connected to a remote AMPLE (W41, Z95): File, "Connect to an AMPLE server…" asks the address and the user (kept in the person's own
/// <see cref="RemoteStudioSettings"/>) and the password or token (kept in the Windows Credential Manager, never in a file), fetches the server's component
/// files and the chosen song into a local mirror, and opens the mirror as the project. A save goes back to the server; the live chain builds there and
/// plays its takes here. While the server does not answer, the board shows STALE; a ping every few seconds ends it when the server is back.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan PingEvery = TimeSpan.FromSeconds(3);
    private RemoteFuseProject? remote;

    // the project the live chain builds in: the server while the open project is its mirror, else the local project
    private IFuseProject? FuseProject() =>
        remote is { } r && session is { } s && string.Equals(s.ProjectRoot, r.ProjectRoot, StringComparison.OrdinalIgnoreCase) ? r : session;

    private async void ConnectServerClick(object sender, RoutedEventArgs e) => await ConnectServerAsync();

    private void DisconnectServerClick(object sender, RoutedEventArgs e)
    {
        if (remote is null)
        {
            Say("The Studio is not connected to a server.");
            return;
        }

        DisconnectServer();
        Say("Disconnected from the server. The open songs are the local copies; a save stays on this machine.");
    }

    private async Task ConnectServerAsync()
    {
        RemoteStudioSettings saved = RemoteStudioSettings.Load(RemoteStudioSettings.DefaultPath) ?? new RemoteStudioSettings();
        string gb = (saved.CacheLimitBytes / (1024.0 * 1024 * 1024)).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        Dictionary<string, string>? values = ToolForm.Ask(
            this,
            "Connect to an AMPLE server",
            "The song is built on the server and plays here. The address and the user are kept in your Studio settings, the password or token in the "
                + "Windows Credential Manager.",
            "Connect",
            [
                new ToolField("url", "Address (https)", saved.Url),
                new ToolField("user", "User (empty: a session token)", saved.User),
                new ToolField("secret", "Password or token (empty: the kept one)", string.Empty, Secret: true),
                new ToolField("limit", "Cache of takes (GB)", gb),
            ]);
        if (values is null) return;
        RemoteStudioSettings settings = new()
        {
            Url = values["url"].TrimEnd('/'),
            User = values["user"],
            CacheLimitBytes = (long)(ToolForm.Number(values, "limit", 4, 0.1, 100_000) * 1024 * 1024 * 1024),
        };
        if (settings.Url.Length == 0)
        {
            Say("Fill in the address of the server.", ToastKind.Error);
            return;
        }

        if (values["secret"] is { Length: > 0 } secret) CredentialStore.Write(settings.CredentialTarget, settings.User.Length > 0 ? settings.User : "token", secret);
        if (!PictureRun) _ = settings.Save(RemoteStudioSettings.DefaultPath);
        await ConnectServerAsync(settings, settings.ToOptions(), pick: null);
    }

    /// <summary>Connects to a server and opens one of its songs (the window's flow, and the seam of a test).</summary>
    /// <param name="settings">The address, the user and the cache limit.</param>
    /// <param name="options">The options of the client (the credential comes from the store).</param>
    /// <param name="pick">The song to open, or null to ask when there are several.</param>
    /// <returns>True when a song of the server is open.</returns>
    private async Task<bool> ConnectServerAsync(RemoteStudioSettings settings, RemoteOptions options, string? pick)
    {
        DisconnectServer();
        RemoteFuseProject next = new(
            new RemoteClient(options), Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData(), settings.CacheFolder,
            maxCacheBytes: settings.CacheLimitBytes);
        string song;
        string full;
        try
        {
            using CancellationTokenSource cancel = new();
            IReadOnlyList<string> songs;
            using (BeginBusy("Connecting to " + settings.Url + "…", cancel.Cancel))
            {
                _ = await next.PingAsync(cancel.Token);
                if (!next.Reachable) throw new RemoteConnectionException("The server does not answer.", null);
                await next.Documents.FetchComponentsAsync(cancel.Token);
                await next.Documents.FetchSettingsAsync(cancel.Token);
                songs = await next.Documents.SongsAsync(cancel.Token);
            }

            if (songs.Count == 0) throw new InvalidDataException("The server's project has no song.");
            song = pick ?? (songs.Count == 1 ? songs[0] : AskSong(songs) ?? string.Empty);
            if (song.Length == 0 || !songs.Contains(song, StringComparer.Ordinal))
            {
                next.Dispose();
                return false;
            }

            using (BeginBusy("Opening " + song + "…", cancel.Cancel)) (full, _) = await next.Documents.OpenAsync(song, cancel.Token);
        }
        catch (Exception ex) when (ex is RemoteConnectionException or RemoteAuthException or RemoteRequestException or InvalidDataException or HttpRequestException
            or JsonException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            next.Dispose();
            Say("Could not connect to the server: " + ex.Message, ToastKind.Error);
            return false;
        }

        remote = next;
        await OpenProjectAsync(next.ProjectRoot);   // the mirror: the board, the editor and the save work on it as on any project
        if (session is not { } mirror || !ReferenceEquals(FuseProject(), next))
        {
            DisconnectServer();
            return false;
        }

        mirror.Upstream = async (path, text, ct) => _ = await next.Documents.SaveAsync(path, text, ct);
        next.ReachableChanged += reachable => Dispatcher.BeginInvoke(() =>
        {
            if (ReferenceEquals(remote, next)) FuseChainHost.Shared?.ServerReachable(reachable);
        });
        next.Logged += line => Dispatcher.BeginInvoke(() =>
        {
            if (!ReferenceEquals(remote, next)) return;
            Status.Text = line;
            Trace("remote " + line);
            if (fuseRun is { Ended: false } run) run.Note("warn", line);
        });
        next.StartWatch(PingEvery);
        _ = await OpenFileAsync(full);
        Say("Connected to " + settings.Url + ": " + song + " is built there and plays here.");
        return true;
    }

    private string? AskSong(IReadOnlyList<string> songs)
    {
        Dictionary<string, string>? chosen = ToolForm.Ask(
            this, "Open a song of the server", null, "Open", [new ToolField("song", "Song", songs[0], [.. songs.Select(s => (s, s))])]);
        return chosen?["song"];
    }

    // ends the connection: the chain that builds there stops, a save stays on this machine
    private void DisconnectServer()
    {
        if (remote is not { } was) return;
        remote = null;
        if (session is { } s && string.Equals(s.ProjectRoot, was.ProjectRoot, StringComparison.OrdinalIgnoreCase))
        {
            s.Upstream = null;
            if (FuseChainHost.Shared is { Sounding: true }) FuseChainHost.Shared.Stop();
        }

        was.Dispose();
    }
}
