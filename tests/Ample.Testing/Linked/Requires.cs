#nullable enable
using System.Diagnostics;

namespace Ample.Tests.Common;

/// <summary>
/// Prerequisites of tests that cannot run on every machine (#2523). A test that needs one of them is reported as Skipped with the reason, never as
/// Passed without running (review rule 1: no early <c>return</c> in a test; the guard is tools/check-test-patterns.mjs). Linked into every test
/// project by tests/Directory.Build.props.
/// </summary>
public static class Requires
{
    private static readonly Lazy<bool> PwshHere = new(() => CanStart("pwsh", "-NoProfile", "-NonInteractive", "-Command", "exit 0"));
    private static readonly Lazy<bool> FfmpegHere = new(() => CanStart(Environment.GetEnvironmentVariable("AMPLE_FFMPEG") ?? "ffmpeg", "-version"));

    /// <summary>Gets the reason a test that needs ffmpeg is skipped here, or null when ffmpeg can be started.</summary>
    public static string? Ffmpeg => FfmpegHere.Value ? null : "ffmpeg is not on this machine (set AMPLE_FFMPEG or put it on the path)";

    /// <summary>Gets whether PowerShell 7 can be started here (Windows only: the scripts it runs are the Windows tools).</summary>
    public static bool Pwsh => OperatingSystem.IsWindows() && PwshHere.Value;

    /// <summary>The reason a Windows-only test is skipped here, or null on Windows.</summary>
    /// <param name="what">What the test needs Windows for.</param>
    /// <returns>The skip reason.</returns>
    public static string? WindowsOnly(string what) => OperatingSystem.IsWindows() ? null : "Windows only: " + what;

    /// <summary>The reason a Linux-only test is skipped here, or null on Linux.</summary>
    /// <param name="what">What the test needs Linux for.</param>
    /// <returns>The skip reason.</returns>
    public static string? LinuxOnly(string what) => OperatingSystem.IsLinux() ? null : "Linux only: " + what;

    /// <summary>The reason a test that starts PowerShell 7 is skipped here, or null when it can run.</summary>
    /// <param name="what">What the test runs with PowerShell.</param>
    /// <returns>The skip reason.</returns>
    public static string? PwshOnly(string what) =>
        !OperatingSystem.IsWindows() ? "Windows only (PowerShell 7 runs the Windows tools): " + what
        : Pwsh ? null : "PowerShell 7 (pwsh) is not installed here: " + what;

    /// <summary>The reason a test that a switch turns on is skipped here, or null when the switch is set.</summary>
    /// <param name="variable">The environment variable.</param>
    /// <param name="value">The value that turns the test on.</param>
    /// <param name="what">What the test measures.</param>
    /// <returns>The skip reason.</returns>
    public static string? Switch(string variable, string value, string what) =>
        Environment.GetEnvironmentVariable(variable) == value ? null : $"set {variable}={value} to run: {what}";

    private static bool CanStart(string program, params string[] arguments)
    {
        try
        {
            ProcessStartInfo info = new(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string a in arguments) info.ArgumentList.Add(a);
            using Process? p = Process.Start(info);
            if (p is null) return false;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            return p.WaitForExit(30000) && p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}

/// <summary>A test of something only Windows has (a junction, DPAPI, the volume call): Skipped with the reason elsewhere.</summary>
/// <param name="what">What the test needs Windows for.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WindowsFactAttribute(string what) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.WindowsOnly(what); set => base.Skip = value; }
}

/// <summary>A test of something only Linux has (a file system that keeps upper and lower case apart): Skipped with the reason elsewhere.</summary>
/// <param name="what">What the test needs Linux for.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LinuxFactAttribute(string what) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.LinuxOnly(what); set => base.Skip = value; }
}

/// <summary>A theory of something only Windows has: Skipped with the reason elsewhere.</summary>
/// <param name="what">What the test needs Windows for.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class WindowsTheoryAttribute(string what) : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.WindowsOnly(what); set => base.Skip = value; }
}

/// <summary>A test that starts PowerShell 7 (a Windows tool script): Skipped with the reason where it cannot run.</summary>
/// <param name="what">What the test runs with PowerShell.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PwshFactAttribute(string what) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.PwshOnly(what); set => base.Skip = value; }
}

/// <summary>A test that needs ffmpeg (AMPLE_FFMPEG or ffmpeg on the path): Skipped with the reason where it cannot start.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FfmpegFactAttribute : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.Ffmpeg; set => base.Skip = value; }
}

/// <summary>A theory that needs ffmpeg (AMPLE_FFMPEG or ffmpeg on the path): Skipped with the reason where it cannot start.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FfmpegTheoryAttribute : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.Ffmpeg; set => base.Skip = value; }
}

/// <summary>A theory that starts PowerShell 7: Skipped with the reason where it cannot run.</summary>
/// <param name="what">What the test runs with PowerShell.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PwshTheoryAttribute(string what) : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.PwshOnly(what); set => base.Skip = value; }
}

/// <summary>A measurement on a real song that an environment variable names (a benchmark): Skipped with the reason unless it names a file.</summary>
/// <param name="variable">The environment variable that holds the path of the song.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SongFileFactAttribute(string variable) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip
    {
        get => base.Skip ?? (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } path && System.IO.File.Exists(path)
            ? null : $"set {variable} to the path of a song to run this measurement");
        set => base.Skip = value;
    }
}

/// <summary>
/// A measurement that prints numbers and has no limit to fail on (#2531): it belongs to the benchmark category (give the test
/// <c>[Trait("Category", "Benchmark")]</c>) and runs only when AMPLE_MEASURE=1, otherwise it is Skipped with the reason.
/// </summary>
/// <param name="what">What it measures.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MeasureFactAttribute(string what) : FactAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.Switch("AMPLE_MEASURE", "1", what); set => base.Skip = value; }
}

/// <summary>A measurement theory with no limit to fail on: runs only when AMPLE_MEASURE=1 (see <see cref="MeasureFactAttribute"/>).</summary>
/// <param name="what">What it measures.</param>
[AttributeUsage(AttributeTargets.Method)]
public sealed class MeasureTheoryAttribute(string what) : TheoryAttribute
{
    /// <inheritdoc/>
    public override string? Skip { get => base.Skip ?? Requires.Switch("AMPLE_MEASURE", "1", what); set => base.Skip = value; }
}

/// <summary>A test that makes a link to a file. Windows needs a right for that (administrator or developer mode): without it the test is skipped with that reason.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class FileLinkFactAttribute : FactAttribute
{
    private static readonly Lazy<bool> CanLink = new(() =>
    {
        string link = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-link-probe-" + Guid.NewGuid().ToString("N"));
        try { System.IO.File.CreateSymbolicLink(link, link + "-target"); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return false; }
        System.IO.File.Delete(link);
        return true;
    });

    /// <summary>Initializes the attribute; without the right to make a link to a file the test is skipped.</summary>
    public FileLinkFactAttribute()
    {
        if (!CanLink.Value) Skip = "this account may not make symbolic links to files (Windows: administrator or developer mode)";
    }
}
