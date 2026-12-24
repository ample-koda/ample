using ICSharpCode.AvalonEdit.Document;

namespace Ample.Serendipity.Tests;

/// <summary>A blob block in the editor: one closed fold that says what is hidden.</summary>
public sealed class BlobFoldTests
{
    [Fact]
    public void A_blob_block_folds_closed_and_names_its_size()
    {
        string lines = string.Join('\n', Enumerable.Repeat(new string('A', 100), 40));
        TextDocument document = new("song {\n  tempo 100\n}\n\nblob \"sha256:" + new string('a', 64) + "\" {\n" + lines + "\n}\n");
        DocumentLine header = document.Lines.Single(l => document.GetText(l.Offset, l.Length).StartsWith("blob ", StringComparison.Ordinal));
        var found = CodeEditor.BlobFold(document, header);
        Assert.NotNull(found);
        Assert.True(found!.Value.Fold.DefaultClosed);
        Assert.Contains("metadata blob: content hidden, 2.9 KB", found.Value.Fold.Name, StringComparison.Ordinal);
        Assert.Equal(document.LineCount - 1, found.Value.LastLine);
        Assert.Equal('{', document.GetCharAt(found.Value.Fold.StartOffset));
        Assert.Equal('}', document.GetCharAt(found.Value.Fold.EndOffset - 1));
    }

    [Theory]
    [InlineData("blob \"x\" {\nAAAA\n")]
    [InlineData("block x {\n}\n")]
    public void A_line_that_is_not_a_closed_blob_header_has_no_blob_fold(string text)
    {
        TextDocument document = new(text);
        Assert.Null(CodeEditor.BlobFold(document, document.Lines[0]));
    }
}
