using System.Diagnostics;
using Ample.Core.Abstractions;
using Ample.Plugins;

namespace Ample.Server.Tests;

/// <summary>The one runner of ffmpeg (#2542): the program by the machine's rule, a time limit, and nothing left running after a cancel.</summary>
public sealed class FfmpegRunnerTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-ffmpeg-" + Guid.NewGuid().ToString("N"));

    public FfmpegRunnerTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    [Fact]
    public void AMPLE_FFMPEG_is_used_only_when_it_is_the_full_path_of_a_file_that_exists()
    {
        string real = Path.Combine(folder, "my-ffmpeg");
        File.WriteAllText(real, "x");
        Assert.Equal(real, Ffmpeg.ProgramFrom(real));
        // without a usable setting: ffmpeg on the PATH (a full path) or the program folder's name, never the text given and never a bare name
        string fallback = Ffmpeg.ProgramFrom(null);
        Assert.True(Path.IsPathFullyQualified(fallback), fallback);
        foreach (string? text in new[] { string.Empty, "my-ffmpeg", "bin/my-ffmpeg", Path.Combine(folder, "not-there"), "-version" })
        {
            Assert.Equal(fallback, Ffmpeg.ProgramFrom(text));   // free text: a name on the PATH is not the owner's chosen file
        }
    }

    [Fact]
    public async Task A_program_that_cannot_be_started_is_refused_with_the_message_of_the_caller()
    {
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() =>
            Ffmpeg.RunAsync(Path.Combine(folder, "no-such-ffmpeg"), ["-version"], Ffmpeg.Limit, "AMP5290", "needs ffmpeg", null, CancellationToken.None));
        Assert.Equal("AMP5290", refused.DiagnosticCode);
        Assert.Equal("needs ffmpeg", refused.Message);
    }

    [Fact]
    public async Task Every_argument_reaches_the_program_as_it_is_also_with_spaces_and_quotes()
    {
        (string program, string[] prefix) = Echo();
        string[] given = ["-i", Path.Combine(folder, "a b\" c.wav"), "-codec:a", "libmp3lame"];
        (int exit, string output, _) = await Ffmpeg.RunAsync(program, [.. prefix, .. given], Ffmpeg.Limit, "AMP5290", "x", null, CancellationToken.None);
        Assert.Equal(0, exit);
        Assert.Equal(given, output.Replace("\r", string.Empty, StringComparison.Ordinal).TrimEnd('\n').Split('\n'));
    }

    [Fact]
    public async Task A_cancelled_run_is_killed_with_its_children_and_the_cancellation_goes_on()
    {
        (string program, string[] arguments, string? childFile) = Sleeper();
        using CancellationTokenSource cancel = new();
        Process? started = null;
        Task<(int, string, string)> run = Ffmpeg.RunAsync(program, arguments, Ffmpeg.Limit, "AMP5290", "x", p => started = p, cancel.Token);
        Assert.NotNull(started);
        int pid = started.Id;
        int? child = childFile is null ? null : int.Parse(await File.ReadAllTextAsync(childFile), System.Globalization.CultureInfo.InvariantCulture);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.False(Running(pid), $"the run {pid} is still running");
        // the kill of the tree is a signal to the child: the run is waited for, the child is gone a moment later (without the kill it sleeps 60 s)
        if (child is int c) Assert.True(await Gone(c, TimeSpan.FromSeconds(10)), $"its child {c} is still running");
    }

    private static async Task<bool> Gone(int pid, TimeSpan patience)
    {
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        while (Running(pid))
        {
            if (clock.Elapsed > patience) return false;
            await Task.Delay(10);
        }

        return true;
    }

    [Fact]
    public async Task A_run_past_its_limit_is_killed_and_refused()
    {
        (string program, string[] arguments, _) = Sleeper();
        // the id is read when the run starts: RunAsync disposes its Process, and the Id of a disposed one throws "No process is associated"
        int? started = null;
        AmpleException late = await Assert.ThrowsAsync<AmpleException>(() =>
            Ffmpeg.RunAsync(program, arguments, TimeSpan.FromMilliseconds(300), "AMP5461", "x", p => started = p.Id, CancellationToken.None));
        Assert.Equal("AMP5461", late.DiagnosticCode);   // the code of the caller, not a fixed one
        Assert.Contains("did not finish", late.Message, StringComparison.Ordinal);
        Assert.NotNull(started);
        Assert.False(Running(started.Value));
    }

    /// <summary>A stand-in that runs a minute. On Unix a shell script that starts a child and writes its id into a pipe the test reads, so the
    /// child exists before the cancel; on Windows ping, which has no child (only the run itself is checked there).</summary>
    private (string Program, string[] Arguments, string? ChildFile) Sleeper()
    {
        if (OperatingSystem.IsWindows())
        {
            return (Path.Combine(Environment.SystemDirectory, "PING.EXE"), ["-n", "60", "127.0.0.1"], null);
        }

        string pipe = Path.Combine(folder, "child");
        using (Process mkfifo = Process.Start(new ProcessStartInfo("mkfifo") { ArgumentList = { pipe } })!)
        {
            mkfifo.WaitForExit();
            Assert.Equal(0, mkfifo.ExitCode);
        }

        string script = Path.Combine(folder, "fake-ffmpeg.sh");
        File.WriteAllText(script, "#!/bin/sh\nsleep 60 &\necho $! > \"$1\"\nwait\n");
        return ("/bin/sh", [script, pipe], pipe);
    }

    /// <summary>A stand-in that prints each argument on its own line.</summary>
    private (string Program, string[] Prefix) Echo()
    {
        if (OperatingSystem.IsWindows())
        {
            // not powershell.exe: its -Command joins the arguments into one line of script text (a quote breaks it, #2819) and its -File reads -codec:a as a parameter; node gets
            // the command line as the runtime of every program does (CommandLineToArgvW), so what it prints is what reached the program
            string js = Path.Combine(folder, "echo.js");
            File.WriteAllText(js, "for (const a of process.argv.slice(2)) console.log(a);\n");
            return ("node", [js]);
        }

        string script = Path.Combine(folder, "echo.sh");
        File.WriteAllText(script, "#!/bin/sh\nfor a in \"$@\"; do printf '%s\\n' \"$a\"; done\n");
        return ("/bin/sh", [script]);
    }

    /// <summary>Whether a process runs; a zombie (ended, not yet reaped by its new parent) does not run.</summary>
    private static bool Running(int pid)
    {
        if (!OperatingSystem.IsWindows())
        {
            string stat = Path.Combine("/proc", pid.ToString(System.Globalization.CultureInfo.InvariantCulture), "stat");
            return File.Exists(stat) && File.ReadAllText(stat).Split(") ", 2)[1][0] != 'Z';
        }

        try
        {
            using Process p = Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
