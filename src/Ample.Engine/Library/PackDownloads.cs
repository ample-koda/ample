using Ample.Audio.IO;

namespace Ample.Engine.Library;

/// <summary>A sound pack of AMPLE's own list, as a window shows it before anything is fetched.</summary>
/// <param name="Id">The name of the pack.</param>
/// <param name="Title">The name people read.</param>
/// <param name="Description">What it holds.</param>
/// <param name="Bytes">The size of the download.</param>
/// <param name="LicenseLabel">The short label of the licence ("CC0", "Free to use", "Credit needed").</param>
/// <param name="License">The licence as the source states it.</param>
/// <param name="Author">Who made the recordings.</param>
/// <param name="CreditRequired">Whether a song made with it must credit the author.</param>
/// <param name="Here">Whether a pack folder of this computer has it.</param>
/// <param name="Outdated">Whether AMPLE installed it from an older download than the one on its list.</param>
public sealed record PackOffer(
    string Id, string Title, string Description, long Bytes, string LicenseLabel, string License, string Author, bool CreditRequired, bool Here, bool Outdated);

/// <summary>
/// The sound packs of AMPLE's own list for the windows (Tools &gt; Sound packs of the Studio, the card of the Studio page): what there is, and fetching one. It is the download of
/// <c>ample packs install</c>: the address, the size limit and the SHA-256 come from this program, never from a song or a request.
/// </summary>
public static class PackDownloads
{
    /// <summary>Lists the packs with what is on this computer.</summary>
    /// <param name="home">The AMPLE home.</param>
    /// <param name="ampleRoot">The AMPLE folder, or null.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The packs, in the order of the list.</returns>
    public static IReadOnlyList<PackOffer> List(string home, string? ampleRoot, string projectRoot)
    {
        ArgumentException.ThrowIfNullOrEmpty(home);
        IReadOnlyList<string> folders = AmpleHome.PackFolders(home, ampleRoot, projectRoot);
        return
        [
            .. SamplePacks.Catalog.Select(p => new PackOffer(
                p.Id, p.Title, p.Description, p.Bytes, p.LicenseLabel, p.License, p.Author, p.CreditRequired, PackNeeds.IsHere(p.Id, folders), SamplePacks.IsOutdated(home, p))),
        ];
    }

    /// <summary>Fetches one pack of the list, checks its size and SHA-256 and unpacks it into the audio-packs folder of the home. One that is there already is kept.</summary>
    /// <param name="pack">The name of the pack; another name than one of the list is refused.</param>
    /// <param name="home">The AMPLE home.</param>
    /// <param name="progress">Told what happens: the percent (or -1) and a text.</param>
    /// <param name="cancellationToken">Stops it; nothing half-done is kept.</param>
    /// <returns>Why it was not installed, or null.</returns>
    public static Task<string?> InstallAsync(string pack, string home, Action<int, string> progress, CancellationToken cancellationToken) =>
        SamplePacks.InstallOneOfListAsync(pack, home, progress, cancellationToken);

    /// <summary>Removes one pack of the list from the audio-packs folder of the home; a folder that is a link is left alone.</summary>
    /// <param name="pack">The name of the pack.</param>
    /// <param name="home">The AMPLE home.</param>
    /// <returns>Why it was not removed, or null (also when it was not there).</returns>
    public static string? Remove(string pack, string home)
    {
        using StringWriter said = new(System.Globalization.CultureInfo.InvariantCulture);
        return SamplePacks.Remove(said, home, pack) == 0 ? null : said.ToString().Trim();
    }
}
