using System.Globalization;
using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>What the person chose when the name of a copied file is taken (the web's upload choice, spec <c>file-picker</c>).</summary>
public enum CopyChoice
{
    /// <summary>Replace the file that has the name.</summary>
    Overwrite,

    /// <summary>Keep the file that has the name and copy under a free name with the time in it.</summary>
    KeepBoth,

    /// <summary>Copy nothing.</summary>
    Cancel,
}

/// <summary>Where a file from outside is copied: its project path, the full path it resolves to, and whether a file already has that name.</summary>
/// <param name="Relative">The project path (forward slashes).</param>
/// <param name="Full">The full path, resolved with <see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/>.</param>
/// <param name="Taken">Whether a file has that name already.</param>
public sealed record CopyPlan(string Relative, string Full, bool Taken);

/// <summary>
/// The copy of a file from outside the project that the file picker of a parameter makes (plan F1, remark Z7): the upload folder of its kind under a safe name;
/// when the name is taken the person chooses, as on the web, between overwrite and keep both (a free name with the time in it, then -2, -3, ...).
/// Every place is resolved with <see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/> (no "..", no absolute part, no link
/// that leads out) and checked again where the file is written; no text from outside is joined onto a folder.
/// </summary>
public static class FilePickerCopy
{
    private const int MaxTries = 1000;

    /// <summary>
    /// The place a file named <paramref name="fileName"/> of kind <paramref name="kind"/> is copied to, or null when it may not be copied (another kind's
    /// extension, a place outside the project, a folder of that name).
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="kind">The kind of the file.</param>
    /// <param name="fileName">The name of the file outside (only its last part counts).</param>
    /// <param name="folder">
    /// The project path of the folder the person chose (B7; "" is the project folder), or null for the upload folder of the kind. It goes through the same
    /// resolve as the name: a folder that leaves the project, is private or passes a link gives null.
    /// </param>
    public static CopyPlan? Plan(IFileSystem fs, string root, FileKindInfo kind, string fileName, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(kind);
        string name = Path.GetFileName(fileName ?? string.Empty);
        string ext = Path.GetExtension(name).ToLowerInvariant();
        if (!kind.Extensions.Contains(ext)) return null;
        string place = (folder ?? FileKinds.UploadFolder(kind)).Replace('\\', '/').Trim('/');
        string file = FileKinds.SafeStem(Path.GetFileNameWithoutExtension(name)) + ext;
        return At(fs, root, place.Length == 0 ? file : place + "/" + file);
    }

    /// <summary>
    /// The name keep both gives (the server's rule for an upload): the stem, a dash and the time as yyyyMMdd-HHmmss, and -2, -3, ... after it while that is taken too;
    /// null when no free place is found or the place is not inside the project.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="taken">The place whose name is taken.</param>
    /// <param name="utcNow">The time that goes into the name.</param>
    public static CopyPlan? KeepBoth(IFileSystem fs, string root, CopyPlan taken, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(taken);
        int slash = taken.Relative.LastIndexOf('/');
        string folder = slash < 0 ? string.Empty : taken.Relative[..(slash + 1)];
        string file = taken.Relative[(slash + 1)..];
        string ext = Path.GetExtension(file);
        string stem = Path.GetFileNameWithoutExtension(file) + "-" + utcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (int n = 1; n < MaxTries; n++)
        {
            string candidate = folder + (n == 1 ? stem : stem + "-" + n.ToString(CultureInfo.InvariantCulture)) + ext;
            if (At(fs, root, candidate) is not { } plan) return null;
            if (!plan.Taken) return plan;
        }

        return null;
    }

    /// <summary>Where the file goes after the choice: the plan itself when the name is free, the same place for overwrite, a free name for keep both, null for cancel.</summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="plan">The place of the file's own name.</param>
    /// <param name="choice">What the person chose (only asked when the name is taken).</param>
    /// <param name="utcNow">The time for a keep-both name.</param>
    public static CopyPlan? Destination(IFileSystem fs, string root, CopyPlan plan, CopyChoice choice, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.Taken) return plan;
        return choice switch
        {
            CopyChoice.Overwrite => plan,
            CopyChoice.KeepBoth => KeepBoth(fs, root, plan, utcNow),
            _ => null,
        };
    }

    /// <summary>
    /// Copies the file: resolves the place again right before the write (a link made in between is refused) and replaces a file only for overwrite; a keep-both or
    /// free name is never written over (a file that appeared in between gives an IOException).
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="source">The file outside.</param>
    /// <param name="destination">Where it goes.</param>
    /// <param name="overwrite">Whether the person chose overwrite.</param>
    /// <returns>The project path of the copy.</returns>
    public static string Copy(IFileSystem fs, string root, string source, CopyPlan destination, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (At(fs, root, destination.Relative) is not { } now || !string.Equals(now.Full, destination.Full, StringComparison.OrdinalIgnoreCase))
        {
            throw new IOException("The place to copy to is not inside the project.");
        }

        if (string.Equals(Path.GetFullPath(source), now.Full, StringComparison.OrdinalIgnoreCase)) throw new IOException("The file is already in that place.");
        Directory.CreateDirectory(Path.GetDirectoryName(now.Full)!);
        if (At(fs, root, destination.Relative) is null) throw new IOException("The place to copy to is not inside the project.");   // again, after the folder was made
        File.Copy(source, now.Full, overwrite && now.Taken);
        return destination.Relative;
    }

    /// <summary>
    /// The whole copy: the plan, the question when the name is taken (<paramref name="ask"/>, on the caller's thread), then the write off that thread.
    /// Gives the project path of the copy, or null with the reason (null reason: the person cancelled).
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="source">The file outside.</param>
    /// <param name="kind">Its kind.</param>
    /// <param name="ask">Asks the person what to do when the name is taken.</param>
    /// <param name="utcNow">The time for a keep-both name.</param>
    /// <param name="folder">The folder the person chose (project path), or null for the upload folder of the kind (<see cref="Plan"/>).</param>
    public static async Task<(string? Project, string? Problem)> CopyAsync(
        IFileSystem fs, string root, string source, FileKindInfo kind, Func<CopyPlan, CopyChoice> ask, DateTime utcNow, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(ask);
        string name = Path.GetFileName(source);
        if (Plan(fs, root, kind, name, folder) is not { } plan) return (null, $"{name} could not be copied into the project.");
        CopyChoice choice = plan.Taken ? ask(plan) : CopyChoice.KeepBoth;
        if (choice == CopyChoice.Cancel) return (null, null);
        if (Destination(fs, root, plan, choice, utcNow) is not { } target) return (null, $"{name} could not be copied into the project: no free name.");
        try
        {
            string project = await Task.Run(() => Copy(fs, root, source, target, choice == CopyChoice.Overwrite)).ConfigureAwait(true);
            return (project, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"{name} could not be copied into the project: {ex.Message}");
        }
    }

    /// <summary>The choice of an answer of the question (Overwrite, Keep both, Cancel; closing the window cancels).</summary>
    /// <param name="answer">The index of the answer.</param>
    public static CopyChoice ChoiceOf(int answer) => answer switch { 0 => CopyChoice.Overwrite, 1 => CopyChoice.KeepBoth, _ => CopyChoice.Cancel };

    /// <summary>The answers of the question, the safe one last.</summary>
    public static IReadOnlyList<string> Answers { get; } = ["Overwrite", "Keep both", "Cancel"];

    /// <summary>The question when the name is taken, in the words of the web.</summary>
    /// <param name="plan">The place whose name is taken.</param>
    /// <param name="existing">The size of the file that has the name.</param>
    /// <param name="newBytes">The size of the file outside.</param>
    public static string Question(CopyPlan plan, long existing, long newBytes)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return $"{plan.Relative} already exists ({existing:N0} bytes; the new file has {newBytes:N0} bytes). Overwrite it, or keep both (the copy gets the time in its name)?";
    }

    // the place of a project path, or null when it is not a plain place inside the project (escapes, a bad name, a link out, a folder)
    /// <summary>
    /// The place a file from outside goes when it is uploaded into a chosen folder of the project (G7, "Upload files…"): the folder, then a safe stem and the
    /// file's own extension; null when that place is not inside the project, is private, or is a folder. The folder is a project path the tree gave (never text
    /// from the file), and the place is resolved as every other copy.
    /// </summary>
    /// <param name="fs">The file system.</param>
    /// <param name="root">The project folder.</param>
    /// <param name="folder">The project path of the folder ("" for the project folder itself).</param>
    /// <param name="fileName">The name of the file outside (only its last part counts).</param>
    public static CopyPlan? PlanIn(IFileSystem fs, string root, string folder, string fileName)
    {
        string name = Path.GetFileName(fileName ?? string.Empty);
        string ext = Path.GetExtension(name).ToLowerInvariant();
        string stem = FileKinds.SafeStem(Path.GetFileNameWithoutExtension(name));
        if (stem.Length == 0 || ext.Length < 2) return null;
        string prefix = string.IsNullOrEmpty(folder) ? string.Empty : folder.Replace('\\', '/').TrimEnd('/') + "/";
        return At(fs, root, prefix + stem + ext);
    }

    private static CopyPlan? At(IFileSystem fs, string root, string relative)
    {
        string full;
        try
        {
            full = ProjectPath.Resolve(fs, root, relative);
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }

        if (FileKinds.ProjectPath(root, full) is null || ProjectPath.IsPrivate(relative) || Directory.Exists(full)) return null;
        return new CopyPlan(relative, full, File.Exists(full));
    }
}
