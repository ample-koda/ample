using System.Diagnostics;
using Ample.Core.Abstractions;

namespace Ample.Plugins;

/// <summary>
/// The one way AMPLE starts ffmpeg (#2542: the server and the package import; the Remix encoder and the project export take only
/// <see cref="Program"/>): the program by the machine's rule (<see cref="Program"/>), every argument on its own
/// (<see cref="ProcessStartInfo.ArgumentList"/>, never a command line), and a time limit; a cancelled or late run is killed with its children.
/// </summary>
internal static class Ffmpeg
{
    /// <summary>How long one conversion may take: a long song encodes in seconds, so a run this long hangs.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The program: <c>AMPLE_FFMPEG</c> when it is the full path of a file that exists, otherwise ffmpeg in a folder of PATH (<see cref="ProgramSearch"/>, never
    /// the working folder), otherwise <see cref="NotInstalled"/>, which fails to start and is reported as missing.
    /// </summary>
    internal static string Program() => ProgramFrom(Environment.GetEnvironmentVariable("AMPLE_FFMPEG"));

    /// <summary>The rule of <see cref="Program"/> for a given setting: the owner's own setting, never free text.</summary>
    internal static string ProgramFrom(string? configured) => ProgramSearch.Ffmpeg(configured) ?? NotInstalled;

    /// <summary>Gets the name when ffmpeg is on neither: a full path in the program's own folder (which Windows searches first anyway), never a bare name.</summary>
    internal static string NotInstalled => Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");

    /// <summary>
    /// Runs <paramref name="program"/> with <paramref name="arguments"/> and returns its exit code and what it wrote. When the caller cancels, the run is
    /// killed with its children and the cancellation goes on; when it takes longer than <paramref name="limit"/>, it is killed and refused.
    /// </summary>
    /// <param name="program">The program to run (<see cref="Program"/> for ffmpeg).</param>
    /// <param name="arguments">The arguments, each passed on its own (never joined into one string).</param>
    /// <param name="limit">The longest the run may take before it is killed and refused.</param>
    /// <param name="code">The AMP code of a refusal (the program is missing or too slow).</param>
    /// <param name="missing">The message when the program cannot be started (not installed).</param>
    /// <param name="started">Told the process once it runs (tests use it to find the process and its children).</param>
    /// <param name="cancellationToken">Cancels the run: the process and its children are killed.</param>
    /// <returns>The exit code and what the program wrote to standard output and standard error.</returns>
    internal static async Task<(int ExitCode, string Output, string Error)> RunAsync(
        string program, IReadOnlyList<string> arguments, TimeSpan limit, string code, string missing, Action<Process>? started, CancellationToken cancellationToken)
    {
        ProcessStartInfo info = new(program)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = new() { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new AmpleException(AmpleException.RuntimeCodeOr(code, "AMP5461"), missing);
        }

        started?.Invoke(process);

        using CancellationTokenSource late = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        late.CancelAfter(limit);
        try
        {
            // both streams at once: a child that fills one pipe while we wait on the other would never end
            Task<string> output = process.StandardOutput.ReadToEndAsync(late.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(late.Token);
            await process.WaitForExitAsync(late.Token).ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new AmpleException(AmpleException.RuntimeCodeOr(code, "AMP5461"), $"ffmpeg did not finish within {limit.TotalSeconds:0} seconds and was stopped.");
        }
    }

    /// <summary>Kills the run and everything it started, and waits until it is gone, so no ffmpeg outlives its request.</summary>
    private static void Stop(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // it ended on its own between the cancellation and the kill
        }

        process.WaitForExit();
    }
}
