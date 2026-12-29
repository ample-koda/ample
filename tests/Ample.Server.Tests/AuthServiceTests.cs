
namespace Ample.Server.Tests;

public sealed class AuthServiceTests : IDisposable
{
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-auth-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(home)) Directory.Delete(home, true);
    }

    [Fact]
    public void Nothing_is_loaded_until_a_password_was_set()
    {
        Assert.Null(AuthService.Load(home));
    }

    [Fact]
    public void A_short_password_is_refused()
    {
        Assert.Throws<ArgumentException>(() => AuthService.SetPassword(home, "koda", "short"));
    }

    [Fact]
    public void Only_a_hash_is_stored_and_the_right_credentials_give_a_session()
    {
        AuthService.SetPassword(home, "koda", "a-long-password");
        Assert.DoesNotContain("a-long-password", File.ReadAllText(AuthService.FilePath(home)));
        AuthService auth = AuthService.Load(home)!;
        string? token = auth.TryLogin("c1", "koda", "a-long-password", out bool locked);
        Assert.NotNull(token);
        Assert.False(locked);
        Assert.True(auth.IsSession(token!));
        auth.Logout(token!);
        Assert.False(auth.IsSession(token!));
        Assert.False(auth.IsSession("not-a-session"));
    }

    [Fact]
    public void A_changed_password_counts_at_once_and_ends_the_sessions_of_before()
    {
        AuthService.SetPassword(home, "koda", "the-old-password");
        AuthService auth = AuthService.Load(home)!;
        string before = auth.TryLogin("c1", "koda", "the-old-password", out _)!;
        Assert.True(auth.IsSession(before));

        AuthService.SetPassword(home, "koda", "a-new-password-of-another-length");
        File.SetLastWriteTimeUtc(AuthService.FilePath(home), DateTime.UtcNow.AddSeconds(5));   // a clock with coarse steps gives both files one time
        Assert.False(auth.IsSession(before));
        Assert.Null(auth.TryLogin("c1", "koda", "the-old-password", out _));
        string after = auth.TryLogin("c1", "koda", "a-new-password-of-another-length", out _)!;
        Assert.True(auth.IsSession(after));
        Assert.False(auth.IsSession(before));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_password_file_that_is_gone_or_damaged_lets_nobody_in(bool damaged)
    {
        AuthService.SetPassword(home, "koda", "a-long-password");
        AuthService auth = AuthService.Load(home)!;
        string token = auth.TryLogin("c1", "koda", "a-long-password", out _)!;
        if (damaged) File.WriteAllText(AuthService.FilePath(home), "{");
        else File.Delete(AuthService.FilePath(home));
        Assert.False(auth.IsSession(token));
        Assert.Null(auth.TryLogin("c1", "koda", "a-long-password", out _));
        AuthService.SetPassword(home, "koda", "a-long-password");
        Assert.NotNull(auth.TryLogin("c1", "koda", "a-long-password", out _));
        Assert.False(auth.IsSession(token));
    }

    [Fact]
    public void Wrong_credentials_fail_and_five_failures_lock_the_caller_out()
    {
        AuthService.SetPassword(home, "koda", "a-long-password");
        AuthService auth = AuthService.Load(home)!;
        Assert.Null(auth.TryLogin("c1", "koda", "wrong-password", out _));
        Assert.Null(auth.TryLogin("c1", "other", "a-long-password", out _));
        for (int i = 0; i < 3; i++) Assert.Null(auth.TryLogin("c1", "koda", "wrong-password", out _));
        Assert.Null(auth.TryLogin("c1", "koda", "a-long-password", out bool locked));
        Assert.True(locked);
        Assert.NotNull(auth.TryLogin("c2", "koda", "a-long-password", out _));
    }

    [Fact]
    public void Guesses_from_a_fresh_address_each_time_are_stopped_in_total()
    {
        AuthService.SetPassword(home, "koda", "a-long-password");
        AuthService auth = AuthService.Load(home)!;
        for (int i = 0; i < AuthService.MaxAttemptsInTotal; i++)
        {
            Assert.Null(auth.TryLogin("198.51.100." + i, "koda", "wrong-password-" + i, out bool each));
            Assert.False(each);
        }

        // every address is new, yet the total is spent: even the right password waits
        Assert.Null(auth.TryLogin("198.51.100.250", "koda", "a-long-password", out bool locked));
        Assert.True(locked);
    }
}
