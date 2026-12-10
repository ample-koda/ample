namespace Ample.Serendipity;

/// <summary>
/// The commit of one option row of a section in the Properties panel. It takes its target when the row is made (the song, the block),
/// never from what the panel shows when the commit runs: a box that loses the focus because the panel switched to another block
/// must not write into that block. It reads the revision of the panel when it commits (a kept panel moves it on) and sends a text
/// once per revision, so Enter followed by the focus loss is one edit and one step of Undo, while a retry after a refused edit
/// (the song had changed) is sent again.
/// </summary>
internal sealed class SectionCommit(
    SongDocument? target,
    Func<long> revision,
    string blockName,
    string path,
    string current,
    Action<OwnedPropertyEdit<SongDocument>> raise)
{
    private string? sent;
    private long sentAt;

    /// <summary>Sends the text as an edit of the row's own block, unless it is what the row already has or was just sent.</summary>
    /// <param name="text">The text of the box.</param>
    public void Commit(string text)
    {
        string trimmed = text.Trim();
        long now = revision();
        if (target is null || trimmed == current || (trimmed == sent && now == sentAt)) return;
        sent = trimmed;
        sentAt = now;
        raise(new OwnedPropertyEdit<SongDocument>(target, now, blockName, path, trimmed));
    }
}
