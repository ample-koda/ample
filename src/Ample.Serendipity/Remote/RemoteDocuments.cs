using System.IO;
using System.Text;
using System.Text.Json;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;
using Ample.VisualStudio.Remote;

namespace Ample.Serendipity.Remote;

/// <summary>
/// The songs and text files of a remote AMPLE as documents of the native Studio (W41, Z95). A song is read with <c>GET /api/doc</c> and saved with
/// <c>PUT /api/doc</c> (the version it was read at) and <c>POST /api/doc/save</c>; another text file goes through <c>/api/file</c>; the component files
/// of the server's project (<c>GET /api/components/files</c>) are fetched into the same local folder so a song parses with them. The local folder is a
/// mirror: what the Studio opens there is the server's text, and a save goes back to the server.
/// </summary>
/// <remarks>
/// A path from the server becomes a local path only through <see cref="LocalPath"/> (rules 1 and 2 of CLAUDE.md): the project path rules of the server
/// (<see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/>: no absolute path, no drive, no reserved name, no link
/// that leads out), no <c>..</c> or <c>.</c> part, no backslash and never the private folder; it is checked again where the file is written.
/// </remarks>
public sealed class RemoteDocuments
{
    /// <summary>The most component files that are fetched.</summary>
    public const int MaxComponentFiles = 500;

    /// <summary>The most bytes of all fetched component files together (counted on the text that came).</summary>
    public const long MaxComponentBytes = 16L * 1024 * 1024;

    /// <summary>The most bytes one song or text file may have.</summary>
    public const long MaxFileBytes = 8L * 1024 * 1024;

    private static readonly IFileSystem Fs = new PhysicalFileSystem();
    private readonly RemoteClient client;
    private readonly Dictionary<string, long> versions = new(StringComparer.Ordinal);   // song -> the server's version it was read or saved at
    private readonly object gate = new();

    /// <summary>Initializes a new instance of the <see cref="RemoteDocuments"/> class.</summary>
    /// <param name="client">The client of the server.</param>
    /// <param name="root">The local folder of the mirror.</param>
    public RemoteDocuments(RemoteClient client, string root)
    {
        ArgumentNullException.ThrowIfNull(client);
        this.client = client;
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
    }

    /// <summary>Gets the local folder of the mirror.</summary>
    public string Root { get; }

    /// <summary>The local file of a path of the server's project, or an <see cref="InvalidDataException"/> when the path is not one this mirror takes.</summary>
    /// <param name="root">The local folder.</param>
    /// <param name="relative">The path as the server gives it (project-relative, forward slashes).</param>
    /// <returns>The full local path, inside the folder.</returns>
    public static string LocalPath(string root, string? relative)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrEmpty(relative) || relative.Length > 400) throw Bad(relative);
        if (relative.Contains('\\', StringComparison.Ordinal) || relative.Contains('%', StringComparison.Ordinal)) throw Bad(relative);
        foreach (string part in relative.Split('/'))
        {
            if (part.Length == 0 || part == "." || part == ".." || part.TrimEnd(' ', '.').Length == 0) throw Bad(relative);
        }

        if (ProjectPath.IsPrivate(relative)) throw Bad(relative);
        string full;
        try
        {
            full = ProjectPath.Resolve(Fs, root, relative);
        }
        catch (AmpleException)
        {
            throw Bad(relative);
        }

        if (!ProjectPath.IsInside(Path.GetFullPath(root), full) || string.Equals(Path.GetFullPath(root).TrimEnd('\\', '/'), full.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            throw Bad(relative);
        }

        return full;
    }

    /// <summary>The path of a local file of the mirror as the server names it, or null when the file is not inside the mirror.</summary>
    /// <param name="full">The local file.</param>
    /// <returns>The project-relative path with forward slashes.</returns>
    public string? RelativeOf(string full)
    {
        string path = Path.GetFullPath(full);
        if (!ProjectPath.IsInside(Root, path)) return null;
        string relative = Path.GetRelativePath(Root, path).Replace('\\', '/');
        try
        {
            return string.Equals(LocalPath(Root, relative), path, StringComparison.OrdinalIgnoreCase) ? relative : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Lists the songs of the server's project; a name this mirror would not take is left out.</summary>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The paths.</returns>
    public async Task<IReadOnlyList<string>> SongsAsync(CancellationToken cancellationToken = default)
    {
        string body = await client.GetStringAsync("/api/docs", cancellationToken).ConfigureAwait(false);
        List<string> songs = [];
        using JsonDocument json = JsonDocument.Parse(body);
        if (json.RootElement.ValueKind != JsonValueKind.Array) return songs;
        foreach (JsonElement e in json.RootElement.EnumerateArray())
        {
            if (e.ValueKind == JsonValueKind.String && e.GetString() is { } path && Takes(path) && path.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase)) songs.Add(path);
        }

        return songs;
    }

    /// <summary>Opens a song of the server: reads its text (the working copy the server has) and writes it into the mirror.</summary>
    /// <param name="relative">The song.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The local file and its text.</returns>
    public async Task<(string Path, string Text)> OpenAsync(string relative, CancellationToken cancellationToken = default)
    {
        string full = LocalPath(Root, relative);
        string body = await client.GetStringAsync("/api/doc?path=" + Uri.EscapeDataString(relative), cancellationToken).ConfigureAwait(false);
        using JsonDocument json = JsonDocument.Parse(body);
        string text = Text(json.RootElement, "text") ?? throw new InvalidDataException("The server gave no text for " + relative + ".");
        long version = Number(json.RootElement, "version");
        Write(relative, text);
        lock (gate) versions[relative] = version;
        return (full, text);
    }

    /// <summary>Saves a file of the mirror on the server: a song through the document API (at the version it was read; another change there first is
    /// refused by the server), another text file through <c>PUT /api/file</c>.</summary>
    /// <param name="full">The local file.</param>
    /// <param name="text">The text.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>True when it went to the server; false for a file that is not of the mirror.</returns>
    public async Task<bool> SaveAsync(string full, string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (RelativeOf(full) is not { } relative) return false;
        if (!relative.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase))
        {
            await SendJsonAsync(HttpMethod.Put, "/api/file", JsonSerializer.Serialize(new { path = relative, text }), cancellationToken).ConfigureAwait(false);
            return true;
        }

        long version;
        lock (gate)
        {
            if (!versions.TryGetValue(relative, out version)) version = -1;
        }

        if (version < 0)
        {
            // a song of the mirror that was not opened through the server: its version first (the server's text is not taken over)
            string opened = await client.GetStringAsync("/api/doc?path=" + Uri.EscapeDataString(relative), cancellationToken).ConfigureAwait(false);
            using JsonDocument json = JsonDocument.Parse(opened);
            version = Number(json.RootElement, "version");
        }

        string put = await SendJsonAsync(
            HttpMethod.Put, "/api/doc", JsonSerializer.Serialize(new { path = relative, text, baseVersion = version }), cancellationToken).ConfigureAwait(false);
        using (JsonDocument json = JsonDocument.Parse(put)) version = Number(json.RootElement, "version");
        string saved = await client.PostJsonAsync("/api/doc/save", JsonSerializer.Serialize(new { path = relative }), cancellationToken).ConfigureAwait(false);
        using (JsonDocument json = JsonDocument.Parse(saved)) version = Number(json.RootElement, "version", version);
        lock (gate) versions[relative] = version;
        return true;
    }

    /// <summary>Fetches the component files of the server's project into the mirror (at most <see cref="MaxComponentFiles"/> files and
    /// <see cref="MaxComponentBytes"/> bytes), so a song of the server parses with its components here.</summary>
    /// <param name="cancellationToken">Stops the requests.</param>
    /// <returns>The paths that were fetched.</returns>
    public async Task<IReadOnlyList<string>> FetchComponentsAsync(CancellationToken cancellationToken = default)
    {
        string body = await client.GetStringAsync("/api/components/files", cancellationToken).ConfigureAwait(false);
        List<string> wanted = [];
        using (JsonDocument json = JsonDocument.Parse(body))
        {
            if (json.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in json.RootElement.EnumerateArray())
                {
                    if (Text(e, "file") is { } file && file.EndsWith(".amplec", StringComparison.OrdinalIgnoreCase) && Takes(file)) wanted.Add(file);
                }
            }
        }

        if (wanted.Count > MaxComponentFiles) throw new InvalidDataException($"The server has more than {MaxComponentFiles} component files; none were fetched.");
        List<string> fetched = [];
        long total = 0;
        foreach (string file in wanted)
        {
            string text = await ReadFileAsync(file, cancellationToken).ConfigureAwait(false);
            total += Encoding.UTF8.GetByteCount(text);   // the text that really came
            if (total > MaxComponentBytes) throw new InvalidDataException($"The component files of the server are more than {MaxComponentBytes} bytes; the rest was not fetched.");
            Write(file, text);
            fetched.Add(file);
        }

        return fetched;
    }

    /// <summary>Takes over what a check of a song reads from the settings of the server's project (<c>language</c> of <c>GET /api/project/settings</c>: capabilities,
    /// limits, experimental, strict, observation) into the project file of the mirror, so the editor and the live chain here check a song as the server does.
    /// A server that does not send them gives none. The other settings of the mirror stay as they are.</summary>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>When the mirror has them.</returns>
    public async Task FetchSettingsAsync(CancellationToken cancellationToken = default)
    {
        string body = await client.GetStringAsync("/api/project/settings", cancellationToken).ConfigureAwait(false);
        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement language = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("language", out JsonElement l) ? l : default;
        SystemClock clock = new();
        if (!File.Exists(Path.Combine(Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)))
        {
            using (await ProjectStore.CreateAsync(Fs, clock, new GuidV7Generator(), Root, Path.GetFileName(Root), null, cancellationToken).ConfigureAwait(false)) { }
        }

        using OpenProject open = await ProjectStore.OpenAsync(Fs, clock, Root, readOnly: false, cancellationToken).ConfigureAwait(false);
        ProjectSettings old = open.Manifest.Settings;
        ProjectSettings next = old with
        {
            Workflow = json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("workflow", out JsonElement workflow)
                && workflow.ValueKind == JsonValueKind.String ? ProjectWorkflows.Known(workflow.GetString()) : null,
            Capabilities = Texts(language, "capabilities"),
            Limits = Texts(language, "limits"),
            Experimental = Names(language, "experimental"),
            Strict = language.ValueKind == JsonValueKind.Object && language.TryGetProperty("strict", out JsonElement strict) && strict.ValueKind == JsonValueKind.True,
            Observation = Texts(language, "observation"),
        };
        if (ProjectFile.Serialize(open.Manifest with { Settings = next }) == ProjectFile.Serialize(open.Manifest)) return;
        using Journal journal = await Journal.OpenAsync(Fs, clock, Root, open.Manifest.Id.ToString("D"), cancellationToken: cancellationToken).ConfigureAwait(false);
        await new CommandBus(journal, new CommandContext(Fs, Root, clock), "ui").ExecuteAsync(new SetSettingsCommand(next, old), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a text file of the server's project (<c>GET /api/file</c>).</summary>
    /// <param name="relative">The path.</param>
    /// <param name="cancellationToken">Stops the request.</param>
    /// <returns>The text.</returns>
    public async Task<string> ReadFileAsync(string relative, CancellationToken cancellationToken = default)
    {
        _ = LocalPath(Root, relative);
        // the answer is read with a counted limit: the check below came after the whole body was in memory (security finding 258); a character takes up to four bytes
        byte[] raw = await client.GetBytesAsync("/api/file?path=" + Uri.EscapeDataString(relative), MaxFileBytes * 4, cancellationToken).ConfigureAwait(false);
        string body = Encoding.UTF8.GetString(raw);
        if (body.Length > MaxFileBytes) throw new InvalidDataException(relative + " is bigger than " + MaxFileBytes + " bytes; it is not read.");
        using JsonDocument json = JsonDocument.Parse(body);
        return Text(json.RootElement, "text") ?? throw new InvalidDataException("The server gave no text for " + relative + ".");
    }

    // a file of the mirror: the path is checked again where it is written (a link made since the first check is refused there)
    private void Write(string relative, string text)
    {
        if (text.Length > MaxFileBytes) throw new InvalidDataException(relative + " is bigger than " + MaxFileBytes + " bytes; it is not kept.");
        string full = LocalPath(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        full = LocalPath(Root, relative);
        Ample.Audio.IO.ProjectText.Write(full, text);
    }

    private async Task<string> SendJsonAsync(HttpMethod method, string path, string json, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.SendAsync(
            b => new HttpRequestMessage(method, b + path) { Content = new StringContent(json, Encoding.UTF8, "application/json") }, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new RemoteRequestException((int)response.StatusCode, body);
        return body;
    }

    private bool Takes(string relative)
    {
        try
        {
            _ = LocalPath(Root, relative);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static InvalidDataException Bad(string? relative) =>
        new($"The server named a path this Studio does not take: '{(relative is null ? string.Empty : relative.Length > 80 ? relative[..80] + "…" : relative.Replace('\0', '?'))}'.");

    private static string? Text(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) return p.Value.GetString();
        }

        return null;
    }

    // the texts of an object of the answer; anything else in it is left out
    private static Dictionary<string, string> Texts(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement o) && o.ValueKind == JsonValueKind.Object
            ? o.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
                .GroupBy(p => p.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Last().Value.GetString()!, StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

    private static string[] Names(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement a) && a.ValueKind == JsonValueKind.Array
            ? [.. a.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)]
            : [];

    private static long Number(JsonElement e, string name, long fallback = 0)
    {
        if (e.ValueKind != JsonValueKind.Object) return fallback;
        foreach (JsonProperty p in e.EnumerateObject())
        {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt64(out long v)) return v;
        }

        return fallback;
    }
}
