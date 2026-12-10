using System.Reflection;

namespace Ample.Serendipity;

/// <summary>
/// What the native Windows Studio is called: AMPLE Serendipity, the Windows-only Studio. One place for the name, so a window, a dialog and the About window say the same.
/// It has no version line of its own: it carries the version of AMPLE (<see cref="AmpleVersion"/>, the one the installer carries) and the same stage as AMPLE (beta).
/// </summary>
public static class Product
{
    /// <summary>The name of the program, the large word where the name is shown in two sizes.</summary>
    public const string Name = "Serendipity";

    /// <summary>The brand in front of the name, the small word where the name is shown in two sizes.</summary>
    public const string Brand = "AMPLE";

    /// <summary>The full name: what a window, a dialog, the installer and the Start menu call the program.</summary>
    public const string Title = Brand + " " + Name;

    /// <summary>The stage of AMPLE, as the CLI shows it ("AMPLE x (beta, commit y)"): the program is beta exactly like AMPLE.</summary>
    public const string Stage = "beta";

    /// <summary>Gets the version of the program: the version of AMPLE this build belongs to.</summary>
    public static string Version => AmpleVersion;

    /// <summary>Gets the version of AMPLE this build belongs to (the Version of Directory.Build.props, the one the installer carries).</summary>
    public static string AmpleVersion { get; } = Metadata("AmpleVersion");

    /// <summary>Gets the title of the main window: the full name and the stage between brackets.</summary>
    public static string WindowTitle => $"{Title} ({Stage})";

    private static string Metadata(string key) =>
        typeof(Product).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "unknown";
}
