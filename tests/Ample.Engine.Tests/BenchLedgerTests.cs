using System.Diagnostics;
using System.Text.Json;
using Ample.Testing;

namespace Ample.Engine.Tests;

/// <summary>Tests of the performance ledger writer.</summary>
[Collection("Bench ledger (process-wide environment variable)")]
public sealed class BenchLedgerTests
{
    [Fact]
    public void Append_writes_one_valid_line_and_does_nothing_without_the_variable()
    {
        var file = Path.Combine(Path.GetTempPath(), "ledger-" + Guid.NewGuid().ToString("N") + ".jsonl");
        try
        {
            Environment.SetEnvironmentVariable(BenchLedger.OutVariable, null);
            var asm = typeof(BenchLedgerTests).Assembly;
            double[] samples = [.. Enumerable.Range(1, 25).Select(i => (double)i)];
            var rec = BenchLedger.Create("pulse-v1", "B1-test", "after", "cold", "BenchLedgerTests", asm);
            rec.Settings["policy"] = "interactive";
            rec.Value("audio.underruns", "count", 0).Samples("seek.firstAudio", "ms", samples);
            BenchLedger.Append(rec);
            Assert.False(File.Exists(file));

            Environment.SetEnvironmentVariable(BenchLedger.OutVariable, file);
            BenchLedger.Append(rec);
            var lines = File.ReadAllLines(file);
            var line = Assert.Single(lines);
            using var doc = JsonDocument.Parse(line);
            Assert.Equal("cold", doc.RootElement.GetProperty("env").GetProperty("cache").GetString());
            Assert.Equal("interactive", doc.RootElement.GetProperty("settings").GetProperty("policy").GetString());
            Assert.True(doc.RootElement.GetProperty("metrics").GetProperty("seek.firstAudio").TryGetProperty("p95", out _));
            Assert.Equal(25, doc.RootElement.GetProperty("metrics").GetProperty("seek.firstAudio").GetProperty("samples").GetArrayLength());
            Assert.DoesNotContain(Environment.MachineName, line, StringComparison.OrdinalIgnoreCase);

            var node = Path.Combine(AppContext.BaseDirectory, "../../../../../tools/pulse-ledger.mjs");
            if (File.Exists(node) && Which("node"))
            {
                var psi = new ProcessStartInfo("node") { RedirectStandardOutput = true, RedirectStandardError = true };
                psi.ArgumentList.Add(node);
                psi.ArgumentList.Add("check");
                psi.ArgumentList.Add(file);
                using var p = Process.Start(psi)!;
                var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, output);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(BenchLedger.OutVariable, null);
            File.Delete(file);
        }
    }

    private static bool Which(string program)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(Path.PathSeparator)
            .Any(d => File.Exists(Path.Combine(d, program)) || File.Exists(Path.Combine(d, program + ".exe")));
    }
}
