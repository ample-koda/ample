using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The file actions of the Solution Explorer: every path through one set of rules (no way out of the project, not into the private folder, not through a link),
/// and new folder, new file, duplicate, rename with the references following, move and delete through the journal.
/// </summary>
public sealed class ProjectFilesTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    // the file actions record a Redux step that is written in the background after the session is closed: the folder is removed once it is free
    private static async Task DeleteWhenFreeAsync(string folder)
    {
        for (int attempt = 0; attempt < 50 && Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                await Task.Delay(100);
            }
            catch (UnauthorizedAccessException)
            {
                await Task.Delay(100);
            }
        }
    }

    [Theory]
    [InlineData("../outside.wav")]
    [InlineData("a/../../outside.wav")]
    [InlineData("..\\outside.wav")]
    [InlineData(".ample/project.json")]
    [InlineData("./.ample/project.json")]
    [InlineData("a/../.ample/x")]
    [InlineData(".AMPLE/x")]
    [InlineData("AMPLE~1/x")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("CON")]
    [InlineData("a:b")]
    [InlineData("")]
    public void A_path_that_leaves_the_project_or_names_the_private_folder_is_refused(string relative)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-rules-" + Guid.NewGuid().ToString("N"));
        Assert.Throws<AmpleException>(() => ProjectPathRules.Resolve(root, relative));
    }

    [Fact]
    public void A_path_inside_a_junction_is_refused_even_when_the_junction_points_inside_the_project()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-rules-" + Guid.NewGuid().ToString("N"));
        string outside = Path.Combine(Path.GetTempPath(), "ample-rules-out-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "real"));
            Directory.CreateDirectory(outside);
            // junctions need no special right on Windows (a symbolic link does), so the test always runs there
            Assert.True(Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "inner"), Path.Combine(root, "real")), "junction inner");
            Assert.True(Ample.Audio.IO.Junction.TryCreate(Path.Combine(root, "away"), outside), "junction away");
            Assert.Throws<AmpleException>(() => ProjectPathRules.Resolve(root, "inner/x.wav"));
            Assert.Throws<AmpleException>(() => ProjectPathRules.Resolve(root, "away/x.wav"));
            Assert.Throws<AmpleException>(() => ProjectPathRules.Resolve(root, "inner"));
            Assert.Equal(Path.Combine(root, "real", "x.wav"), ProjectPathRules.Resolve(root, "real/x.wav"));
            Assert.Null(ProjectPathRules.RelativeOf(root, Path.Combine(root, "inner", "x.wav")));
        }
        finally
        {
            foreach (string link in new[] { Path.Combine(root, "inner"), Path.Combine(root, "away") })
            {
                if (Directory.Exists(link)) Directory.Delete(link);   // the link only, never what it points at
            }

            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(outside)) Directory.Delete(outside, recursive: true);
        }
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" beat", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData(".ample", false)]
    [InlineData(".hidden", false)]
    [InlineData("name.", false)]
    [InlineData("NUL.wav", false)]
    [InlineData("what?.wav", false)]
    [InlineData("C:x", false)]
    [InlineData("kick drum.wav", true)]
    [InlineData("verse (take 2).amplet", true)]
    public void A_typed_name_is_one_plain_segment(string name, bool good) => Assert.Equal(good, ProjectPathRules.NameProblem(name) is null);

    [Fact]
    public void The_helpers_of_a_selection_take_the_outermost_paths_copy_names_and_refuse_a_move_into_itself()
    {
        Assert.Equal(["a", "b/c.wav"], ProjectPathRules.Outermost(["a/x.wav", "a", "b/c.wav", "a/d/e.wav", "A"]));
        Assert.Equal("beat copy.wav", ProjectPathRules.CopyName("beat.wav", _ => false));
        Assert.Equal("beat copy 3.wav", ProjectPathRules.CopyName("beat.wav", n => n is "beat copy.wav" or "beat copy 2.wav"));
        Assert.Equal("samples copy", ProjectPathRules.CopyName("samples", _ => false));
        Assert.NotNull(ProjectPathRules.MoveProblem("a", "a/b"));
        Assert.NotNull(ProjectPathRules.MoveProblem("a", "a"));
        Assert.NotNull(ProjectPathRules.MoveProblem("x/y.wav", "x"));
        Assert.Null(ProjectPathRules.MoveProblem("x/y.wav", string.Empty));
        Assert.Null(ProjectPathRules.MoveProblem("ab.wav", "a"));   // "ab" is not inside "a"
        Assert.Equal("x/y", ProjectPathRules.FolderOf("x/y/z.wav"));
        Assert.Equal(string.Empty, ProjectPathRules.FolderOf("z.wav"));
    }

    [Fact]
    public async Task A_rename_moves_the_file_and_the_songs_that_name_it_follow_and_the_preview_shows_the_lines_first()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-files-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string root = session.ProjectRoot;
            Directory.CreateDirectory(Path.Combine(root, "samples"));
            await File.WriteAllBytesAsync(Path.Combine(root, "samples", "kick.wav"), [1, 2, 3]);
            string song = Path.Combine(root, "beat.amplet");
            await File.WriteAllTextAsync(song, "composition \"b\" { ample 1  tempo 120 }\n\nimport-audio k {\n  file samples/kick.wav\n}\n");

            ProjectMove move = session.PlanMove("samples/kick.wav", "samples/boom.wav");
            PathEditAssert(move, "beat.amplet", "samples/boom.wav");
            Assert.True(File.Exists(Path.Combine(root, "samples", "kick.wav")));   // a preview changes nothing

            IReadOnlyList<string> followed = await session.MoveAsync(move);

            Assert.Equal(["beat.amplet"], followed);
            Assert.False(File.Exists(Path.Combine(root, "samples", "kick.wav")));
            Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(Path.Combine(root, "samples", "boom.wav")));
            Assert.Contains("file samples/boom.wav", await File.ReadAllTextAsync(song), StringComparison.Ordinal);

            ProjectMove plain = session.PlanMove("samples/boom.wav", "samples/bam.wav", refactor: false);
            Assert.Empty(plain.Plan.Edits);
            await session.MoveAsync(plain);
            Assert.Contains("file samples/boom.wav", await File.ReadAllTextAsync(song), StringComparison.Ordinal);   // "move only the file"
        }
        finally
        {
            await DeleteWhenFreeAsync(folder);
        }
    }

    private static void PathEditAssert(ProjectMove move, string file, string newPath)
    {
        Ample.Storage.Projects.PathEdit edit = Assert.Single(move.Plan.Edits);
        Assert.Equal(file, edit.File);
        Assert.Contains(newPath, edit.New, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_destination_that_is_taken_or_inside_the_moved_folder_is_refused_and_nothing_moves()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-files-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string root = session.ProjectRoot;
            Directory.CreateDirectory(Path.Combine(root, "a", "b"));
            await File.WriteAllTextAsync(Path.Combine(root, "a", "x.txt"), "x");
            await File.WriteAllTextAsync(Path.Combine(root, "y.txt"), "y");

            Assert.Throws<AmpleException>(() => session.PlanMove("y.txt", "a/X.TXT"));   // the same name in another case is taken on Windows
            Assert.Throws<AmpleException>(() => session.PlanMove("a", "a/b/a"));
            Assert.Throws<AmpleException>(() => session.PlanMove("y.txt", "../y.txt"));
            Assert.Throws<AmpleException>(() => session.PlanMove("y.txt", ".ample/y.txt"));
            Assert.True(File.Exists(Path.Combine(root, "y.txt")));
        }
        finally
        {
            await DeleteWhenFreeAsync(folder);
        }
    }

    [Fact]
    public async Task New_folder_new_file_duplicate_and_delete_go_through_the_journal()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-files-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string root = session.ProjectRoot;

            Assert.Equal("loops", await session.CreateFolderAsync(string.Empty, "loops"));
            await Assert.ThrowsAsync<AmpleException>(() => session.CreateFolderAsync(string.Empty, "LOOPS"));
            await Assert.ThrowsAsync<AmpleException>(() => session.CreateFolderAsync(string.Empty, "../out"));
            string lyrics = await session.NewFileAsync("lyrics", "verse one", "loops");
            Assert.Equal("loops/verse one.lrc", lyrics);
            Assert.StartsWith("[ti:verse one]", await File.ReadAllTextAsync(Path.Combine(root, "loops", "verse one.lrc")), StringComparison.Ordinal);

            string copy = await session.DuplicateAsync("loops");
            Assert.Equal("loops copy", copy);
            Assert.True(File.Exists(Path.Combine(root, "loops copy", "verse one.lrc")));

            int deleted = await session.DeleteAsync(["loops copy/verse one.lrc", "loops copy", "loops"]);
            Assert.Equal(2, deleted);
            Assert.False(Directory.Exists(Path.Combine(root, "loops")));
            Assert.False(Directory.Exists(Path.Combine(root, "loops copy")));
            await Assert.ThrowsAsync<AmpleException>(() => session.DeleteAsync([".ample"]));
            Assert.True(Directory.Exists(Path.Combine(root, ".ample")));
            string journal = Path.Combine(root, ".ample", "blackbox");
            Assert.True(Directory.Exists(journal), "the actions are in the black box journal");
        }
        finally
        {
            await DeleteWhenFreeAsync(folder);
        }
    }

    [Fact]
    public async Task Where_used_lists_the_lines_that_name_a_file_and_changes_nothing()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-files-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string root = session.ProjectRoot;
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), [0]);
            string text = "composition \"b\" { ample 1  tempo 120 }\n\nimport-audio k {\n  file hit.wav\n}\n";
            await File.WriteAllTextAsync(Path.Combine(root, "beat.amplet"), text);

            Ample.Storage.Projects.PathEdit use = Assert.Single(session.WhereUsed("hit.wav"));
            Assert.Equal(("beat.amplet", 4), (use.File, use.Line));
            Assert.Equal(text, await File.ReadAllTextAsync(Path.Combine(root, "beat.amplet")));
        }
        finally
        {
            await DeleteWhenFreeAsync(folder);
        }
    }
}
