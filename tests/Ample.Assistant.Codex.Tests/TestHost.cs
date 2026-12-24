namespace Ample.Assistant.Codex.Tests;

/// <summary>The error of the host in these tests, with the kind of problem it was made from.</summary>
/// <param name="problem">The kind of problem.</param>
/// <param name="message">The text.</param>
public sealed class CodexTestException(CodexProblem problem, string message) : Exception(message)
{
    /// <summary>Gets the kind of problem.</summary>
    public CodexProblem Problem { get; } = problem;
}

/// <summary>A host for the tests: neither the server nor Serendipity.</summary>
internal static class TestHost
{
    /// <summary>Gets the host.</summary>
    public static CodexHost Host { get; } = new("the test", (problem, message) => new CodexTestException(problem, message));
}

/// <summary>Tests that change the current folder of the process run alone.</summary>
[CollectionDefinition("Working directory", DisableParallelization = true)]
public sealed class WorkingDirectoryRunsAlone;

/// <summary>A test of the rules for programs without an extension: Skipped with the reason on Windows.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UnixFactAttribute : FactAttribute
{
    /// <summary>Makes the test.</summary>
    /// <param name="what">What the test needs another system than Windows for.</param>
    public UnixFactAttribute(string what)
    {
        if (OperatingSystem.IsWindows()) Skip = "Not on Windows: " + what;
    }
}
