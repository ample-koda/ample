using System.Diagnostics;
using Ample.Msi;

namespace Ample.Cli.Tests;

/// <summary>The helper of the MSI custom action that runs ample.exe at an uninstall: a time limit that really applies, and both output streams read while it runs.</summary>
public sealed class BoundedProcessTests
{
    private static bool HavePwsh()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using Process p = Process.Start(new ProcessStartInfo("pwsh", "-NoProfile -Command exit") { UseShellExecute = false, CreateNoWindow = true })!;
            p.WaitForExit(30000);
            return p.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static ProcessStartInfo Pwsh(string command)
    {
        ProcessStartInfo start = new("pwsh");
        foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-Command", command }) start.ArgumentList.Add(a);
        return start;
    }

    [Fact]
    public void A_program_that_never_ends_is_stopped_at_the_limit()
    {
        if (!HavePwsh()) return;
        Stopwatch watch = Stopwatch.StartNew();
        BoundedProcess.Result result = BoundedProcess.Run(Pwsh("Write-Output 'started'; Start-Sleep -Seconds 120"), 3000);
        Assert.True(result.TimedOut);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(60), "the limit applied, the call did not wait for the program: " + watch.Elapsed);
    }

    [Fact]
    public void A_program_that_fills_the_error_pipe_before_it_writes_output_does_not_deadlock()
    {
        if (!HavePwsh()) return;
        // 400 KB on stderr first (far more than a pipe holds), then a line on stdout: reading stdout to the end before stderr would wait for ever
        BoundedProcess.Result result = BoundedProcess.Run(Pwsh("[Console]::Error.Write('e' * 400000); [Console]::Out.Write('done'); exit 3"), 60000);
        Assert.False(result.TimedOut);
        Assert.Equal(3, result.ExitCode);
        Assert.Equal("done", result.Output);
        Assert.Equal(400000, result.Error.Length);
    }
}
