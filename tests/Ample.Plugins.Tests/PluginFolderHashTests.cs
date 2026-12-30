using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The hash that names a take and a running plugin: a folder that did not change is not read again, and one that did is.</summary>
public sealed class PluginFolderHashTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-folder-hash-").FullName;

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

    public void Dispose() => Directory.Delete(folder, true);

    private string Write(string name, string text)
    {
        string file = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        return file;
    }
}
