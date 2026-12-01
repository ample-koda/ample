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

    /// <summary>Gets a value that says whether a page (or the metadata of an item) links a file: its file name appears on it, so the licence that was read belongs to that file.</summary>
    /// <param name="body">The page text or metadata.</param>
    /// <param name="file">The address of the file.</param>
    /// <returns>True when the page names the file.</returns>
    public static bool Links(string body, Uri file)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(file);
        string name = file.Segments.Length == 0 ? string.Empty : file.Segments[^1];
        if (name.Length < 3 || name.EndsWith('/')) return false;
        return HasToken(body, name) || HasToken(body, Uri.UnescapeDataString(name));
    }

    // the name counts only as a whole token: "k.wav" is not in "kick.wav" and "kick.wav" is not in "not-kick.wav"
    private static bool HasToken(string body, string name)
    {
        for (int at = body.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0; at = body.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            int end = at + name.Length;
            bool before = at == 0 || !InName(body[at - 1]) || (at >= 3 && body[at - 3] == '%' && body[at - 2] == '2' && (body[at - 1] is 'F' or 'f'));   // an encoded slash may stand before it
            bool after = end >= body.Length || !InName(body[end]) || (body[end] == '.' && (end + 1 >= body.Length || !char.IsLetterOrDigit(body[end + 1])));   // a full stop that ends a sentence
            if (before && after) return true;
        }

        return false;
    }

    private static bool InName(char c) => char.IsLetterOrDigit(c) || c is '.' or '_' or '-' or '%';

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
}
