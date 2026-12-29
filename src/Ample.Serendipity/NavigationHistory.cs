namespace Ample.Serendipity;

/// <summary>A place in the Studio that Back can return to.</summary>
/// <param name="Document">The open document.</param>
/// <param name="View">The view of a song (<see cref="SongDocument.ViewIndex"/>); 0 for another file.</param>
/// <param name="Block">The chosen block, or null.</param>
/// <param name="Group">The group that is open on the board, or null.</param>
internal sealed record NavPlace(object Document, int View, string? Block, string? Group)
{
    /// <summary>The number of the piano roll view: there another block is another place, because the roll shows its notes.</summary>
    internal const int Roll = 3;

    /// <summary>Whether this is the same place; elsewhere than in the piano roll the chosen block does not count.</summary>
    /// <param name="other">The other place.</param>
    /// <returns>True for the same place.</returns>
    public bool SameAs(NavPlace other) =>
        ReferenceEquals(Document, other.Document) && View == other.View && Group == other.Group && (View != Roll || Block == other.Block);
}

/// <summary>
/// Where the person was, as the Back and Forward of a browser. A place that is not there any more (a closed file, a removed block, a hidden view) is passed over and dropped. Pure.
/// </summary>
internal sealed class NavigationHistory
{
    /// <summary>The most places kept in one direction.</summary>
    internal const int Most = 50;

    private readonly List<NavPlace> back = [];
    private readonly List<NavPlace> forward = [];

    /// <summary>Gets the place where the person is, or null.</summary>
    public NavPlace? Current { get; private set; }

    /// <summary>Notes where the person is now; a new place ends the way forward.</summary>
    /// <param name="place">The place.</param>
    public void Visit(NavPlace place)
    {
        if (Current is { } was && !was.SameAs(place))
        {
            back.Add(was);
            if (back.Count > Most) back.RemoveAt(0);
            forward.Clear();
        }

        Current = place;
    }

    /// <summary>Says where a step really ended, when the view shows something else than was asked. It is no new place.</summary>
    /// <param name="place">The place.</param>
    public void Settle(NavPlace place) => Current = place;

    /// <summary>Goes back.</summary>
    /// <param name="isThere">Whether a place can still be shown.</param>
    /// <returns>The place to show, or null when there is none.</returns>
    public NavPlace? Back(Func<NavPlace, bool> isThere) => Step(back, forward, isThere);

    /// <summary>Goes forward again after <see cref="Back"/>.</summary>
    /// <param name="isThere">Whether a place can still be shown.</param>
    /// <returns>The place to show, or null when there is none.</returns>
    public NavPlace? Forward(Func<NavPlace, bool> isThere) => Step(forward, back, isThere);

    /// <summary>Drops the places of documents that are closed, so that they do not stay in memory.</summary>
    /// <param name="isOpen">Whether a document is open.</param>
    public void Forget(Func<object, bool> isOpen)
    {
        back.RemoveAll(p => !isOpen(p.Document));
        forward.RemoveAll(p => !isOpen(p.Document));
        if (Current is { } here && !isOpen(here.Document)) Current = null;
    }

    private NavPlace? Step(List<NavPlace> from, List<NavPlace> to, Func<NavPlace, bool> isThere)
    {
        while (from.Count > 0)
        {
            NavPlace next = from[^1];
            from.RemoveAt(from.Count - 1);
            // the same place can follow itself once what stood between is dropped
            if (!isThere(next) || Current?.SameAs(next) == true) continue;
            if (Current is { } here) to.Add(here);
            Current = next;
            return next;
        }

        return null;
    }
}
