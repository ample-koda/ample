using Ample.Core.Abstractions;

namespace Ample.Plugins.Tests;

/// <summary>A plugin names its program ("node"); a file with that name in the working folder, which is a song folder of somebody else, never runs (finding 157).</summary>
public sealed class PluginProgramSearchTests
{
    [Fact]
    public async Task A_program_planted_in_the_working_folder_does_not_run()
    {
        if (OperatingSystem.IsWindows()) return;   // test-pattern-ok: a script is no program there; ProgramSearchTests covers the search on Windows
        string name = "ample-planted-" + Guid.NewGuid().ToString("N"), planted = Path.Combine(Environment.CurrentDirectory, name), mark = planted + ".ran";
        File.WriteAllText(planted, "#!/bin/sh\necho ran > '" + mark + "'\n");
        File.SetUnixFileMode(planted, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        try
        {
            AmpleException? refused = null;
            try
            {
                await using JsonRpcProcess process = JsonRpcProcess.Start(name, [], Path.GetTempPath(), new Dictionary<string, string>(), 1024, []);
                await Assert.ThrowsAnyAsync<Exception>(() => process.RequestAsync("x", new { }, TimeSpan.FromSeconds(5), CancellationToken.None));   // only the old code gets here
            }
            catch (AmpleException ex)
            {
                refused = ex;
            }

            Assert.False(File.Exists(mark), "the planted program ran");
            Assert.Equal("AMP5277", refused?.DiagnosticCode);
        }
        finally
        {
            File.Delete(planted);
            File.Delete(mark);
        }
    }
}
