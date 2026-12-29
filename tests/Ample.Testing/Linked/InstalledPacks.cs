#pragma warning disable IDE0005 // the Studio tests have no implicit System.IO
using System.IO;
#pragma warning restore IDE0005
using System.Text.RegularExpressions;
using Ample.Audio.IO;

namespace Ample.Tests.Common;

/// <summary>
/// The audio packs a test reads from the library of this machine (AMPLE_HOME, or the user-level folder when it is not set). A test that needs one is reported as Skipped with
/// a reason that names the pack and how to get it, never as Passed without running (review rule 1). Linked only into the test projects that reference Ample.Audio.
/// </summary>
public static partial class InstalledPacks
{
    /// <summary>Gets the pack references in a text (<c>pack:free/unruly-drums/kit</c>, <c>pack:musescore-general</c>), once each, in order.</summary>
    /// <param name="text">The text of a song, a sequence or a component.</param>
    /// <returns>The references without the <c>pack:</c> prefix.</returns>
    public static IReadOnlyList<string> RefsIn(string text) =>
        [.. PackReference().Matches(text).Select(m => m.Groups[1].Value.TrimEnd('.', '/')).Distinct(StringComparer.Ordinal)];

    /// <summary>Gets the skip reason when a pack (a folder or a file of one) is not in any pack folder, or null when all are there.</summary>
    /// <param name="packs">The references, with or without <c>pack:</c> (free/tr-808/kit, musescore-general).</param>
    /// <returns>The reason, naming every missing pack and the command that installs it; null when nothing is missing.</returns>
    public static string? Missing(IEnumerable<string> packs)
    {
        IReadOnlyList<string> folders = AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, null);
        List<string> missing = [];
        foreach (string reference in packs)
        {
            string relative = Relative(reference.StartsWith("pack:", StringComparison.Ordinal) ? reference["pack:".Length..] : reference);
            string native = relative.Replace('/', Path.DirectorySeparatorChar);
            if (!folders.Any(f => File.Exists(Path.Combine(f, native)) || Directory.Exists(Path.Combine(f, native)))) missing.Add(relative);
        }

        if (missing.Count == 0) return null;
        string[] names = [.. missing.Select(NameOf).Distinct(StringComparer.Ordinal)];
        return $"needs the pack {string.Join(", ", missing)} in the library of this machine (searched {Path.Combine(AmpleHome.DefaultPath(), "audio-packs")}): "
            + $"run 'ample packs install {string.Join(' ', names)}', or set AMPLE_HOME to the library that has it";
    }

    /// <summary>Gets the skip reason for packs given by their references.</summary>
    /// <param name="packs">The references.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Missing(params string[] packs) => Missing((IEnumerable<string>)packs);

    private static string Relative(string reference) =>
        reference.Contains('/', StringComparison.Ordinal) ? reference : (reference == "musescore-general" ? "licensed/" : "free/") + reference;

    private static string NameOf(string relative)
    {
        string[] parts = relative.Split('/');
        return parts.Length > 1 ? parts[1] : parts[0];
    }

    [GeneratedRegex(@"pack:([A-Za-z0-9_./-]+)")]
    private static partial Regex PackReference();
}

/// <summary>A test that reads audio packs of this machine: Skipped with the reason where one is not installed.</summary>
/// <param name="packs">The pack references (free/tr-808/kit, musescore-general).</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PackFactAttribute(params string[] packs) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? InstalledPacks.Missing(packs); set => base.Skip = value; }
}
