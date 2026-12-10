namespace Ample.Server.Tests;

/// <summary>A server that others can reach ignores the experimental list of a project unless it was started with --allow-experimental.</summary>
public sealed class ExperimentalCeilingTests
{
    private static ServerOptions Options() => new("p", "a");

    [Fact]
    public void A_server_only_this_computer_reaches_allows_it() => Assert.True(Options().ExperimentalAllowed);

    [Theory]
    [InlineData("login")]
    [InlineData("lite")]
    [InlineData("lan")]
    [InlineData("all")]
    public void A_hosted_server_does_not_unless_it_is_told_to(string how)
    {
        ServerOptions hosted = how switch
        {
            "login" => Options() with { Login = true },
            "lite" => Options() with { LiteOnly = true },
            "lan" => Options() with { AllowLan = true },
            _ => Options() with { AllowAll = true },
        };
        Assert.False(hosted.ExperimentalAllowed);
        Assert.True((hosted with { AllowExperimental = true }).ExperimentalAllowed);
    }
}
