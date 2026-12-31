using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>
/// <c>ample_fetch_sample</c>, the web's rule: AMPLE reads the page itself, and only a CC0 or public-domain licence on freesound.org, archive.org or opengameart.org lets the
/// audio file through (<see cref="SampleLicence"/>). Only public addresses are reached. The file lands in assets/web of the copy with a note of where it came from, so it is
/// part of the proposal; the project changes only when the person accepts.
/// </summary>
public sealed partial class AssistantTools
{
    private const int MaxPageBytes = 2_000_000;

    /// <summary>The handler the fetch uses (the tests answer themselves).</summary>
    public Func<HttpMessageHandler> WebHandler { get; set; } = () => new SocketsHttpHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 4,
        UseProxy = false,   // a proxy would resolve the name for us and pass by the public-address check
        ConnectCallback = PublicWeb.ConnectPublicOnlyAsync,
        ConnectTimeout = TimeSpan.FromSeconds(15),
    };

    private static JsonObject FetchTool() => Editing(Tool(
        "ample_fetch_sample",
        "Fetch a real sample into your copy: page = the sound's page on freesound.org, archive.org or opengameart.org, file = the address of the audio file. AMPLE reads the page"
            + " and fetches only when it shows CC0 or public domain. At most 25 MB.",
        ("page", "string", "The page of the sound.", true),
        ("file", "string", "The audio file (.wav, .mp3, .ogg, .flac, .aif).", true),
        ("title", "string", "A short name.", false)));

    private string FetchSample(string pageUrl, string fileUrl, string title) => Task.Run(() => FetchSampleAsync(pageUrl, fileUrl, title)).GetAwaiter().GetResult();

    private async Task<string> FetchSampleAsync(string pageUrl, string fileUrl, string title)
    {
        if (!Uri.TryCreate(pageUrl.Trim(), UriKind.Absolute, out Uri? page) || !Uri.TryCreate(fileUrl.Trim(), UriKind.Absolute, out Uri? file)
            || !SampleLicence.AllowedHost(page) || !SampleLicence.AllowedHost(file))
        {
            throw new ArgumentException("Both addresses must be on freesound.org, archive.org or opengameart.org. Another site is not fetched: show the person the page instead.");
        }

        string extension = SampleLicence.AudioExtension(file);
        if (extension.Length == 0) throw new ArgumentException("The file address must end in .wav, .mp3, .ogg, .flac or .aif(f).");

        // an Internet Archive item states its licence in its metadata, not on the page
        Uri licence = page.Host.EndsWith("archive.org", StringComparison.OrdinalIgnoreCase) && page.AbsolutePath.StartsWith("/details/", StringComparison.Ordinal)
            ? new Uri("https://archive.org/metadata/" + page.AbsolutePath["/details/".Length..].Split('/')[0])
            : page;
        using HttpClient http = new(WebHandler()) { Timeout = TimeSpan.FromSeconds(40) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AMPLE/1.0");
        try
        {
            (byte[] pageBytes, Uri landed) = await ReadAsync(http, licence, MaxPageBytes).ConfigureAwait(false);
            string body = Encoding.UTF8.GetString(pageBytes);
            (bool ok, string name, string evidence) = SampleLicence.Check(body);
            if (!ok) throw new ArgumentException($"Not fetched: {name} on that page. Only CC0 or public domain.");
            // the licence read on the page counts for the file only when the page offers that file (the rule of the server): a CC0 page of one sound must not release another
            if (!SampleLicence.Links(body, landed, file))   // the page that was read, after redirects
            {
                throw new ArgumentException("That page does not link this file, so its licence may be of another sound. Give the file that the page offers.");
            }
            (byte[] data, _) = await ReadAsync(http, file, AssistantWorkspace.MaxFetchedBytes).ConfigureAwait(false);
            if (data.Length < 512) throw new ArgumentException("The file is empty or not audio.");

            string saved = SampleLicence.FileName(title.Trim().Length > 0 ? title : Path.GetFileNameWithoutExtension(file.AbsolutePath), extension);
            string relative = AssistantWorkspace.FetchedFolder + saved;
            string target = InCopy(relative);
            if (File.Exists(target)) throw new ArgumentException($"'{relative}' exists already; give another title.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            await File.WriteAllBytesAsync(target, data).ConfigureAwait(false);
            string date = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string note = $"# Source\n\n- File: {saved}\n- Page: {page}\n- File address: {file}\n- Licence: {name} ({evidence})\n- Fetched: {date} by AMPLE\n";
            // security-ok: a new note beside a fetched file (refused above when the file exists)
            await File.WriteAllTextAsync(InCopy(relative + ".source.md"), note, new UTF8Encoding(false)).ConfigureAwait(false);
            return $"Fetched a {name} sample to {relative} ({(data.Length / 1024) + 1} KB). A song names it with that path.";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or RegexMatchTimeoutException)
        {
            throw new ArgumentException("The sample could not be fetched: " + exception.Message);
        }
    }

    // at most `limit` bytes, and only when the answer still comes from one of the sample sites after its redirects
    private static async Task<(byte[] Data, Uri Landed)> ReadAsync(HttpClient http, Uri address, int limit)
    {
        using HttpResponseMessage response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.RequestMessage?.RequestUri is not { } landed || !SampleLicence.AllowedHost(landed))
        {
            throw new ArgumentException($"{address.Host} did not give the file ({(int)response.StatusCode}) or it moved to another site.");
        }

        using CancellationTokenSource slow = new(TimeSpan.FromSeconds(60));
        await using Stream source = await response.Content.ReadAsStreamAsync(slow.Token).ConfigureAwait(false);
        using MemoryStream bytes = new();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(chunk, slow.Token).ConfigureAwait(false)) > 0)
        {
            bytes.Write(chunk, 0, read);
            if (bytes.Length > limit) throw new ArgumentException("It is larger than allowed.");
        }

        return (bytes.ToArray(), landed);
    }
}
