using System.Text.Json;
using Ample.Language;
using Ample.Server.Lite;

namespace Ample.Server.Tests;

/// <summary>The built-in demos of Lite (plan/lite/PLAN.md, L9 and L10): every demo builds with the limits of Lite, its files are all there, and every sound has its licence next to it.</summary>
[Collection("AMPLE_HOME env")]
public sealed class LiteDemosTests : IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly string Web = Path.Combine(Root, "web", "remix");
    private static readonly string[] Categories = ["Basics", "Instruments", "Effects", "Components", "Genres", "Advanced"];
    private static readonly string[] Levels = ["Beginner", "Intermediate", "Advanced"];
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-lite-demos-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(home, true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    private static JsonElement Catalog() => JsonDocument.Parse(File.ReadAllText(Path.Combine(Web, "demos", "catalog.json"))).RootElement.Clone();

    public static IEnumerable<object[]> DemoIds() => Catalog().EnumerateArray().Select(d => new object[] { d.GetProperty("id").GetString()! });

    /// <summary>The packs a demo names in its files, for <see cref="PackTheoryAttribute.RowPacks"/>: the row is Skipped with the reason when one is not in the library.</summary>
    /// <param name="row">The data row: the id of the demo.</param>
    /// <returns>The pack references.</returns>
    public static string[] PacksOfRow(object[] row) => [.. PacksOf(Demo((string)row[0]))];

    private static IEnumerable<string> PacksOf(JsonElement demo) => FilesOf(demo)
        .Where(f => f.Path.EndsWith(".ampleseq", StringComparison.Ordinal) || f.Path.EndsWith(".amplet", StringComparison.Ordinal) || f.Path.EndsWith(".amplec", StringComparison.Ordinal))
        .SelectMany(f => InstalledPacks.RefsIn(System.Text.Encoding.UTF8.GetString(f.Data))).Distinct(StringComparer.Ordinal);

    private static List<LiteFile> FilesOf(JsonElement demo)
    {
        string id = demo.GetProperty("id").GetString()!;
        List<LiteFile> files = [.. demo.GetProperty("files").EnumerateArray().Select(f => new LiteFile(f.GetString()!, File.ReadAllBytes(Path.Combine(Web, "demos", id, f.GetString()!))))];
        if (demo.TryGetProperty("assets", out JsonElement assets))
        {
            foreach (JsonElement asset in assets.EnumerateArray())
                foreach (JsonElement file in asset.GetProperty("files").EnumerateArray())
                    files.Add(new LiteFile($"{asset.GetProperty("to").GetString()}/{file.GetString()}", File.ReadAllBytes(Path.Combine(Web, "assets", asset.GetProperty("pack").GetString()!, file.GetString()!))));
        }

        return files;
    }

    /// <summary>The demos that play only their own files.</summary>
    /// <returns>Their ids.</returns>
    public static IEnumerable<object[]> OwnSoundDemoIds() => DemoIds().Where(d => !PlaysSharedBank((string)d[0]));

    /// <summary>The demos that play the shared sound bank: built with the library of this machine.</summary>
    /// <returns>Their ids.</returns>
    public static IEnumerable<object[]> SharedBankDemoIds() => DemoIds().Where(d => PlaysSharedBank((string)d[0]));

    private static JsonElement Demo(string id) => Catalog().EnumerateArray().First(d => d.GetProperty("id").GetString() == id);

    private static bool PlaysSharedBank(string id) => FilesOf(Demo(id)).Any(f =>
        (f.Path.EndsWith(".ampleseq", StringComparison.Ordinal) || f.Path.EndsWith(".amplet", StringComparison.Ordinal) || f.Path.EndsWith(".amplec", StringComparison.Ordinal))
        && System.Text.Encoding.UTF8.GetString(f.Data).Contains(LitePolicy.SharedBank, StringComparison.Ordinal));

    [PackTheory(RowPacks = nameof(PacksOfRow))]
    [MemberData(nameof(OwnSoundDemoIds))]
    [Trait("Speed", "Slow")]
    public Task Every_demo_builds_with_the_limits_of_Lite(string id) => BuildsWithTheLimitsOfLite(id, home);

    // #2523: was a silent return where the bank is not installed; each row is Skipped with the reason when a pack the demo names is missing
    [PackTheory(RowPacks = nameof(PacksOfRow))]
    [MemberData(nameof(SharedBankDemoIds))]
    public Task Every_demo_with_the_shared_bank_builds_with_the_limits_of_Lite(string id) =>
        BuildsWithTheLimitsOfLite(id, Ample.Storage.Library.Library.DefaultHome());

    private async Task BuildsWithTheLimitsOfLite(string id, string buildHome)
    {
        JsonElement demo = Demo(id);
        List<LiteFile> files = FilesOf(demo);
        string entry = demo.TryGetProperty("entry", out JsonElement e) ? e.GetString()! : files.First(f => f.Path.EndsWith(".amplet", StringComparison.Ordinal)).Path;
        LiteCheck.Files(entry, files, LiteLimits.Default);
        SpecData spec = Ample.Docs.SpecRoot.At(Root).LoadSpecData();
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, buildHome, entry, files, LiteLimits.Default, new LiteOutputs(), CancellationToken.None);
        Assert.True(result.Ok, string.Join("; ", result.Diagnostics.Where(d => d.Severity == "error").Select(d => $"{d.Code} line {d.Line}: {d.Message}")));
        Assert.InRange(result.AudioSeconds, 3, 240);
        Assert.InRange(result.Seconds, 0, 190);
        // the work folder of this test is its own: in the library of this machine (a demo with the sound bank) other builds work at the same time
        if (buildHome == home) Assert.False(Directory.Exists(LiteWorkspace.WorkRoot(buildHome)) && Directory.GetDirectories(LiteWorkspace.WorkRoot(buildHome)).Length > 0);
    }

    [Fact]
    public void The_catalog_is_complete_and_every_file_of_a_demo_exists()
    {
        JsonElement catalog = Catalog();
        Assert.True(catalog.GetArrayLength() >= 20);
        HashSet<string> ids = [];
        foreach (JsonElement demo in catalog.EnumerateArray())
        {
            Assert.True(ids.Add(demo.GetProperty("id").GetString()!), "an id is used twice");
            Assert.Contains(demo.GetProperty("category").GetString(), Categories);
            Assert.Contains(demo.GetProperty("level").GetString(), Levels);
            Assert.False(string.IsNullOrWhiteSpace(demo.GetProperty("description").GetString()));
            Assert.NotEmpty(FilesOf(demo));
        }
    }

    [Fact]
    public void Every_sound_has_its_licence_and_source_next_to_it_and_is_free_to_share()
    {
        JsonElement index = JsonDocument.Parse(File.ReadAllText(Path.Combine(Web, "assets", "index.json"))).RootElement;
        Assert.True(index.GetArrayLength() >= 1);
        foreach (JsonElement pack in index.EnumerateArray())
        {
            string folder = Path.Combine(Web, "assets", pack.GetProperty("pack").GetString()!);
            Assert.Matches("CC0|public domain|Public domain|own", pack.GetProperty("licence").GetString()!);
            Assert.False(string.IsNullOrWhiteSpace(pack.GetProperty("source").GetString()));
            Assert.True(File.Exists(Path.Combine(folder, "SOURCE.md")) || File.Exists(Path.Combine(folder, "OWN.json")), $"{folder} has no SOURCE.md");
            foreach (JsonElement file in pack.GetProperty("files").EnumerateArray()) Assert.True(File.Exists(Path.Combine(folder, file.GetProperty("file").GetString()!)));
            if (File.Exists(Path.Combine(folder, "SOURCE.md"))) Assert.True(File.Exists(Path.Combine(folder, "LICENSE.txt")), $"{folder} has no LICENSE.txt");
        }

        Assert.True(Directory.GetFiles(Path.Combine(Web, "assets"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) < 20 * 1024 * 1024, "the shared sounds stay small");
    }
}
