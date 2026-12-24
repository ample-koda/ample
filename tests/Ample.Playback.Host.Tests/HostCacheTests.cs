namespace Ample.Playback.Host.Tests;

public class HostCacheTests
{
    private static string Scratch() => Path.Combine(Path.GetTempPath(), "ample-hostcache-" + Guid.NewGuid().ToString("N"));

    /// <summary>Pins: a good full path is made and used, with the cap given (or the default one).</summary>
    [Fact]
    public void A_full_path_is_made_and_used()
    {
        string folder = Scratch();
        try
        {
            List<string> told = [];
            (string? used, long cap) = HostCache.Resolve(folder, 1234, told.Add);
            Assert.Equal(Path.GetFullPath(folder), used);
            Assert.Equal(1234, cap);
            Assert.True(Directory.Exists(folder));
            Assert.Empty(told);
            Assert.Equal(HostCache.DefaultBytes, HostCache.Resolve(folder, null, told.Add).Bytes);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Pins: a relative path, a NUL, a name that is a file and a cap of 0 each run without a cache and say so once; none throws.</summary>
    [Theory]
    [InlineData("relative/folder")]
    [InlineData("C:\\x\0y")]
    [InlineData("FILE")]
    [InlineData("ZERO")]
    public void A_refused_cache_runs_without_one_and_says_so_once(string asked)
    {
        string file = Path.GetTempFileName();
        try
        {
            string? folder = asked == "FILE" ? file : asked == "ZERO" ? Scratch() : asked;
            long? bytes = asked == "ZERO" ? 0 : null;
            List<string> told = [];
            (string? used, _) = HostCache.Resolve(folder, bytes, told.Add);
            Assert.Null(used);
            Assert.Single(told);
            Assert.StartsWith("the cache is off", told[0], StringComparison.Ordinal);
            Assert.False(asked == "ZERO" && Directory.Exists(folder!), "a folder was made for a cache that is off");
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>Pins: no --cache means the per-user default folder.</summary>
    [Fact]
    public void No_folder_given_means_the_user_cache_folder()
    {
        string? folder = HostCache.DefaultFolder();
        Assert.NotNull(folder);
        Assert.EndsWith(Path.Combine("ample", "vlc-host-cache"), folder, StringComparison.Ordinal);
        Assert.True(Path.IsPathFullyQualified(folder));
    }

    /// <summary>Pins: the request carries the host's folder and a cap by default.</summary>
    [Fact]
    public void The_request_has_no_folder_until_the_host_gives_one()
    {
        PlaybackOpenRequest request = new("x.amplet");
        Assert.Null(request.CacheFolder);
        Assert.Equal(HostCache.DefaultBytes, request.CacheBytes);
    }
}
