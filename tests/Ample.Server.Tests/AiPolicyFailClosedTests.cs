using System.Text.Json;
using Ample.Core.Abstractions;

namespace Ample.Server.Tests;

/// <summary>The server AI policy: a missing file means the defaults, a file that cannot be used means everything off, and the API never loosens or replaces it.</summary>
[Collection("AMPLE_HOME env")]
public sealed class AiPolicyFailClosedTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-policy-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string? oldHome = Environment.GetEnvironmentVariable("AMPLE_HOME");

    public AiPolicyFailClosedTests()
    {
        Directory.CreateDirectory(home);
        Environment.SetEnvironmentVariable("AMPLE_HOME", home);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_HOME", oldHome);
        Directory.Delete(home, recursive: true);
    }

    private static JsonElement Body(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static void AdminForbidsUnsafe() => File.WriteAllText(AiPolicy.FilePath, "{\"allowUnsafe\":false}");

    [Fact]
    public void A_missing_file_gives_the_documented_defaults()
    {
        AiPolicy p = AiPolicy.Read();
        Assert.Null(p.Error);
        Assert.True(p.AllowUnsafe);
        Assert.True(p.CodexEnabled);
        Assert.False(p.UnsafeNoSandbox);
    }

    [Fact]
    public void An_empty_file_after_an_admin_restriction_fails_closed_with_a_diagnostic()
    {
        AdminForbidsUnsafe();
        Assert.False(AiPolicy.Read().AllowUnsafe);
        File.WriteAllText(AiPolicy.FilePath, "");
        AiPolicy p = AiPolicy.Read();
        Assert.False(p.AllowUnsafe);
        Assert.False(p.CodexEnabled);
        Assert.False(p.UnsafeNoSandbox);
        Assert.Contains("AMP5466", p.Error);
    }

    [Fact]
    public void Truncated_json_fails_closed()
    {
        File.WriteAllText(AiPolicy.FilePath, "{\"allowUnsafe\":fal");
        AiPolicy p = AiPolicy.Read();
        Assert.False(p.AllowUnsafe);
        Assert.False(p.AllowAuto);
        Assert.NotNull(p.Error);
    }

    [Fact]
    public void A_flag_of_the_wrong_type_is_off_and_reported()
    {
        File.WriteAllText(AiPolicy.FilePath, "{\"allowUnsafe\":\"false\"}");
        AiPolicy p = AiPolicy.Read();
        Assert.False(p.AllowUnsafe);
        Assert.Contains("allowUnsafe", p.Error);
    }

    [Fact]
    public void The_api_does_not_replace_a_broken_file()
    {
        File.WriteAllText(AiPolicy.FilePath, "{ broken");
        AmpleException e = Assert.Throws<AmpleException>(() => AiPolicy.Update(Body("{\"allowAuto\":false}")));
        Assert.Equal("AMP5466", e.DiagnosticCode);
        Assert.Equal("{ broken", File.ReadAllText(AiPolicy.FilePath));
    }

    [Fact]
    public async Task Concurrent_updates_never_let_a_reader_see_a_looser_policy()
    {
        AdminForbidsUnsafe();
        int loose = 0;
        bool stop = false;
        Thread reader = new(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                AiPolicy p = AiPolicy.Read();
                if (p.AllowUnsafe || p.Error is not null)
                {
                    Interlocked.Increment(ref loose);
                }
            }
        });
        reader.Start();
        try
        {
            Task[] writers = Enumerable.Range(0, 3).Select(w => Task.Run(() =>
            {
                for (int i = 0; i < 200; i++)   // every write goes to the disk: some 15 ms on Windows
                {
                    AiPolicy.Update(Body(i % 2 == 0 ? "{\"allowManual\":false}" : "{\"effort\":\"low\"}"));
                }
            })).ToArray();
            await Task.WhenAll(writers);
        }
        finally
        {
            Volatile.Write(ref stop, true);
            reader.Join();
        }

        Assert.Equal(0, loose);
        Assert.False(AiPolicy.Read().AllowUnsafe);
    }
}
