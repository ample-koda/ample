namespace Ample.Serendipity;

/// <summary>
/// An open file as its editor shows it at one moment. A request takes them along, so the assistant works on what the person sees and not on the last save; an
/// accept takes them again, so a proposal never replaces what was typed since.
/// </summary>
/// <param name="Path">The file, relative to the project (with /).</param>
/// <param name="Text">The text in the editor.</param>
/// <param name="Dirty">Whether it differs from the file on the disk.</param>
/// <param name="TakeProposal">The person saw both texts and chose the one of the proposal for this file.</param>
public sealed record AssistantEditor(string Path, string Text, bool Dirty, bool TakeProposal = false);

/// <summary>A change that belongs in an open editor as one step that Undo takes back; the file on the disk is not touched.</summary>
/// <param name="Path">The file, relative to the project.</param>
/// <param name="Before">The text of the editor the change was made for.</param>
/// <param name="Text">The text with the change in it.</param>
public sealed record AssistantEdit(string Path, string Before, string Text);

/// <summary>The person and the assistant changed the same lines of a file. Nothing was changed: the person chooses.</summary>
/// <param name="Path">The file, relative to the project.</param>
/// <param name="Mine">The text in the editor.</param>
/// <param name="Proposed">The text of the proposal.</param>
public sealed record AssistantConflict(string Path, string Mine, string Proposed);

/// <summary>
/// Takes a proposal over with the open editors in view (Koda, the Assistant panel and live mode all go through here). Called on the thread of the window; the
/// work on the files runs beside it.
/// </summary>
public static class AssistantTaking
{
    /// <summary>Accepts what was shown. When a file was changed by both, the person is asked, and only a file they choose the proposal for is accepted after that.</summary>
    /// <param name="backend">The assistant.</param>
    /// <param name="id">The task.</param>
    /// <param name="shown">The changes as they were shown.</param>
    /// <param name="editors">The open files as they are now, or null.</param>
    /// <param name="choose">Asks which text stays: true for the proposal. Null leaves the conflict as it is (it stays proposed).</param>
    /// <returns>What happened.</returns>
    public static async Task<AssistantAccepted> AcceptAsync(
        IAssistantBackend backend, string id, IReadOnlyList<AssistantChange> shown, Func<IReadOnlyList<AssistantEditor>>? editors, Func<AssistantConflict, bool>? choose)
    {
        ArgumentNullException.ThrowIfNull(backend);
        IReadOnlyList<AssistantEditor> open = editors?.Invoke() ?? [];
        AssistantAccepted first = await Task.Run(() => backend.AcceptAsync(id, shown, CancellationToken.None, open));
        if (first.Conflicts.Count == 0 || choose is null) return first;

        HashSet<string> chosen = [.. first.Conflicts.Where(choose).Select(c => c.Path)];
        if (chosen.Count == 0) return first;

        // the answer is for the two texts that were shown: a file that was typed in while the question was open is compared again, not replaced
        Dictionary<string, string> seen = first.Conflicts.ToDictionary(c => c.Path, c => c.Mine, StringComparer.Ordinal);
        IReadOnlyList<AssistantEditor> now =
            [.. (editors?.Invoke() ?? []).Select(e => chosen.Contains(e.Path) && e.Text == seen[e.Path] ? e with { TakeProposal = true } : e)];
        IReadOnlyList<AssistantChange> again = [.. shown.Where(c => chosen.Contains(c.Path))];
        AssistantAccepted second = await Task.Run(() => backend.AcceptAsync(id, again, CancellationToken.None, now));
        IReadOnlyList<AssistantConflict> open2 = [.. first.Conflicts.Where(c => !chosen.Contains(c.Path)), .. second.Conflicts];
        return new AssistantAccepted([.. first.Paths, .. second.Paths], first.Count == 0 ? second.Message : first.Message + " " + second.Message)
        {
            Edits = [.. first.Edits, .. second.Edits],
            Conflicts = open2,
        };
    }

    /// <summary>A change whose editor was closed before it could take it: it is kept as a recovery draft, which is offered when the file is opened again.</summary>
    /// <param name="drafts">The drafts of the project.</param>
    /// <param name="edit">The change.</param>
    /// <param name="saved">The text of the file on the disk, or null when there is none.</param>
    /// <param name="at">When.</param>
    /// <returns>What to tell the person.</returns>
    public static string KeepForLater(RecoveryDrafts drafts, AssistantEdit edit, string? saved, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        ArgumentNullException.ThrowIfNull(edit);
        return $"{edit.Path} was closed before the change could be put in it. " + (drafts.Save(edit.Path, saved ?? string.Empty, edit.Text, at)
            ? "A draft with the change was kept: open the file to get it."
            : "A draft could not be kept: copy the text with the change from here.");
    }

    /// <summary>
    /// The text an editor gets for a change that was made for another state of it: the change on top of what is there now. Null when the same lines were changed.
    /// </summary>
    /// <param name="edit">The change.</param>
    /// <param name="now">The text of the editor now.</param>
    /// <returns>The text, or null.</returns>
    public static string? Into(AssistantEdit edit, string now)
    {
        ArgumentNullException.ThrowIfNull(edit);
        return now == edit.Before ? edit.Text : AiDiff.MergeInto(edit.Before, now, edit.Text);
    }
}
