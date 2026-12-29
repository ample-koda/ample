using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Storage.Package;
using Ample.Testing;

namespace Ample.Storage.Tests;

/// <summary>
/// The two readers of a package, <see cref="TxPackage"/> and web/remix/lite-ampletx.mjs, on the same packages: whole ones and broken ones. One may be stricter than the other,
/// but neither stops with a fault of its own, a whole package is read by both, and what both read is the same to the byte.
/// </summary>
public sealed class PackageReaderTwinTests : IDisposable
{
    private const int Count = 3000, Seed = 7;
    private const string Bad = "bad";   // the content of a file was refused (ampletx-packages.mjs writes the same word)

    private readonly string folder = Directory.CreateTempSubdirectory("ample-twin-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void The_two_readers_never_read_something_else_in_the_same_package()
    {
        Make();
        List<string> wrong = [];
        int both = 0, refused = 0;
        foreach (Verdict remix in JsonSerializer.Deserialize<Verdict[]>(File.ReadAllText(Path.Combine(folder, "remix.json")), JsonSerializerOptions.Web)!)
        {
            string[][]? here = null;
            string said = string.Empty;
            try
            {
                here = Read(Path.Combine(folder, remix.Name));
            }
            catch (AmpleException e)
            {
                said = e.DiagnosticCode;
            }
            catch (Exception e)
            {
                wrong.Add($"{remix.Name}: the C# reader stopped with {e.GetType().Name}");
                continue;
            }

            if (remix.Error) wrong.Add($"{remix.Name}: the reader of Remix stopped with {remix.Said}");
            if (remix.Kind == "whole" && (here is null || remix.Files is null)) wrong.Add($"{remix.Name}: a whole package was refused: {said} {remix.Said}");
            if (here is null && remix.Files is null) refused++;
            if (here is null || remix.Files is null) continue;
            both++;
            // one reader may refuse the content of a file that the other takes (atob does without the last = of Base64); what both give is the same
            bool same = here.Length == remix.Files.Length && here.Zip(remix.Files).All(f => f.First[0] == f.Second[0] && (f.First[1] == f.Second[1] || f.First[1] == Bad || f.Second[1] == Bad));
            if (!same) wrong.Add($"{remix.Name}: the readers give other files");
            if (remix.Kind == "whole" && here.Concat(remix.Files).Any(f => f[1] == Bad)) wrong.Add($"{remix.Name}: the content of a whole package was refused");
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {Count} (seed {Seed}): " + string.Join("; ", wrong.Take(5)));
        Assert.True(both > Count / 4 && refused > Count / 4, $"both read {both} and refused {refused}: the packages do not try the readers");
    }

    [Theory]
    [InlineData("#manifest {}", """{"path":"\ud800.txt","role":"song","encoding":"text","sha256":"HASH","size":0,"bodyBytes":0}""")]
    [InlineData("#manifest {}", """{"path":"a.txt","role":"song","encoding":"text","sha256":"HASH","size":0,"bodyBytes":0,"info":{"codec":"\udc00"}}""")]
    [InlineData("#manifest {\"project\":{\"name\":\"\\ud800\"}}", """{"path":"a.txt","role":"song","encoding":"text","sha256":"HASH","size":0,"bodyBytes":0}""")]
    public void Half_of_a_surrogate_pair_is_a_damaged_package(string manifest, string head)
    {
        string file = Path.Combine(folder, "half.ampletx");
        File.WriteAllText(file, $"#AMPLETX 1\n#kind full\n{manifest}\n#entry {head.Replace("HASH", Convert.ToHexStringLower(SHA256.HashData([])), StringComparison.Ordinal)}\n#end\n#endpackage\n");
        Assert.Equal("AMP5421", Assert.Throws<AmpleException>(() => TxPackage.Open(file)).DiagnosticCode);
    }

    private static string[][] Read(string file)
    {
        using TxPackage p = TxPackage.Open(file);
        return [.. p.Entries.Select(e => new[] { e.Path, HashOf(p, e) })];
    }

    private static string HashOf(TxPackage p, TxEntry entry)
    {
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(p.ReadBytes(entry)));
        }
        catch (AmpleException)
        {
            return Bad;
        }
    }

    private void Make()
    {
        ProcessStartInfo start = new("node") { RedirectStandardError = true, UseShellExecute = false };
        foreach (string argument in new[] { Path.Combine(RepoRoot.Folder, "web", "remix", "test", "ampletx-packages.mjs"), folder, $"{Count}", $"{Seed}" }) start.ArgumentList.Add(argument);
        using Process node = Process.Start(start) ?? throw new IOException("node did not start.");
        Task<string> error = node.StandardError.ReadToEndAsync();
        if (!node.WaitForExit(120_000))
        {
            node.Kill(entireProcessTree: true);
            throw new TimeoutException("node did not finish in 120 seconds and was stopped.");
        }

        node.WaitForExit();
        Assert.True(node.ExitCode == 0, error.GetAwaiter().GetResult());
    }

    private sealed record Verdict(string Name, string Kind, string[][]? Files, string Said, bool Error);
}
