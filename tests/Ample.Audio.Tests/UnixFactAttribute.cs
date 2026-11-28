namespace Ample.Audio.Tests;

/// <summary>A test that needs symbolic links to files: those need administrator rights on Windows, so there it is reported as skipped (never passed without running).</summary>
public sealed class UnixFactAttribute : FactAttribute
{
    /// <summary>Initializes the attribute; on Windows the test is skipped with the reason.</summary>
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "symbolic links to files need administrator rights on Windows; this test runs on Linux and macOS";
    }
}
