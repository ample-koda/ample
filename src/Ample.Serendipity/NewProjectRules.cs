using System.IO;

namespace Ample.Serendipity;

/// <summary>M1: where a new project goes, and how old a recent project is (no window).</summary>
public static class NewProjectRules
{
    /// <summary>Makes the folder of a new project: a folder with the typed name inside the parent the person chose.</summary>
    /// <param name="parent">The parent folder (from the folder dialog).</param>
    /// <param name="name">The name that was typed (one segment).</param>
    /// <param name="exists">Whether a path exists already.</param>
    /// <returns>The full path and null, or null and what is wrong.</returns>
    public static (string? Path, string? Problem) Target(string? parent, string? name, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        if (string.IsNullOrWhiteSpace(parent) || !System.IO.Path.IsPathRooted(parent)) return (null, "Choose a folder for the project first.");
        if (ProjectPathRules.NameProblem(name) is { } problem) return (null, problem);
        // security-ok: the name is one checked segment (no separator, no "..") joined to the folder the person chose
        string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(parent, name!));
        string folder = System.IO.Path.GetDirectoryName(full) ?? string.Empty;
        string chosen = System.IO.Path.GetFullPath(parent).TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        if (!string.Equals(folder, chosen, StringComparison.OrdinalIgnoreCase))
            return (null, "A project name is one folder name.");
        return exists(full) ? (null, $"There is already something called {name} in that folder.") : (full, null);
    }

    /// <summary>Says how long ago something was, in the words of a menu.</summary>
    /// <param name="age">How long ago.</param>
    /// <returns>For example "today", "3 days ago", "2 months ago".</returns>
    public static string AgeText(TimeSpan age)
    {
        if (age < TimeSpan.Zero) return "just now";
        if (age.TotalHours < 24) return "today";
        if (age.TotalDays < 2) return "yesterday";
        if (age.TotalDays < 60) return (int)age.TotalDays + " days ago";
        if (age.TotalDays < 730) return (int)(age.TotalDays / 30) + " months ago";
        return (int)(age.TotalDays / 365) + " years ago";
    }

    /// <summary>Describes a recent project for its tooltip: the folder and when its project folder last changed.</summary>
    /// <param name="folder">The project folder.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The text.</returns>
    public static string Describe(string folder, DateTime now)
    {
        string shown = UserFolderText.Shown(folder);
        try
        {
            string ample = System.IO.Path.Combine(folder, ".ample");
            if (!Directory.Exists(ample)) return shown;
            return shown + Environment.NewLine + "Last changed " + AgeText(now - Directory.GetLastWriteTime(ample));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return shown;
        }
    }
}
