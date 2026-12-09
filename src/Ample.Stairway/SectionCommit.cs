namespace Ample.Stairway;

/// <summary>
/// The commit of one option row of a section in the Properties panel. It takes its target when the row is made (the song, its revision, the block), never from what the panel shows
/// when the commit runs: a box that loses the focus because the panel switched to another block must not write into that block. It sends a text once, so Enter followed by the
/// focus loss is one edit and one step of Undo.
/// </summary>
internal sealed class SectionCommit(SongDocument? target, long revision, string blockName, string path, string current, Action<OwnedPropertyEdit<SongDocument>> raise)
{
    private readonly long revision = target?.Revision ?? 0;
    private string? sent;

    /// <summary>Sends the text as an edit of the row's own block, unless it is what the row already has or was just sent.</summary>
    /// <param name="text">The text of the box.</param>
    public void Commit(string text)
    {
        string trimmed = text.Trim();
        if (target is null || trimmed == current || trimmed == sent) return;
        sent = trimmed;
        raise(new OwnedPropertyEdit<SongDocument>(target, revision, blockName, path, trimmed));
    }
}
