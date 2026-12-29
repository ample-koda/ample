using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>The build worker of Remix runs what a visitor uploaded; it does not get the secrets of the server in its environment.</summary>
public sealed class LiteWorkerEnvironmentTests
{
    /// <summary>On Linux the program has no extension, so ".Cli" was cut off its name and no worker was found (issue 3331).</summary>
    [Theory]
    [InlineData("/opt/ample-remix/current/Ample.Cli", true)]
    [InlineData("/opt/ample-remix/current/Ample.Cli.exe", true)]
    [InlineData("/opt/ample-remix/current/Ample", false)]
    [InlineData("/opt/ample-remix/current/Ample.Cli.dll", false)]
    [InlineData("/usr/bin/dotnet", false)]
    [InlineData("/opt/Ample.Cli/testhost", false)]
    public void The_program_of_the_server_is_a_worker_by_its_whole_name(string program, bool worker) => Assert.Equal(worker, LiteIsolation.IsWorker(program));

    /// <summary>The runtime cleans up hard only near its own limit: with both at one number, a build that could still give memory back was stopped (2026-12-27).</summary>
    [Fact]
    public void A_worker_cleans_up_well_before_the_memory_at_which_it_is_stopped()
    {
        long stop = LiteLimits.Public.MaxBuildMemoryMegabytes * 1024L * 1024, heap = LiteIsolation.HeapBytes(LiteLimits.Public);
        Assert.InRange(heap, stop / 2, stop * 9 / 10);
    }

    [Fact]
    public void Secrets_are_taken_out_and_the_rest_stays()
    {
        Dictionary<string, string?> environment = new(StringComparer.OrdinalIgnoreCase)
        {
            ["PATH"] = "/usr/bin",
            ["HOME"] = "/var/lib/ample-remix",
            ["DOTNET_gcServer"] = "0",
            ["AMPLE_FFMPEG"] = "/usr/bin/ffmpeg",
            ["AMPLE_REMIX_ADMIN_KEY"] = "admin",
            ["AMPLE_BRAVE_API_KEY"] = "brave",
            ["GITHUB_TOKEN"] = "gh",
            ["Some_Secret_Value"] = "s",
            ["DB_PASSWORD"] = "p",
            ["GPG_PASSPHRASE"] = "g",
            ["aws_credentials"] = "c",
        };

        LiteIsolation.RemoveSecrets(environment);

        Assert.Equal(["AMPLE_FFMPEG", "DOTNET_gcServer", "HOME", "PATH"], environment.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_real_environment_of_a_process_start_is_cleaned_too()
    {
        System.Diagnostics.ProcessStartInfo info = new("dotnet");
        info.Environment["AMPLE_REMIX_ADMIN_KEY"] = "admin";
        info.Environment["AMPLE_TEST_VISIBLE"] = "yes";
        LiteIsolation.RemoveSecrets(info.Environment);
        Assert.False(info.Environment.ContainsKey("AMPLE_REMIX_ADMIN_KEY"));
        Assert.Equal("yes", info.Environment["AMPLE_TEST_VISIBLE"]);
    }
}
