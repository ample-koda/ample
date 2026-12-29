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

    [WindowsFact("only Windows refuses to read a file that somebody holds")]
    public void The_toolprint_of_a_plugin_reads_its_folder_once()
    {
        string file = Write("glue.bin", "one");
        InstalledPlugin plugin = new("test-plugin", "Test", "1.0.0", string.Empty, folder, file, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null);
        string print = PluginRender.Toolprint(plugin);
        using FileStream held = new(file, FileMode.Open, FileAccess.Read, FileShare.None);
        Assert.Equal(print, PluginRender.Toolprint(plugin));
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
