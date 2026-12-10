namespace Ample.Serendipity.Tests;

/// <summary>A hidden view of the song is not made at a check: it is made when it comes into view.</summary>
public sealed class StaleViewTests
{
    [Fact]
    public void A_check_while_hidden_makes_nothing_until_the_view_comes_into_view()
    {
        bool shown = false;
        int made = 0;
        StaleView view = new(() => shown, () => made++);

        view.Checked();
        view.Checked();
        Assert.Equal(0, made);
        Assert.True(view.Stale);

        shown = true;
        view.Refresh();
        Assert.Equal(1, made);
        Assert.False(view.Stale);

        view.Refresh();   // nothing missed: nothing to make
        Assert.Equal(1, made);
    }

    [Fact]
    public void A_check_while_in_view_makes_it_at_once()
    {
        int made = 0;
        StaleView view = new(() => true, () => made++);

        view.Checked();
        Assert.Equal(1, made);
        Assert.False(view.Stale);
    }
}
