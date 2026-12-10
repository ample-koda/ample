namespace Ample.Serendipity.Tests;

/// <summary>Protects queued property edits from tab switches, later typing and document closure.</summary>
public sealed class OwnedPropertyEditTests
{
    private sealed class Document
    {
        public long Revision { get; set; }
        public string Value { get; set; } = string.Empty;
    }

    [Fact]
    public void Switching_tabs_keeps_the_original_document_as_the_target()
    {
        Document original = new(), other = new();
        OwnedPropertyEdit<Document> edit = new(original, 0, "lead", "gain", "-6 dB");
        bool applied = edit.TryApply(_ => true, doc => doc.Revision, (doc, _, _, value) => doc.Value = value);
        Assert.True(applied);
        Assert.Equal("-6 dB", original.Value);
        Assert.Equal(string.Empty, other.Value);
    }

    [Fact]
    public void A_newer_source_revision_refuses_the_old_edit()
    {
        Document song = new() { Revision = 2, Value = "newer" };
        OwnedPropertyEdit<Document> edit = new(song, 1, "lead", "gain", "older");
        bool applied = edit.TryApply(_ => true, doc => doc.Revision, (doc, _, _, value) => doc.Value = value);
        Assert.False(applied);
        Assert.Equal("newer", song.Value);
    }

    [Fact]
    public void A_closed_document_refuses_the_edit()
    {
        Document song = new();
        OwnedPropertyEdit<Document> edit = new(song, 0, "lead", "gain", "-6 dB");
        bool applied = edit.TryApply(_ => false, doc => doc.Revision, (doc, _, _, value) => doc.Value = value);
        Assert.False(applied);
        Assert.Equal(string.Empty, song.Value);
    }
}
