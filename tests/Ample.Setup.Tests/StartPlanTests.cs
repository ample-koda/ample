namespace Ample.Setup.Tests;

public class StartPlanTests
{
    [Fact]
    public void With_both_studios_the_choice_decides_where_the_studio_opens()
    {
        StartPlan stairway = StartPlan.For(webPresent: true, nativePresent: true, openInStairway: true, openStudio: true, mode: "fresh");
        Assert.True(stairway.Stairway);
        Assert.False(stairway.Browser);

        StartPlan browser = StartPlan.For(webPresent: true, nativePresent: true, openInStairway: false, openStudio: true, mode: "fresh");
        Assert.False(browser.Stairway);
        Assert.True(browser.Browser);
    }

    [Fact]
    public void With_one_studio_there_is_nothing_to_choose()
    {
        StartPlan onlyWindows = StartPlan.For(webPresent: false, nativePresent: true, openInStairway: false, openStudio: true, mode: "fresh");
        Assert.True(onlyWindows.Stairway);   // whatever the (hidden) choice says
        Assert.False(onlyWindows.Browser);

        StartPlan onlyWeb = StartPlan.For(webPresent: true, nativePresent: false, openInStairway: true, openStudio: true, mode: "fresh");
        Assert.False(onlyWeb.Stairway);      // Stairway is not installed: the choice cannot start it
        Assert.True(onlyWeb.Browser);
    }

    [Fact]
    public void Nothing_is_opened_when_the_box_is_not_ticked()
    {
        StartPlan plan = StartPlan.For(webPresent: true, nativePresent: true, openInStairway: true, openStudio: false, mode: "update");
        Assert.False(plan.Stairway);
        Assert.False(plan.Browser);
        Assert.Null(plan.HubArgumentsWithoutBrowser);
    }

    [Theory]
    [InlineData("fresh", null)]                 // a new install: the hub just starts, nothing to restart
    [InlineData("update", "--restart-main")]    // an update still reaches the running AMPLE, without opening a browser
    [InlineData("reconfigure", "--restart-main")]
    public void Stairway_next_to_the_web_studio_still_lets_the_hub_restart_AMPLE_after_an_update_but_never_opens_the_browser(string mode, string expected)
    {
        StartPlan plan = StartPlan.For(webPresent: true, nativePresent: true, openInStairway: true, openStudio: true, mode: mode);
        Assert.True(plan.Stairway);
        Assert.Equal(expected, plan.HubArgumentsWithoutBrowser);
        Assert.DoesNotContain("--open-studio", plan.HubArgumentsWithoutBrowser ?? string.Empty);
    }
}
