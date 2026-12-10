namespace Ample.Server.Tests;

/// <summary>A build error names folders of this machine (AMP5350) only on a server that only this machine reaches.</summary>
public sealed class ProjectPathsShownTests
{
    private static ServerOptions Options() => new("p", "a");

    [Fact]
    public void A_server_only_this_computer_reaches_shows_them() => Assert.True(Options().ShowProjectPaths);

    [Theory]
    [InlineData("login")]
    [InlineData("lite")]
    [InlineData("lan")]
    [InlineData("all")]
    public void A_server_others_reach_does_not(string how)
    {
        ServerOptions hosted = how switch
        {
            "login" => Options() with { Login = true },
            "lite" => Options() with { LiteOnly = true },
            "lan" => Options() with { AllowLan = true },
            _ => Options() with { AllowAll = true },
        };
        Assert.False(hosted.ShowProjectPaths);
        Assert.False((hosted with { AllowExperimental = true }).ShowProjectPaths);
    }
}
