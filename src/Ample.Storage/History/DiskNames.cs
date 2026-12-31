using System.Text;
using Ample.Storage.Projects;

namespace Ample.Storage.History;

/// <summary>
/// Whether two names are one file on the disk of a project. Linux tells <c>Song.amplet</c> from <c>song.amplet</c>, Windows and macOS mostly do not, macOS also takes
/// two ways to write an accent for one name, and each of them can be set up the other way for one folder. So the disk is asked, and only for names that could be
/// one file somewhere (<see cref="Fold"/>).
/// </summary>
internal static class DiskNames
{
    /// <summary>A form in which names that some disk takes for one file are equal: one way to write an accent, and no case.</summary>
    /// <param name="path">A project path.</param>
    /// <returns>The folded path.</returns>
    internal static string Fold(string path) => path.Normalize(NormalizationForm.FormC).ToUpperInvariant();

    /// <summary>Asks the disk whether two project paths are one file there, with a file that is made and removed in <c>.ample</c>.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="a">A project path.</param>
    /// <param name="b">Another one, equal to the first after <see cref="Fold"/>.</param>
    /// <returns>True when the disk cannot hold both.</returns>
    internal static bool OneFile(string root, string a, string b)
    {
        string[] first = a.Split('/'), second = b.Split('/');
        if (first.Length != second.Length) return false;
        for (int i = 0; i < first.Length; i++)
        {
            if (first[i] != second[i] && OneName(root, first[i], second[i])) return true;   // the first part that differs decides: the parts after it lie in one folder then
            if (first[i] != second[i]) return false;
        }

        return true;
    }

    private static bool OneName(string root, string a, string b)
    {
        // where the disk cannot be asked, the answer is the one that is usual for the system
        bool usual = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
        if (!Plain(a) || !Plain(b)) return usual;
        string folder = Path.Combine(root, ProjectLayout.AmpleFolder, "names-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            // security-ok: a and b are single names (Plain: no separator, no drive, not . or ..), in a folder that was just made for them
            File.WriteAllBytes(Path.Combine(folder, a), []);
            return File.Exists(Path.Combine(folder, b));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return usual;
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // an empty folder in .ample is left behind; the answer stands
            }
        }
    }

    private static bool Plain(string name) =>
        name.Length is > 0 and < 200 && name is not ("." or "..") && name.IndexOfAny(['/', '\\', ':', '\0']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
