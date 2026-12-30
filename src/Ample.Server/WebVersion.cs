using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Microsoft.AspNetCore.Http;

namespace Ample.Server;

/// <summary>
/// The version of the files of the page, made from their content. The page names it in every address (<c>/v/{version}/app/main.js?v={version}</c>), and a module finds the modules
/// it imports beside itself, so all of them carry it: after an update no browser and no proxy can still have an old file under the new address, and within a version nothing is asked twice.
/// </summary>
internal sealed partial class WebVersion(string web)
{
    /// <summary>The folders whose files have an address with the version. The files of Remix keep their own addresses.</summary>
    internal static readonly string[] Folders = ["app", "lib", "styles", "codemirror", "vendor", "assets"];

    private static readonly TimeSpan LooksAgainAfter = TimeSpan.FromSeconds(1);
    private readonly Lock gate = new();
    private string id = string.Empty;
    private long lookedAt;
    private (string Id, DateTime Written, string Html) page;

    /// <summary>Gets the version now. A changed file (someone works on the page while the server runs) is seen after a second.</summary>
    internal string Id
    {
        get
        {
            lock (gate)
            {
                if (id.Length > 0 && Environment.TickCount64 - lookedAt < LooksAgainAfter.TotalMilliseconds) return id;
                StringBuilder all = new();
                foreach (string file in Files()) all.Append(Path.GetRelativePath(web, file).Replace('\\', '/')).Append(' ').Append(HashOf(file)).Append('\n');
                id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all.ToString())))[..16];
                lookedAt = Environment.TickCount64;
                return id;
            }
        }
    }

    /// <summary>The page with the version in its addresses, and the map that sends an import of <c>/app/</c> to the same address.</summary>
    /// <returns>The HTML, or null when there is no page.</returns>
    internal string? Page()
    {
        string file = Path.Combine(web, "index.html"), now = Id;
        if (!File.Exists(file)) return null;
        DateTime written = File.GetLastWriteTimeUtc(file);
        lock (gate)
        {
            if (page.Id == now && page.Written == written) return page.Html;
            string html = Address().Replace(File.ReadAllText(file), m => $"{m.Groups[1].Value}/v/{now}/{m.Groups[2].Value}?v={now}\"");
            string map = string.Join(',', Folders.Select(f => $"\"/{f}/\":\"/v/{now}/{f}/\""));
            string main = $"\"/v/{now}/app/main.js\":\"/v/{now}/app/main.js?v={now}\",\"/app/main.js\":\"/v/{now}/app/main.js?v={now}\"";
            string head = $"<meta name=\"ample-version\" content=\"{now}\">\n<script type=\"importmap\">{{\"imports\":{{{main},{map}}}}}</script>\n";
            int at = html.IndexOf("<script", StringComparison.Ordinal);   // before the first script: a map that comes after a module counts for nothing
            page = (now, written, at < 0 ? html : html.Insert(at, head));
            return page.Html;
        }
    }

    /// <summary>The address without its version, or null when it is no address with a version of a folder of the page.</summary>
    /// <param name="path">The path of a request.</param>
    /// <param name="version">The version it names.</param>
    internal static string? Plain(string? path, out string version)
    {
        Match m = Versioned().Match(path ?? string.Empty);
        version = m.Success ? m.Groups[1].Value : string.Empty;
        return m.Success && !path!.Contains("..", StringComparison.Ordinal) ? m.Groups[2].Value : null;
    }

    /// <summary>Answers the page, and takes the version out of the address of a file before the static files look for it.</summary>
    /// <param name="context">The request.</param>
    /// <param name="next">What comes after.</param>
    /// <returns>A task.</returns>
    internal async Task Serve(HttpContext context, Func<Task> next)
    {
        HttpRequest request = context.Request;
        bool reads = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);
        if (reads && request.Path.Value is "/" or "/index.html" && Page() is { } html)
        {
            context.Response.ContentType = "text/html; charset=utf-8";
            byte[] bytes = Encoding.UTF8.GetBytes(html);
            context.Response.ContentLength = bytes.Length;
            if (HttpMethods.IsGet(request.Method)) await context.Response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
            return;
        }

        if (reads && Plain(request.Path.Value, out string asked) is { } plain)
        {
            request.Path = plain;
            // a page of before the update asks for its own version, which is gone: it gets the file of now, and nobody keeps that under the old address
            if (asked == Id)
            {
                context.Response.OnStarting(() =>
                {
                    if (context.Response.StatusCode is 200 or 206 or 304) context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
                    return Task.CompletedTask;
                });
            }
        }

        await next().ConfigureAwait(false);
    }

    private IEnumerable<string> Files() => Folders.Select(f => Path.Combine(web, f)).Where(Directory.Exists)
        .SelectMany(f => Directory.EnumerateFiles(f, "*", SearchOption.AllDirectories))
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}test{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal);

    // a file that is being written or taken away while we look: another version, and the next look is right again
    private static string HashOf(string file)
    {
        try { return FileHashCache.Sha256Hex(file); }
        catch (IOException) { return "busy"; }
        catch (UnauthorizedAccessException) { return "busy"; }
    }

    [GeneratedRegex(@"^/v/([0-9a-f]{16})(/(?:app|lib|styles|codemirror|vendor|assets)/.+)\z", RegexOptions.CultureInvariant)]
    private static partial Regex Versioned();

    [GeneratedRegex(@"(\s(?:src|href)="")/?((?:app|lib|styles|codemirror|vendor|assets)/[^""?#]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex Address();
}
