using System.Text.RegularExpressions;

namespace Ample.Audio.IO;

/// <summary>What a page has to show before a sample is fetched from it: a CC0 or public-domain licence, on a host that is known for it.</summary>
public static partial class SampleLicence
{
    private static readonly string[] Hosts = ["freesound.org", "archive.org", "opengameart.org"];
    private static readonly string[] Extensions = [".wav", ".mp3", ".ogg", ".flac", ".aif", ".aiff"];

    /// <summary>Gets a value that says whether an address is on one of the hosts a sample may come from (the host or one of its subdomains, over http or https, without a password).</summary>
    /// <param name="uri">The address.</param>
    /// <returns>True when it is allowed.</returns>
    public static bool AllowedHost(Uri uri) => uri.Scheme is "http" or "https" && string.IsNullOrEmpty(uri.UserInfo) && Hosts.Any(h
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
