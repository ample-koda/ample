using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.Package;
using Ample.Testing;

namespace Ample.Storage.Tests;

/// <summary>
/// The two readers of a package, <see cref="TxPackage"/> and web/remix/lite-ampletx.mjs, on the same packages: whole ones, and ones that are wrong in one place. A whole package is
/// read by both, neither stops with a fault of its own, and what both read is the same: the kind, the song, and of every file what an import uses and its content to the byte.
/// Where only one of them refuses a package, that is in <see cref="Stricter"/> with its reason; any other difference is an error.
/// </summary>
public sealed class PackageReaderTwinTests : IDisposable
{
    private const int Count = 3000, Seed = 7;
    private const string Bad = "bad";   // the content of a file was refused (ampletx-packages.mjs writes the same word)

    // what is wrong in the package, and who may refuse it alone
    private static readonly Dictionary<string, (bool Here, bool Remix)> Stricter = new()
    {
        ["tag"] = (true, true),        // C#: spaces or a byte order mark around it. Remix: "+1" and two spaces
        ["kind"] = (false, true),      // C# gives a kind that it does not know to the import, which shows it
        ["manifest"] = (true, false),  // C#: a name that is there twice, and more than 64 levels. JSON.parse takes the last of the two; Remix uses nothing of the manifest
        ["end"] = (true, false),       // C#: text after the end, which Remix does not look at
        ["twice"] = (true, false),     // C#: a name that is there twice in a head
        ["number"] = (true, false),    // C#: 5.0 and 5e0 for a whole number
        ["name"] = (false, true),      // Remix cleans a path while it reads; C# does it before it writes (TxImport.SafeDestination)
        ["value"] = (true, true),      // C#: a field that Remix does not need, of another type. Remix: a package without a song
    };

    private readonly string folder = Directory.CreateTempSubdirectory("ample-twin-").FullName;

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void The_two_readers_never_read_something_else_in_the_same_package()
    {
        Make();
        Verdict[] all = JsonSerializer.Deserialize<Verdict[]>(File.ReadAllText(Path.Combine(folder, "remix.json")), JsonSerializerOptions.Web)!;
        Assert.Equal(Count, all.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Select(v => v.Name), Directory.GetFiles(folder, "*.ampletx").Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal(Count / 4, all.Count(v => v.Kind == "whole" && v.How.Length == 0));
        string[] seldom = [.. all.Where(v => v.Kind != "whole").GroupBy(v => v.How).Where(g => g.Count() < 50).Select(g => $"{g.Key} {g.Count()}")];
        Assert.True(seldom.Length == 0, "too few packages with: " + string.Join(", ", seldom));

        List<string> wrong = [];
        HashSet<(string, bool)> alone = [];
        foreach (Verdict remix in all)
        {
            Verdict here;
            try
            {
                here = Read(Path.Combine(folder, remix.Name));
            }
            catch (Exception e) when (e is not AmpleException)
            {
                wrong.Add($"{remix.Name} ({remix.How}): the C# reader stopped with {e.GetType().Name}");
                continue;
            }

            if (remix.Error.Length > 0) wrong.Add($"{remix.Name} ({remix.How}): the reader of Remix stopped with {remix.Error}");
            if (remix.Kind == "whole" && (Refuses(here) || Refuses(remix))) wrong.Add($"{remix.Name}: a whole package was refused: {here.Said} {remix.Said}");
            if (Refuses(here) != Refuses(remix))
            {
                bool byUs = Refuses(here);
                alone.Add((remix.How, byUs));
                if (!Stricter.TryGetValue(remix.How, out (bool Here, bool Remix) may) || !(byUs ? may.Here : may.Remix))
                {
                    wrong.Add($"{remix.Name} ({remix.How}): only {(byUs ? "C#" : "Remix")} refuses it: {here.Said}{remix.Said}");
                }
            }

            if (Difference(here, remix) is { } difference) wrong.Add($"{remix.Name} ({remix.How}): {difference}");
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} of {Count} (seed {Seed}): " + string.Join("; ", wrong.GroupBy(w => w[(w.IndexOf(' ') + 1)..]).Select(g => $"{g.Count()}x {g.First()}").Take(30)));
        Assert.Equal(Stricter.SelectMany(s => new[] { (s.Key, true, s.Value.Here), (s.Key, false, s.Value.Remix) }).Where(s => s.Item3).Select(s => (s.Key, s.Item2)).Order(), alone.Order());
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

    // on the code before this check a package like the first one was read, with some 200 bytes of memory for every three bytes of the file
    [Theory]
    [InlineData("[],")]
    [InlineData("1,")]
    [InlineData("{\"a\":\"\"},")]
    public void A_manifest_with_more_values_than_any_package_has_is_refused_before_it_fills_the_memory(string value)
    {
        string file = Dense(value, TxHeadJson.MaxValues + 1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        AmpleException refused = Assert.Throws<AmpleException>(() => TxPackage.Open(file));
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("AMP5421", refused.DiagnosticCode);
        Assert.InRange(used, 1, 20 * new FileInfo(file).Length + (16 << 20));
    }

    [Fact]
    public void A_big_manifest_is_read_without_a_tree_of_its_values()
    {
        string file = Dense("[],", TxHeadJson.MaxValues / 2);
        long before = GC.GetAllocatedBytesForCurrentThread();
        using TxPackage p = TxPackage.Open(file);
        long used = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal("a.txt", p.Entries.Single().Path);
        Assert.InRange(used, 1, 50 * new FileInfo(file).Length);
    }

    private string Dense(string value, int count)
    {
        string file = Path.Combine(folder, "dense.ampletx"), hash = Convert.ToHexStringLower(SHA256.HashData([]));
        File.WriteAllText(
            file,
            "#AMPLETX 1\n#kind full\n#manifest {\"a\":[" + new System.Text.StringBuilder().Insert(0, value, count) + "0]}\n"
            + $"#entry {{\"path\":\"a.txt\",\"role\":\"song\",\"encoding\":\"text\",\"sha256\":\"{hash}\",\"size\":0,\"bodyBytes\":0}}\n#end\n#endpackage\n");
        return file;
    }

    private static bool Refuses(Verdict v) => v.Files is null || v.Files.Any(f => f.Hash == Bad);

    // null when both read the same; a file whose content one of them refuses has the same head all the same
    private static string? Difference(Verdict here, Verdict remix)
    {
        if (here.Files is null || remix.Files is null) return null;
        if (here.PackageKind != remix.PackageKind) return $"the kind is {here.PackageKind} and {remix.PackageKind}";
        if (here.Song != remix.Song) return $"the song is {here.Song} and {remix.Song}";
        if (here.Files.Length != remix.Files.Length) return $"{here.Files.Length} and {remix.Files.Length} files";
        foreach ((Entry one, Entry other) in here.Files.Zip(remix.Files))
        {
            if (!JsonNode.DeepEquals(one.Info, other.Info)) return $"the info of {one.Path} is {one.Info?.ToJsonString()} and {other.Info?.ToJsonString()}";
            if (one with { Info = null, Hash = string.Empty } != other with { Info = null, Hash = string.Empty }) return $"another head of {one.Path}: {one} and {other}";
            if (one.Hash != other.Hash && one.Hash != Bad && other.Hash != Bad) return $"other content of {one.Path}";
        }

        return null;
    }

    private static Verdict Read(string file)
    {
        try
        {
            using TxPackage p = TxPackage.Open(file);
            Entry[] files = [.. p.Entries.Select(e => new Entry(e.Path, e.Role, e.Size, e.Info?.DeepClone() ?? new JsonObject(), e.OriginalPath, HashOf(p, e)))];
            return new Verdict(file, string.Empty, string.Empty, p.Kind, p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song)?.Path, files, string.Empty, string.Empty);
        }
        catch (AmpleException e)
        {
            return new Verdict(file, string.Empty, string.Empty, null, null, null, e.DiagnosticCode, string.Empty);
        }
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
        foreach (string argument in new[] { Path.Combine(RepoRoot.Folder, "spec-tests", "package-readers", "ampletx-packages.mjs"), folder, $"{Count}", $"{Seed}" }) start.ArgumentList.Add(argument);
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

    private sealed record Verdict(string Name, string Kind, string How, string? PackageKind, string? Song, Entry[]? Files, string Said, string Error);

    private sealed record Entry(string Path, string Role, long Size, JsonNode? Info, string OriginalPath, string Hash);
}
