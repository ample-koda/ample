using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>B8: the checks and the words of the embed, extract and detach actions of a component instance.</summary>
public sealed class ComponentSourceActionsTests
{
    private static string Project()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-b8-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Theory]
    [InlineData("components/fx.amplec")]
    [InlineData("fx.AMPLEC")]
    public void A_new_amplec_file_inside_the_project_is_accepted(string file)
    {
        string root = Project();
        try
        {
            (string? full, string? error) = ComponentSourceActions.ExtractTarget(root, file);
            Assert.Null(error);
            Assert.StartsWith(Path.GetFullPath(root), Path.GetFullPath(full!), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("fx.txt")]
    [InlineData("")]
    [InlineData("../outside.amplec")]
    [InlineData("a/../../outside.amplec")]
    [InlineData("C:/outside.amplec")]
    [InlineData("/abs.amplec")]
    [InlineData(".ample/x.amplec")]
    [InlineData("./.AMPLE/x.amplec")]
    [InlineData("a/../.ample/x.amplec")]
    [InlineData(@"components\..\..\x.amplec")]
    public void A_path_that_leaves_the_project_or_is_private_or_is_not_amplec_is_refused(string file)
    {
        string root = Project();
        try
        {
            (string? full, string? error) = ComponentSourceActions.ExtractTarget(root, file);
            Assert.Null(full);
            Assert.False(string.IsNullOrEmpty(error));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void An_existing_file_is_never_overwritten()
    {
        string root = Project();
        try
        {
            File.WriteAllText(Path.Combine(root, "fx.amplec"), "x");
            Assert.Null(ComponentSourceActions.ExtractTarget(root, "fx.amplec").Full);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_embed_preview_says_what_is_written_what_is_there_and_what_differs()
    {
        IReadOnlyList<string> lines = ComponentSourceActions.PreviewLines(new EmbeddingPreview(["a 1.0.0"], ["b 1.0.0"], ["c 2.0.0"]));
        Assert.Equal(3, lines.Count);
        Assert.Contains("Will be written: a 1.0.0.", lines[0], StringComparison.Ordinal);
        Assert.Contains("same code", lines[1], StringComparison.Ordinal);
        Assert.Contains("stops the embed", lines[2], StringComparison.Ordinal);
        Assert.Equal("Nothing new will be written.", Assert.Single(ComponentSourceActions.PreviewLines(new EmbeddingPreview([], [], []))));
    }
}
