using Ample.Core.Abstractions;
using Ample.Storage.Security;

namespace Ample.Storage.Tests;

/// <summary>The number of key rounds in a received <c>encryption.json</c> is limited: two billion rounds kept a core busy for good (security finding 257).</summary>
public sealed class EncryptionRoundsLimitTests
{
    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(ProjectEncryption.MaxIterations + 1)]
    [InlineData(0)]
    [InlineData(-5)]
    public void A_count_of_rounds_outside_the_limit_is_refused_before_any_round_runs(int rounds)
    {
        EncryptionConfig config = ProjectEncryption.Wrap(new byte[32], "a passphrase", DateTimeOffset.UtcNow, iterations: 1000) with { Iterations = rounds };

        AmpleException refused = Assert.Throws<AmpleException>(() => ProjectEncryption.Unwrap(config, "a passphrase"));

        Assert.Equal("AMP5310", refused.DiagnosticCode);
        Assert.Contains("asks for", refused.Message, StringComparison.Ordinal);   // refused by the limit, not by the key that does not open
    }

    [Fact]
    public void A_count_inside_the_limit_still_opens_the_key()
    {
        byte[] key = [.. Enumerable.Range(1, 32).Select(i => (byte)i)];
        EncryptionConfig config = ProjectEncryption.Wrap(key, "a passphrase", DateTimeOffset.UtcNow, iterations: 1000);
        Assert.NotNull(ProjectEncryption.Unwrap(config, "a passphrase"));
    }
}
