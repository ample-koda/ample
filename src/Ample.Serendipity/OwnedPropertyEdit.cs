namespace Ample.Serendipity;

/// <summary>A queued property edit with its original document identity and source revision.</summary>
internal sealed record OwnedPropertyEdit<T>(T Owner, long Revision, string Block, string Parameter, string Value)
    where T : class
{
    /// <summary>Applies only while the original document is open and its text is unchanged.</summary>
    public bool TryApply(Func<T, bool> isOpen, Func<T, long> revision, Action<T, string, string, string> apply)
    {
        if (!isOpen(Owner) || revision(Owner) != Revision) return false;
        apply(Owner, Block, Parameter, Value);
        return true;
    }
}
