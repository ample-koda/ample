using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;
using Ample.Storage.Package;

namespace Ample.Server.Tests;

/// <summary>An import does what the plan on the screen says, or nothing.</summary>
public sealed partial class TxReviewTests
{
    private static JsonObject PlanOf(ProjectSession s, TxImportRequest request)
    {
        using TxPackage p = TxPackage.Open(request.Package);
        return TxImport.Plan(s, p, request);
    }

    private static string Print(ProjectSession s, TxImportRequest request) => PlanOf(s, request)["fingerprint"]!.GetValue<string>();

    private static async Task ApplyAsync(ProjectSession s, TxImportRequest request)
    {
        using TxPackage p = TxPackage.Open(request.Package);
        await TxImport.ApplyAsync(s, p, request, CancellationToken.None);
    }

    [Theory]
    [InlineData("a file of the package")]
    [InlineData("the manifest")]
    [InlineData("a file in its place")]
    [InlineData("the same file elsewhere")]
    [InlineData("the song in its place")]
    [InlineData("another choice")]
    public async Task An_import_that_is_not_the_one_that_was_shown_writes_nothing(string change)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        TxImportRequest request = Request(Write([Source("data/a.txt", "a\n")], Small, "in.amplet"), "anyway");
        string shown = Print(s, request);
        switch (change)
        {
            case "a file of the package": Again(() => Write([Source("data/a.txt", "b\n")], Small, "in.amplet")); break;
            case "the manifest": Again(() => Write([Source("data/a.txt", "a\n")], Small, "in.amplet", "{\"project\":{\"name\":\"other\"}}")); break;
            case "a file in its place": await PutAsync("data/a.txt", "mine\n"); break;
            case "the same file elsewhere": await PutAsync("mine/b.txt", "a\n"); break;
            case "the song in its place": await PutAsync("in.amplet", "mine\n"); break;
            default: request = request with { SongName = "other.amplet" }; break;
        }

        string[] before = Files(s.Root);
        Assert.Equal("AMP5447", (await Assert.ThrowsAsync<AmpleException>(() => ApplyAsync(s, request with { Shown = shown }))).DiagnosticCode);
        Assert.Equal(before, Files(s.Root));
        JsonObject now = PlanOf(s, request);
        request = request with { Mode = now["options"]!["convert"]!.GetValue<bool>() ? "convert" : "anyway", Shown = now["fingerprint"]!.GetValue<string>() };
        await ApplyAsync(s, request);   // the way of importing is no part of the plan
        Assert.NotEqual(before, Files(s.Root));

        void Again(Func<string> write)
        {
            File.Delete(request.Package);
            write();
        }

        async Task PutAsync(string place, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(s, place))!);
            await File.WriteAllTextAsync(At(s, place), text);
        }
    }

    // the song would point at a file that is not the one of the package, and the record would call it identical
    [Theory]
    [InlineData("data/a.txt", false)]
    [InlineData("data/a.txt", true)]
    [InlineData("mine/b.txt", false)]
    [InlineData("mine/b.txt", true)]
    public async Task A_file_of_the_project_that_is_used_again_and_changes_while_the_import_works_stops_it(string place, bool removed)
    {
        ProjectSession s = await ProjectAsync("one", 220);
        Directory.CreateDirectory(Path.GetDirectoryName(At(s, place))!);
        await File.WriteAllTextAsync(At(s, place), "a\n");
        TxImportRequest request = Request(Write([Source("data/a.txt", "a\n"), Source("data/new.txt", "n\n")], Small, "in.amplet"), "convert");
        Assert.Equal(place == "data/a.txt" ? "same" : "relink", PlanOf(s, request)["assets"]![0]!["action"]!.GetValue<string>());
        TxImportJournal.Staged.Value = () =>
        {
            if (removed) File.Delete(At(s, place));
            else File.WriteAllText(At(s, place), "b\n");
        };
        try
        {
            Assert.Equal("AMP5447", (await Assert.ThrowsAsync<AmpleException>(() => ApplyAsync(s, request))).DiagnosticCode);
        }
        finally
        {
            TxImportJournal.Staged.Value = null;
        }

        Assert.False(File.Exists(At(s, "data/new.txt")));
        Assert.False(File.Exists(At(s, "in.amplet")));
        Assert.Empty(TxImportJournal.Pending(s.Root));
        await ApplyAsync(s, request);
        Assert.Equal("n\n", await File.ReadAllTextAsync(At(s, "data/new.txt")));
    }

    [Fact]
    public async Task The_plan_of_a_new_project_is_another_one_than_that_of_the_open_project()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([Source("data/a.txt", "a\n")], Small, "in.amplet");
        Directory.CreateDirectory(At(s, "data"));
        await File.WriteAllTextAsync(At(s, "data/a.txt"), "a\n");
        TxImportRequest here = Request(path, "anyway"), fresh = Request(path, "new-project", Path.Combine(work, "fresh"));
        Assert.Equal("same", PlanOf(s, here)["assets"]![0]!["action"]!.GetValue<string>());
        Assert.Equal("extract", PlanOf(s, fresh)["assets"]!.AsArray().Single(a => a!["path"]!.GetValue<string>() == "data/a.txt")!["action"]!.GetValue<string>());
        Assert.Equal("AMP5447", (await Assert.ThrowsAsync<AmpleException>(() => ApplyAsync(s, fresh with { Shown = Print(s, here) }))).DiagnosticCode);
        Assert.False(Directory.Exists(Path.Combine(work, "fresh")));
        await ApplyAsync(s, fresh with { Shown = Print(s, fresh) });
        Assert.True(File.Exists(Path.Combine(work, "fresh", "data", "a.txt")));
    }

    [Fact]
    public async Task What_cannot_be_imported_is_not_offered_as_a_new_project_either()
    {
        ProjectSession s = await ProjectAsync("one", 220);
        string path = Write([], Small, "in.amplet", "{\"dependencies\":{\"blocks\":[{\"type\":\"no-such-block\",\"name\":\"x\"}]}}");
        JsonObject plan = PlanOf(s, Request(path, "anyway"));
        Assert.False(plan["compatible"]!.GetValue<bool>());
        Assert.All((string[])["anyway", "convert", "newProject"], way => Assert.False(plan["options"]![way]!.GetValue<bool>()));
        TxImportRequest fresh = Request(path, "new-project", Path.Combine(work, "fresh"));
        Assert.Equal("AMP5444", (await Assert.ThrowsAsync<AmpleException>(() => ApplyAsync(s, fresh))).DiagnosticCode);
    }
}
