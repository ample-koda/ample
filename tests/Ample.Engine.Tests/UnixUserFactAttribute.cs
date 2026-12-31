namespace Ample.Core.Tests;

/// <summary>A test that takes a right away from a file: root reads and writes it all the same, and Windows has no such rights, so there it is reported as skipped.</summary>
public sealed class UnixUserFactAttribute : FactAttribute
{
    /// <summary>Initializes the attribute; the reason names what is missing.</summary>
    public UnixUserFactAttribute()
    {
        if (OperatingSystem.IsWindows()) Skip = "a file without the right to read it is made with a Unix mode; this test runs on Linux and macOS";
        else if (Environment.IsPrivilegedProcess) Skip = "root can read a file without the right to read it (run the tests as another user)";
    }
}
