namespace Ample.Stairway.Tests;

/// <summary>The list rules of the short notices (O1).</summary>
public sealed class ToastListTests
{
    private static readonly DateTime T0 = new(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string[] ComingBack = ["x", "y", "x", "z", "w"];

    [Fact]
    public void At_most_three_are_kept_and_the_oldest_goes_first()
    {
        ToastList list = new();
        foreach (string text in new[] { "a", "b", "c" }) list.Add(text, ToastKind.Info, T0);
        (IReadOnlyList<string> dropped, bool refreshed) = list.Add("d", ToastKind.Info, T0);
        Assert.Equal(["a"], dropped);
        Assert.False(refreshed);
        Assert.Equal(["b", "c", "d"], list.Items.Select(i => i.Text));
    }

    [Fact]
    public void The_same_text_twice_in_a_row_refreshes_instead_of_stacking()
    {
        ToastList list = new();
        list.Add("Saved 1 file.", ToastKind.Info, T0);
        (_, bool refreshed) = list.Add("Saved 1 file.", ToastKind.Info, T0.AddSeconds(3));
        Assert.True(refreshed);
        Assert.Single(list.Items);
        Assert.Equal(0, list.Expire(T0.AddSeconds(6)));   // it was refreshed at 3 s, so it lives until 7 s
        Assert.Equal(1, list.Expire(T0.AddSeconds(7)));
    }

    [Fact]
    public void A_notice_that_fades_after_it_was_dropped_takes_nothing_else_off()
    {
        // review 2026-11-26: the host took a faded or dropped notice off by its text, so a later notice with the same text left the list while it stayed on
        // screen; the list then counted fewer than the screen showed and a fourth notice was drawn
        ToastList list = new();
        list.Add("Saved 1 file.", ToastKind.Info, T0);
        long first = list.NewestId;
        list.Add("Built.", ToastKind.Info, T0);
        list.Add("Saved 1 file.", ToastKind.Info, T0);
        long second = list.NewestId;
        (IReadOnlyList<string> dropped, _) = list.Add("Copied.", ToastKind.Info, T0);
        Assert.Equal(["Saved 1 file."], dropped);
        Assert.NotEqual(first, second);
        Assert.False(list.Remove(first));   // the first one was dropped to make room: its fade on screen takes nothing off
        Assert.Equal(["Built.", "Saved 1 file.", "Copied."], list.Items.Select(i => i.Text));
        Assert.True(list.Remove(second));
        Assert.Equal(["Built.", "Copied."], list.Items.Select(i => i.Text));
    }

    [Fact]
    public void The_host_never_shows_more_than_three_when_a_text_comes_back()
    {
        // the same case on the host itself: x, y, x, z drops the first x; with removal by text the list lost the second x too, and w then made four on screen
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                ToastHost host = new();
                foreach (string text in ComingBack) ToastHost.Show(text);
                Assert.Equal(["x", "z", "w"], host.Texts);
                Assert.Equal(ToastList.MaxShown, host.Count);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Fact]
    public void A_refreshed_notice_keeps_its_id()
    {
        ToastList list = new();
        list.Add("Saved 1 file.", ToastKind.Info, T0);
        long id = list.NewestId;
        list.Add("Saved 1 file.", ToastKind.Info, T0.AddSeconds(1));
        Assert.Equal(id, list.NewestId);
        Assert.True(list.Remove(id));
        Assert.Empty(list.Items);
    }

    [Fact]
    public void A_notice_expires_after_its_lifetime_and_not_before()
    {
        ToastList list = new();
        list.Add("x", ToastKind.Error, T0);
        Assert.Equal(0, list.Expire(T0 + ToastList.Lifetime - TimeSpan.FromMilliseconds(1)));
        Assert.Equal(1, list.Expire(T0 + ToastList.Lifetime));
    }
}
