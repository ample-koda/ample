namespace Ample.Setup.Tests;

public class StartPlanTests
{
    [Fact]
    public void With_both_studios_the_choice_decides_where_the_studio_opens()
    {
        StartPlan serendipity = StartPlan.For(webPresent: true, nativePresent: true, openInSerendipity: true, openStudio: true, mode: "fresh");
        Assert.True(serendipity.Serendipity);
        Assert.False(serendipity.Browser);

        StartPlan browser = StartPlan.For(webPresent: true, nativePresent: true, openInSerendipity: false, openStudio: true, mode: "fresh");
        Assert.False(browser.Serendipity);
        Assert.True(browser.Browser);
    }

    [Fact]
    public void With_one_studio_there_is_nothing_to_choose()
    {
        StartPlan onlyWindows = StartPlan.For(webPresent: false, nativePresent: true, openInSerendipity: false, openStudio: true, mode: "fresh");
        Assert.True(onlyWindows.Serendipity);   // whatever the (hidden) choice says
        Assert.False(onlyWindows.Browser);

        StartPlan onlyWeb = StartPlan.For(webPresent: true, nativePresent: false, openInSerendipity: true, openStudio: true, mode: "fresh");
        Assert.False(onlyWeb.Serendipity);      // Serendipity is not installed: the choice cannot start it
        Assert.True(onlyWeb.Browser);
    }

    [Fact]
    public void Nothing_is_opened_when_the_box_is_not_ticked()
    {
        StartPlan plan = StartPlan.For(webPresent: true, nativePresent: true, openInSerendipity: true, openStudio: false, mode: "update");
        Assert.False(plan.Serendipity);
        Assert.False(plan.Browser);
        Assert.Null(plan.HubArgumentsWithoutBrowser);
    }

    [Theory]
    [InlineData("fresh", null)]                 // a new install: the hub just starts, nothing to restart
    [InlineData("update", "--restart-main")]    // an update still reaches the running AMPLE, without opening a browser
    [InlineData("reconfigure", "--restart-main")]
    public void Serendipity_next_to_the_web_studio_still_lets_the_hub_restart_AMPLE_after_an_update_but_never_opens_the_browser(string mode, string expected)
    {
        StartPlan plan = StartPlan.For(webPresent: true, nativePresent: true, openInSerendipity: true, openStudio: true, mode: mode);
        Assert.True(plan.Serendipity);
        Assert.Equal(expected, plan.HubArgumentsWithoutBrowser);
        Assert.DoesNotContain("--open-studio", plan.HubArgumentsWithoutBrowser ?? string.Empty);
    }
}
