using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The hash that names a take and a running plugin: a folder that did not change is not read again, and one that did is.</summary>
public sealed class PluginFolderHashTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-folder-hash-").FullName;
    private readonly string other = Directory.CreateTempSubdirectory("ample-folder-hash-").FullName;

    [WindowsFact("only Windows refuses to read a file that somebody holds")]
    public void An_unchanged_folder_is_not_read_again()
    {
        string file = Write("glue.bin", "one");
        string hash = StandardPlugins.HashOnce(folder);
        Assert.Equal(StandardPlugins.Hash(folder), hash);
        using FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Throws<IOException>(() => StandardPlugins.Hash(folder));   // whoever decides whether the files may run reads them
        Assert.Equal(hash, StandardPlugins.HashOnce(folder));
    }

    [Fact]
    public void A_changed_added_renamed_or_removed_file_is_another_hash()
    {
        string file = Write("glue.bin", "one");
        List<string> seen = [StandardPlugins.HashOnce(folder)];
        Next(() =>
        {
            File.WriteAllText(file, "two");   // the same size
            File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
        });
        Next(() => Write("sub/more.bin", "more"));
        Next(() => File.Move(file, Path.Combine(folder, "other.bin")));
        Next(() => File.Delete(Path.Combine(folder, "sub", "more.bin")));

        void Next(Action change)
        {
            change();
            string hash = StandardPlugins.HashOnce(folder);
            Assert.Equal(StandardPlugins.Hash(folder), hash);
            Assert.DoesNotContain(hash, seen);
            seen.Add(hash);
        }
    }

    [Fact]
    public void A_replaced_file_of_the_same_size_and_time_is_another_hash_after_a_scan()
    {
        InstalledPlugin plugin = Plugin(Write("glue.bin", "one"));
        string print = PluginRender.Toolprint(plugin);
        Over("two");
        StandardPlugins.ForgetHashes();   // what a scan of the plugins does
        Assert.NotEqual(print, PluginRender.Toolprint(plugin));
        Assert.Equal(StandardPlugins.Hash(folder), StandardPlugins.HashOnce(folder));
    }

    [Fact]
    public void A_replaced_file_of_the_same_size_and_time_is_another_hash_once_the_start_of_the_plugin_read_it()
    {
        InstalledPlugin plugin = Plugin(Write("glue.bin", "one"));
        string print = PluginRender.Toolprint(plugin);
        Over("two");
        PluginApprovals none = new(Path.Combine(folder, "..", Path.GetFileName(folder) + "-approved.json"));
        Assert.Throws<AmpleException>(() => none.Hold(plugin));   // it was not approved: the bytes were read to say so
        Assert.NotEqual(print, PluginRender.Toolprint(plugin));
    }

    [Fact]
    public void A_scan_forgets_what_the_files_were()
    {
        InstalledPlugin plugin = Plugin(Write("glue.bin", "one"));
        string print = PluginRender.Toolprint(plugin);
        Over("two");
        PluginCatalog.Scan();
        Assert.NotEqual(print, PluginRender.Toolprint(plugin));
    }

    [WindowsFact("only Windows refuses to read a file that somebody holds")]
    public void The_toolprint_of_a_plugin_reads_its_folder_once()
    {
        string file = Write("glue.bin", "one");
        InstalledPlugin plugin = new("test-plugin", "Test", "1.0.0", string.Empty, folder, file, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);
        string print = PluginRender.Toolprint(plugin);
        using FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(print, PluginRender.Toolprint(plugin));
    }

    /// <summary>An approval stands for every file: security finding, the files after the 2000th were left out of the hash without a word.</summary>
    [Fact]
    public void A_change_in_the_last_of_many_files_is_another_hash_and_ends_the_approval()
    {
        Many(2001);
        InstalledPlugin plugin = Plugin(Path.Combine(folder, "f0000.bin"));
        PluginApprovals approvals = new(Path.Combine(other, "approved.json"));
        approvals.Approve(plugin);
        Assert.True(approvals.Allows(plugin));
        string hash = StandardPlugins.Hash(folder), once = StandardPlugins.HashOnce(folder);
        Assert.Equal(hash, once);

        File.WriteAllText(Path.Combine(folder, "f2000.bin"), "changed");
        Assert.NotEqual(once, StandardPlugins.HashOnce(folder));
        Assert.NotEqual(hash, StandardPlugins.Hash(folder));
        Assert.False(approvals.Allows(plugin));
        Assert.Equal("AMP5006", Assert.Throws<AmpleException>(() => approvals.Hold(plugin)).DiagnosticCode);
    }

    [Fact]
    public void A_folder_with_more_files_than_the_limit_is_refused_and_not_read_in_part()
    {
        string version = Path.Combine(other, "test-plugin", "1.0.0");
        Directory.CreateDirectory(version);
        File.WriteAllText(Path.Combine(version, "plugin.json"), "{}");
        Many(StandardPlugins.MaxFiles - 1, version);
        Assert.Equal(64, StandardPlugins.Hash(version).Length);   // at the limit: every file is read
        Assert.DoesNotContain("files", Assert.Single(StandardPlugins.Discover(other).Problems), StringComparison.Ordinal);   // refused for its manifest only

        File.WriteAllText(Path.Combine(version, "one-more.bin"), string.Empty);
        Assert.Equal("AMP5270", Assert.Throws<AmpleException>(() => StandardPlugins.Hash(version)).DiagnosticCode);
        Assert.Equal("AMP5270", Assert.Throws<AmpleException>(() => StandardPlugins.HashOnce(version)).DiagnosticCode);
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = StandardPlugins.Discover(other);
        Assert.Empty(plugins);
        Assert.Contains("more than 5000 files", Assert.Single(problems), StringComparison.Ordinal);
    }

    /// <summary>The hash of a folder is the one of before: approvals and stored takes keep it.</summary>
    [Fact]
    public void The_hash_is_the_names_and_the_bytes_in_the_order_of_the_names()
    {
        Write("sub/b.bin", "two");
        Write("a.bin", "one");
        string want = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("a.bin\nonesub/b.bin\ntwo"u8));
        Assert.Equal(want, StandardPlugins.Hash(folder));
    }

    private void Many(int count, string? into = null)
    {
        for (int i = 0; i < count; i++) File.WriteAllText(Path.Combine(into ?? folder, $"f{i:D4}.bin"), string.Empty);
    }

    private InstalledPlugin Plugin(string program) =>
        new("test-plugin", "Test", "1.0.0", string.Empty, folder, program, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);

    // the bytes in the same file: its name, size, time and birth stay as they were
    private void Over(string text)
    {
        string file = Path.Combine(folder, "glue.bin");
        DateTime time = File.GetLastWriteTimeUtc(file);
        using (FileStream stream = new(file, FileMode.Open, FileAccess.Write)) stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
        File.SetLastWriteTimeUtc(file, time);
    }

    public void Dispose()
    {
        Directory.Delete(folder, true);
        Directory.Delete(other, true);
    }

    private string Write(string name, string text)
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return file;
    }
}
