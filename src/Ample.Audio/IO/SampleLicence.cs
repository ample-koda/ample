using System.Text.RegularExpressions;

namespace Ample.Audio.IO;

/// <summary>What a page has to show before a sample is fetched from it: a CC0 or public-domain licence, on a host that is known for it.</summary>
public static partial class SampleLicence
{
    private static readonly string[] Hosts = ["freesound.org", "archive.org", "opengameart.org"];
    private static readonly string[] Extensions = [".wav", ".mp3", ".ogg", ".flac", ".aif", ".aiff"];

    /// <summary>Gets a value that says whether an address is on one of the hosts a sample may come from (the host or one of its subdomains, over https, without a password).</summary>
    /// <param name="uri">The address.</param>
    /// <returns>True when it is allowed.</returns>
    public static bool AllowedHost(Uri uri) => uri.Scheme == "https" && string.IsNullOrEmpty(uri.UserInfo) && Hosts.Any(h
        => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));

    /// <summary>Gets the extension of an audio file that can be brought in (empty when the address is not one).</summary>
    /// <param name="uri">The address of the file.</param>
    /// <returns>The extension with its dot, lower case, or an empty string.</returns>
    public static string AudioExtension(Uri uri) => Extensions.FirstOrDefault(e => uri.AbsolutePath.EndsWith(e, StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

    /// <summary>
    /// Reads the licence from the text of a page (or from the metadata of an Internet Archive item): CC0 or a public-domain mark counts, and only when no other Creative Commons licence
    /// (by, by-nc, by-sa …) is named on the same page, so a page with several sounds of several licences is never taken for CC0.
    /// </summary>
    /// <param name="body">The page text or metadata.</param>
    /// <returns>Whether it is CC0 or public domain, its name and the address that showed it.</returns>
    public static (bool Ok, string Licence, string Evidence) Check(string body)
    {
        string text = body.Replace("\\/", "/", StringComparison.Ordinal);
        Match zero = Zero().Match(text), mark = Mark().Match(text);
        if (OtherLicence().IsMatch(text) || !(zero.Success || mark.Success))
        {
            return (false, OtherLicence().IsMatch(text) ? "another Creative Commons licence" : "no CC0 or public-domain licence found", string.Empty);
        }

        return zero.Success ? (true, "CC0 1.0", "https://creativecommons.org/publicdomain/zero/1.0/") : (true, "Public Domain Mark 1.0", "https://creativecommons.org/publicdomain/mark/1.0/");
    }

    /// <summary>
    /// Reads a licence page as text, at most <paramref name="limit"/> bytes, counting what really arrives: a server that names no length (or a wrong one)
    /// cannot make the whole page land in memory. What is past the limit is not read.
    /// </summary>
    /// <param name="page">The body of the response.</param>
    /// <param name="limit">The most bytes that are read.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The text of the bytes that were read (UTF-8).</returns>
    public static async Task<string> ReadPageAsync(Stream page, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        byte[] buffer = new byte[limit];
        int got = 0;
        while (got < limit)
        {
            int read = await page.ReadAsync(buffer.AsMemory(got, limit - got), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            got += read;
        }

        return System.Text.Encoding.UTF8.GetString(buffer, 0, got);
    }

    /// <summary>
    /// Gets a value that says whether the licence page is the page of the file, so the licence that was read belongs to that file (issue #1827; review of #2019). Each
    /// of the three hosts has its own rule, and any other page links nothing (an unknown tie is never a licence):
    /// <list type="bullet">
    /// <item>archive.org: the metadata of an item (<c>/metadata/&lt;id&gt;</c>) links a file of that item that its file list names; the details page of an item
    /// (<c>/details/&lt;id&gt;</c>) links a file of that item that it shows. A file of another item never counts.</item>
    /// <item>freesound.org: the page of one sound (<c>/people/&lt;user&gt;/sounds/&lt;id&gt;/</c> or <c>/s/&lt;id&gt;/</c>) links a file of that sound (its name starts with
    /// <c>&lt;id&gt;_</c>, as the previews and downloads are named, or its path holds <c>/sounds/&lt;id&gt;/</c>) that the page shows.</item>
    /// <item>opengameart.org: the page of an entry (<c>/content/&lt;name&gt;</c>) links a file listed in its own "File(s)" field, not one in a comment.</item>
    /// </list>
    /// "Shows" means one of its addresses (a quoted attribute value, relative to the page, or a whole https address in its text or scripts) is the file: the same host,
    /// port and path (percent escapes of reserved characters such as <c>%2F</c> stay apart), and the same query when the file address has one.
    /// </summary>
    /// <param name="body">The page text or metadata.</param>
    /// <param name="page">The address the page was read from (after redirects).</param>
    /// <param name="file">The address of the file.</param>
    /// <returns>True when the page links the file.</returns>
    public static bool Links(string body, Uri page, Uri file)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(file);
        if (!file.IsAbsoluteUri || file.Scheme != "https" || !page.IsAbsoluteUri || page.Scheme != "https") return false;
        string[] at = page.AbsolutePath.Split('/');
        if (IsArchive(page.Host))
        {
            if (at.Length < 3 || Uri.UnescapeDataString(at[2]) is not { Length: > 0 } id || ArchiveName(file, id) is not { } name) return false;
            return at[1] switch
            {
                "metadata" => MetadataLists(body, name),
                "details" => Shows(body, page, file),
                _ => false,
            };
        }

        if (OnHost(page.Host, "freesound.org"))
        {
            string? sound = at.Length >= 5 && at[1] == "people" && at[3] == "sounds" ? at[4] : at.Length >= 3 && at[1] == "s" ? at[2] : null;
            return sound is { Length: > 0 } && sound.All(char.IsAsciiDigit) && OnHost(file.Host, "freesound.org") && OfSound(file, sound) && Shows(body, page, file);
        }

        if (OnHost(page.Host, "opengameart.org"))
        {
            return at.Length >= 3 && at[1] == "content" && FilesField(body) is { } field && Shows(field, page, file);
        }

        return false;
    }

    private static bool OnHost(string host, string name) => host.Equals(name, StringComparison.OrdinalIgnoreCase) || host.EndsWith("." + name, StringComparison.OrdinalIgnoreCase);

    private static bool IsArchive(string host) => OnHost(host, "archive.org");

    // a file of the freesound sound <id>: previews and downloads are named "<id>_..." ("<id>_<user>-hq.mp3", "<id>__<user>__<name>.wav")
    private static bool OfSound(Uri file, string id)
    {
        string[] parts = file.AbsolutePath.Split('/');
        string last = Uri.UnescapeDataString(parts[^1]);
        if (last.StartsWith(id + "_", StringComparison.Ordinal)) return true;
        for (int i = 1; i + 1 < parts.Length; i++)
        {
            if (parts[i] == "sounds" && parts[i + 1] == id) return true;
        }

        return false;
    }

    // the "File(s)" field of an opengameart entry (Drupal: field-name-field-art-files), up to the next field; null when the page has none
    private static string? FilesField(string body)
    {
        int start = body.IndexOf("field-name-field-art-files", StringComparison.Ordinal);
        if (start < 0) return null;
        int end = body.IndexOf("field-name-", start + "field-name-field-art-files".Length, StringComparison.Ordinal);
        return body[start..(end < 0 ? body.Length : end)];
    }

    private static bool Shows(string body, Uri page, Uri file)
    {
        string text = body.Replace("\\/", "/", StringComparison.Ordinal);
        foreach (Match m in Address().Matches(text))
        {
            string value = System.Net.WebUtility.HtmlDecode(m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["a"].Success ? m.Groups["a"].Value : m.Groups["u"].Value).Trim();
            if (value.Length > 0 && Uri.TryCreate(page, value, out Uri? link) && Same(link, file)) return true;
        }

        return false;
    }

    private static bool Same(Uri a, Uri b) => a.Scheme == "https" && b.Scheme == "https" && string.IsNullOrEmpty(a.UserInfo)
        && a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase) && a.Port == b.Port
        && string.Equals(PathKey(a.AbsolutePath), PathKey(b.AbsolutePath), StringComparison.Ordinal)
        && (string.IsNullOrEmpty(b.Query) || string.Equals(a.Query, b.Query, StringComparison.Ordinal));

    // a path with its escapes made comparable: an escaped character that has no meaning in a path is decoded, an escaped reserved one (%2F, %3F ...) stays escaped
    private static string PathKey(string path)
    {
        System.Text.StringBuilder key = new(path.Length);
        for (int i = 0; i < path.Length; i++)
        {
            if (path[i] == '%' && i + 2 < path.Length && Uri.IsHexDigit(path[i + 1]) && Uri.IsHexDigit(path[i + 2]))
            {
                char c = (char)Convert.ToInt32(path.Substring(i + 1, 2), 16);
                if ("/?#[]@!$&'()*+,;=%".Contains(c) || c < 0x20) key.Append('%').Append(char.ToUpperInvariant(path[i + 1])).Append(char.ToUpperInvariant(path[i + 2]));
                else key.Append(c);
                i += 2;
            }
            else
            {
                key.Append(path[i]);
            }
        }

        return key.ToString();
    }

    // the name of a file of the item <id>: /download/<id>/<name> or /<n>/items/<id>/<name>, on archive.org or one of its servers
    private static string? ArchiveName(Uri file, string id)
    {
        if (!IsArchive(file.Host)) return null;
        string[] parts = file.AbsolutePath.Split('/');
        int at = parts.Length > 3 && parts[1] == "download" ? 2 : parts.Length > 4 && parts[2] == "items" && parts[1].All(char.IsAsciiDigit) ? 3 : -1;
        if (at < 0 || Uri.UnescapeDataString(parts[at]) != id) return null;
        string name = string.Join('/', parts[(at + 1)..].Select(Uri.UnescapeDataString));
        return name.Length == 0 || name.EndsWith('/') ? null : name;
    }

    private static bool MetadataLists(string metadata, string name)
    {
        try
        {
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(metadata);
            return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object && doc.RootElement.TryGetProperty("files", out System.Text.Json.JsonElement files)
                && files.ValueKind == System.Text.Json.JsonValueKind.Array
                && files.EnumerateArray().Any(f => f.ValueKind == System.Text.Json.JsonValueKind.Object && f.TryGetProperty("name", out System.Text.Json.JsonElement n)
                    && n.ValueKind == System.Text.Json.JsonValueKind.String && n.GetString() == name);
        }
        catch (System.Text.Json.JsonException)
        {
            return false;   // metadata that is not whole JSON (cut at the read limit) names no file
        }
    }

    /// <summary>Gets a file name for a fetched sample: the title, lower case letters and digits, with the extension.</summary>
    /// <param name="title">The title the AI gave.</param>
    /// <param name="extension">The extension with its dot.</param>
    /// <returns>A name without any path.</returns>
    public static string FileName(string title, string extension)
    {
        string slug = Regex.Replace(title.ToLowerInvariant(), "[^a-z0-9]+", "-", RegexOptions.None, TimeSpan.FromSeconds(1)).Trim('-');
        return (slug.Length == 0 ? "sample" : slug[..Math.Min(slug.Length, 40)]) + extension;
    }

    [GeneratedRegex(@"creativecommons\.org/publicdomain/zero/1\.0", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Zero();

    [GeneratedRegex(@"creativecommons\.org/publicdomain/mark/1\.0", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Mark();

    [GeneratedRegex(@"creativecommons\.org/licenses/", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex OtherLicence();

    // an attribute value (quoted) or a whole https address in the text
    [GeneratedRegex(@"[\s""'][\w:.-]+\s*=\s*(?:""(?<q>[^""]*)""|'(?<a>[^']*)')|(?<u>https://[^\s""'<>()\\]+)", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 2000)]
    private static partial Regex Address();
}
