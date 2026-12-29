using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Ample.Storage.Package;

namespace Ample.Server.Tests;

/// <summary>Where the samples of a package go: the places of the package, or a folder the person chooses, with what is there already used again and the changed lines shown first.</summary>
public sealed partial class TxReviewTests
{
    private const string Kit = Small + "drums d at 1 for 1 {\n  kit samples/kit   # samples/kit stays in this comment\n  pattern \"kick:x...\"\n}\n"
        + "import-audio b at 1 for 2 {\n  file samples/b.wav\n}\n";

    private static TxSource[] KitFiles() => [WavOf("samples/kit/kick.wav", 100), WavOf("samples/kit/hat.wav", 300), WavOf("samples/b.wav", 440)];

    [Theory]
    [InlineData("samples/new")]
    [InlineData("samples\\new/")]
    public async Task The_samples_go_to_the_chosen_folder_and_the_plan_shows_every_line_that_changes(string folder)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string[] before = Files(s.Root);
        JsonObject plan = Plan(s, Write(KitFiles(), Kit, "in.amplet"), folder);
        Assert.Equal(before, Files(s.Root));   // a plan writes nothing
        Assert.Equal((3, "samples/new", "samples/pkg"), (Int(plan["samples"]!, "count"), plan["samples"]!["folder"]!.GetValue<string>(), plan["samples"]!["suggested"]!.GetValue<string>()));
        Assert.False(plan["options"]!["anyway"]!.GetValue<bool>());
        JsonNode changes = Assert.Single(plan["changes"]!.AsArray())!;
        Assert.Equal(["kit samples/kit   # samples/kit stays in this comment", "file samples/b.wav"], changes["lines"]!.AsArray().Select(l => l!["before"]!.GetValue<string>()));
        Assert.Equal(["kit samples/new/kit   # samples/kit stays in this comment", "file samples/new/b.wav"], changes["lines"]!.AsArray().Select(l => l!["after"]!.GetValue<string>()));
        await IntoAsync(s, folder);
        Assert.Equal(["in.amplet", "samples/new/b.wav", "samples/new/kit/hat.wav", "samples/new/kit/kick.wav"], Files(s.Root).Except(before).Where(f => !f.StartsWith('.')));
        string[] song = (await File.ReadAllTextAsync(At(s, "in.amplet"))).Split('\n');
        foreach (JsonNode? l in changes["lines"]!.AsArray()) Assert.Equal(l!["after"]!.GetValue<string>(), song[Int(l, "line") - 1].Trim());
        await PrepareAsync(s, "full", "in.amplet");   // builds
    }

    [Fact]
    public async Task A_sample_the_project_has_is_used_where_it_is_also_when_a_folder_is_chosen()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await WriteWavAsync(s, "sounds/mine.wav", 440);
        JsonObject plan = Plan(s, Write(KitFiles(), Kit, "in.amplet"), "samples/new");
        Assert.Equal(1, Int(plan["samples"]!, "reused"));
        await IntoAsync(s, "samples/new");
        Assert.Contains("file sounds/mine.wav\n", await File.ReadAllTextAsync(At(s, "in.amplet")), StringComparison.Ordinal);
        Assert.False(File.Exists(At(s, "samples/new/b.wav")));

        // everything is where the song looks for it, with a copy elsewhere: nothing is written and nothing changes
        ProjectSession same = await ProjectAsync("two", 220);
        (string, double)[] there = [("a/copy.wav", 440), ("samples/kit/kick.wav", 100), ("samples/kit/hat.wav", 300), ("samples/b.wav", 440)];
        foreach ((string path, double hertz) in there) await WriteWavAsync(same, path, hertz);
        plan = Plan(same, Path.Combine(work, "pkg.ampletx"), "samples/new");
        Assert.Empty(plan["changes"]!.AsArray());
        Assert.Equal((3, 0), (Int(plan["samples"]!, "reused"), Int(plan["summary"]!, "extract")));
        Assert.True(plan["options"]!["anyway"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_taken_place_in_the_chosen_folder_replaces_nothing_and_stays_in_that_folder()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        await WriteWavAsync(s, "samples/new/kit/kick.wav", 99);
        byte[] mine = await File.ReadAllBytesAsync(At(s, "samples/new/kit/kick.wav"));
        string package = Write(KitFiles(), Kit, "in.amplet");
        await IntoAsync(s, "samples/new");
        Assert.Equal(mine, await File.ReadAllBytesAsync(At(s, "samples/new/kit/kick.wav")));
        Assert.Contains("kit samples/new/pkg/samples/kit ", await File.ReadAllTextAsync(At(s, "in.amplet")), StringComparison.Ordinal);
        Assert.Equal(["hat.wav", "kick.wav"], Directory.GetFiles(At(s, "samples/new/pkg/samples/kit")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(At(s, "imported")));
        Assert.True(File.Exists(package));
        await PrepareAsync(s, "full", "in.amplet");
    }

    [Fact]
    public async Task A_module_follows_its_samples_and_its_lines_are_in_the_preview_too()
    {
        const string Tape = "module tape version 1.0\nample 4\noutput audio clip.audio\n\nimport-audio clip at 1 for 2 {\n  file samples/b.wav\n}\n";
        ProjectSession s = await ProjectAsync("one", 220);
        TxSource[] files = [WavOf("samples/b.wav", 440), Source("modules/tape.module", Tape), Source("data/never-named.txt", "a\n")];
        JsonObject plan = Plan(s, Write(files, Small + "use tape@1.0 as t {\n}\nmaster m {\n  from t.audio -> audio\n}\n", "in.amplet"), "samples/new");
        Assert.Equal("modules/tape.module", Assert.Single(plan["changes"]!.AsArray())!["to"]!.GetValue<string>());
        Assert.Equal(1, Int(plan["samples"]!, "count"));   // a file nothing names stays where it is: the song could not follow it
        await IntoAsync(s, "samples/new");
        Assert.Contains("file samples/new/b.wav\n", await File.ReadAllTextAsync(At(s, "modules/tape.module")), StringComparison.Ordinal);
        Assert.True(File.Exists(At(s, "data/never-named.txt")));
        await PrepareAsync(s, "full", "in.amplet");
    }

    [Fact]
    public async Task A_new_project_takes_the_chosen_folder_too()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string fresh = Path.Combine(work, "fresh");
        using TxPackage p = TxPackage.Open(Write(KitFiles(), Kit, "in.amplet"));
        await TxImport.ApplyAsync(s, p, new(p.FilePath, "new-project", null, fresh, null, null, false, null) { SamplesFolder = "sounds" }, CancellationToken.None);
        Assert.Equal(["in.amplet", "sounds/b.wav", "sounds/kit/hat.wav", "sounds/kit/kick.wav"], Files(fresh).Where(f => !f.StartsWith('.')));
    }

    [Theory]
    [InlineData("../elsewhere")]
    [InlineData("/elsewhere")]
    [InlineData("C:/elsewhere")]
    [InlineData(".ample/samples")]
    [InlineData("out/samples")]
    [InlineData("exports")]
    [InlineData("my samples")]
    [InlineData("a\nfile b")]
    [InlineData("a#b")]
    [InlineData(".")]
    [InlineData(".git/hooks")]
    public async Task A_folder_that_cannot_be_is_refused_and_nothing_is_written(string folder)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write(KitFiles(), Kit, "in.amplet");
        string[] before = Files(work);
        Assert.Throws<AmpleException>(() => Plan(s, path, folder));
        await Assert.ThrowsAsync<AmpleException>(() => IntoAsync(s, folder));
        Assert.Equal(before, Files(work));
    }

    private static int Int(JsonNode of, string name) => of[name]!.GetValue<int>();

    private static JsonObject Plan(ProjectSession s, string package, string? folder)
    {
        using TxPackage p = TxPackage.Open(package);
        return TxImport.Plan(s, p, Request(package, "convert") with { SamplesFolder = folder });
    }

    private async Task IntoAsync(ProjectSession s, string folder)
    {
        using TxPackage p = TxPackage.Open(Path.Combine(work, "pkg.ampletx"));
        await TxImport.ApplyAsync(s, p, Request(p.FilePath, "convert") with { SamplesFolder = folder }, CancellationToken.None);
    }
}
