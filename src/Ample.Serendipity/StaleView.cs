namespace Ample.Serendipity;

/// <summary>A view of the song that is made again only while it is in view: a check that comes while it is hidden marks it, and it shows the song when it comes into view.</summary>
/// <param name="visible">Says whether the view is in view now.</param>
/// <param name="show">Makes the view from the song as it is now.</param>
internal sealed class StaleView(Func<bool> visible, Action show)
{
    /// <summary>Gets whether the view missed a check while it was hidden.</summary>
    public bool Stale { get; private set; }

    /// <summary>A check ended: the view is made now when it is in view, else it is marked.</summary>
    public void Checked()
    {
        if (visible()) Show();
        else Stale = true;
    }

    /// <summary>The view came into view (or something needs it as the song is now): it is made if it missed a check.</summary>
    public void Refresh()
    {
        if (Stale) Show();
    }

    private void Show()
    {
        Stale = false;
        show();
    }
}
