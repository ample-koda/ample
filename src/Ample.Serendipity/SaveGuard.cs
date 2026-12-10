namespace Ample.Serendipity;

/// <summary>The outcome of saving a document snapshot for a close or project switch.</summary>
internal enum SaveResult { Saved, Failed, Changed }

/// <summary>Checks that a successful save still represents the latest editor state.</summary>
internal static class SaveGuard
{
    /// <summary>Returns Changed when the document gained new edits while the write was in flight.</summary>
    public static async Task<SaveResult> SaveAsync(Func<Task<bool>> save, Func<bool> isDirty)
    {
        if (!await save()) return SaveResult.Failed;
        return isDirty() ? SaveResult.Changed : SaveResult.Saved;
    }
}
