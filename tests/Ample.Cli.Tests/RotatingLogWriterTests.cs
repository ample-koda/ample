namespace Ample.Cli.Tests;

public sealed class RotatingLogWriterTests
{
    [Theory]
    [InlineData("Authorization: Bearer abcdef0123456789", "Authorization: ***")]
    [InlineData("login password=hunter2 user=alice", "login password=*** user=alice")]
    [InlineData("{\"token\":\"abc.def\"}", "{\"token\":\"***\"}")]
    [InlineData("key sk-abcdefghijklmnop used", "key *** used")]
    [InlineData("sent bearer ABCDEFGH12345678 now", "sent bearer *** now")]
    [InlineData("no password for alice on this server", "no password for alice on this server")]
    [InlineData("built 3 blocks in 2 s", "built 3 blocks in 2 s")]
    public void Secrets_are_masked_and_ordinary_lines_are_untouched(string line, string expected)
    {
        Assert.Equal(expected, RotatingLogWriter.Redact(line));
    }

    [Fact]
    public void A_secret_never_reaches_the_log_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ample-log-" + Guid.NewGuid().ToString("N"));
        string file = Path.Combine(dir, "log.txt");
        try
        {
            using (RotatingLogWriter writer = new(file, null))
            {
                writer.WriteLine("token=SuperSecretValue123 ok");
            }

            string text = File.ReadAllText(file);
            Assert.DoesNotContain("SuperSecretValue123", text, StringComparison.Ordinal);
            Assert.Contains("token=*** ok", text, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
