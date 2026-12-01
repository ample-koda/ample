namespace Ample.Docs;

/// <summary>
/// The files a tree marks as not shipped: the lines that start with "!" in <c>release-paths.txt</c>, when the tree has that file. Generated help leaves them out, so
/// it is the same in every tree. One rule for the help and <c>tools/gen-live-coverage.mjs</c>.
/// </summary>
public static class ShippedFiles
{
    /// <summary>Whether a file of the tree is shipped.</summary>
    /// <param name="root">The AMPLE folder.</param>
    /// <param name="relative">The path from that folder, with forward slashes.</param>
    /// <returns>False when a "!" line names the file or a folder above it.</returns>
    public static bool IsShipped(SpecRoot root, string relative)
    {
        ArgumentNullException.ThrowIfNull(root);
        string list = root.Combine("release-paths.txt");
        if (!File.Exists(list)) return true;
        foreach (string raw in File.ReadLines(list))
        {
            string line = raw.Trim();
            if (!line.StartsWith('!')) continue;
            string path = line[1..];
            if (path.EndsWith('/') ? relative.StartsWith(path, StringComparison.Ordinal) : relative == path) return false;
        }

        return true;
    }
}
