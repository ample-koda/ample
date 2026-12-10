using System.Diagnostics;
using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Runs a script of <c>node</c> and gives what it printed. The output is read while the program runs and the wait has a limit: reading to the end first (as a plain
/// <c>ReadToEnd</c> before <c>WaitForExit</c> does) never gets to the limit when the script does not end, and a hung script then holds the whole test run.
/// </summary>
internal static class NodeRun
{
    /// <summary>The longest a script may take.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>Runs the script and gives its output; stops it and throws when it does not end in time or ends with an error.</summary>
    /// <param name="scriptFile">The script file.</param>
    /// <param name="limit">The longest it may take (30 seconds when null).</param>
    /// <returns>What the script printed.</returns>
    public static string Output(string scriptFile, TimeSpan? limit = null)
    {
        ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        start.ArgumentList.Add(scriptFile);
        using Process node = Process.Start(start) ?? throw new IOException("node did not start.");
        Task<string> output = node.StandardOutput.ReadToEndAsync();
        Task<string> error = node.StandardError.ReadToEndAsync();
        if (!node.WaitForExit(limit ?? Limit))
        {
            try { node.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* it ended meanwhile */ }
            node.WaitForExit();
            throw new TimeoutException("node did not finish in " + (limit ?? Limit).TotalSeconds + " seconds and was stopped: " + Path.GetFileName(scriptFile));
        }

        node.WaitForExit();   // the streams are complete now
        if (node.ExitCode != 0) throw new InvalidOperationException("node ended with code " + node.ExitCode + ": " + error.GetAwaiter().GetResult());
        return output.GetAwaiter().GetResult();
    }
}
