using System.Reflection;

namespace Ample.Stairway;

/// <summary>
/// What the native Windows Studio is called: Stairway, the Windows-only Studio (owner decision 2026-11-30). One place for the name, so a window, a dialog and the About
/// window say the same. Its own version line (<see cref="Version"/>) runs apart from the version of AMPLE (<see cref="AmpleVersion"/>), which the installer carries.
/// </summary>
public static class Product
{
    /// <summary>The code name.</summary>
    public const string Name = "Stairway";

    /// <summary>What a window or a dialog calls the program.</summary>
    public const string Title = "AMPLE Stairway";

    /// <summary>Gets the version of Stairway (SemVer: 0.1.0-alpha.N, then 0.1.0-beta.N, then 0.1.0). It is written once, as StairwayVersion in Ample.Stairway.csproj.</summary>
    public static string Version { get; } = Metadata("StairwayVersion");

    /// <summary>Gets the version of AMPLE this build belongs to (the Version of Directory.Build.props, the one the installer carries).</summary>
    public static string AmpleVersion { get; } = Metadata("AmpleVersion");

    /// <summary>Gets the stage of the releases that the version names (alpha, beta); empty for a release without a pre-release label.</summary>
    public static string Stage => StageOf(Version);

    /// <summary>Gets the title of the main window.</summary>
    public static string WindowTitle => WindowTitleOf(Version);

    /// <summary>The stage a version names: the first word of its pre-release label.</summary>
    /// <param name="version">A SemVer version.</param>
    /// <returns>"alpha" for 0.1.0-alpha.1, "beta" for 0.1.0-beta.2, empty for 0.1.0.</returns>
    public static string StageOf(string version)
    {
        ArgumentNullException.ThrowIfNull(version);
        string withoutBuild = version.Split('+')[0];   // build metadata (after +) may hold a hyphen and is not a pre-release label
        int dash = withoutBuild.IndexOf('-', StringComparison.Ordinal);
        return dash < 0 ? string.Empty : withoutBuild[(dash + 1)..].Split('.')[0];
    }

    /// <summary>The title of the main window for a version: the product title and, between brackets, the stage when there is one.</summary>
    /// <param name="version">The version of Stairway.</param>
    /// <returns>The title.</returns>
    public static string WindowTitleOf(string version) => StageOf(version) is { Length: > 0 } stage ? $"{Title} ({stage})" : Title;

    private static string Metadata(string key) =>
        typeof(Product).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "unknown";
}
