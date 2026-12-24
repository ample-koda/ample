#nullable enable annotations
using System.Security.Cryptography;

namespace Ample.Setup.Tests;

/// <summary>
/// The system-wide copy of the plugin is there as a whole or not at all (security finding 179): a failure at any step gives the old VLC back, and a run that is
/// stopped at any step is made good by the next one.
/// </summary>
public sealed class VlcCopyTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-vlc-copy-").FullName;
    private readonly string vlc;

    public VlcCopyTests()
    {
        vlc = Path.Combine(root, "VLC");
        Write("VLC/vlc.exe", "vlc");
        Write("VLC/plugins/demux/libavi_plugin.dll", "avi");
        Write("VLC/plugins/plugins.dat", "cache of before");
    }

    public void Dispose() => Directory.Delete(root, true);

    private void Write(string path, string text)
    {
        string full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    // the AMPLE folder of one version, with its list
    private SetupFiles Version(string name)
    {
        string text = string.Empty;
        foreach (string path in new[]
        {
            "vlc-plugin/plugins/vlc3-x64/" + VlcCopy.ModuleName, "vlc-plugin/ample/ample-vlc-host.exe", "vlc-plugin/ample/only-" + name + ".dll",
            "spec/a.json", "docs/sub/b.md",
        })
        {
            Write(name + "/" + path, name + " " + path);
            byte[] data = File.ReadAllBytes(Path.Combine(root, name, path));
            text += Convert.ToHexStringLower(SHA256.HashData(data)) + "  " + data.Length + "  " + path + "\n";
        }

        return SetupFiles.Parse(text);
    }

    private string Install(string version, Action<string>? before = null, string? cacheProblem = null) =>
        new VlcCopy(vlc, () => Cache(version, cacheProblem), before).Install(Version(version), Path.Combine(root, version), "vlc-plugin/plugins/vlc3-x64/" + VlcCopy.ModuleName, (_, _) => { });

    private string Remove(Action<string>? before = null) => new VlcCopy(vlc, () => Cache("none", null), before).Remove((_, _) => { });

    private string? Cache(string what, string? problem)
    {
        File.WriteAllText(Path.Combine(vlc, "plugins", "plugins.dat"), "cache with " + what);
        return problem;
    }

    // every file of the VLC folder with its text
    private string Seen(bool work = true) => string.Join('\n', Directory.EnumerateFiles(vlc, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
        .Where(f => work || !f.StartsWith(Path.Combine(vlc, VlcCopy.WorkFolder), StringComparison.Ordinal))
        .Select(f => Path.GetRelativePath(vlc, f).Replace('\\', '/') + "=" + File.ReadAllText(f)));

    [Fact]
    public void Installing_renewing_and_removing_leaves_exactly_what_belongs_there()
    {
        string before = Seen();
        Assert.Null(Install("one"));
        Assert.Contains("ample/only-one.dll", Seen(), StringComparison.Ordinal);
        Assert.Contains("ample/docs/sub/b.md=one", Seen(), StringComparison.Ordinal);
        Assert.Null(Install("two"));
        string renewed = Seen();
        Assert.DoesNotContain("one", renewed, StringComparison.Ordinal);   // also a file that only the older version had is gone
        Assert.Contains("plugins/demux/" + VlcCopy.ModuleName + "=two", renewed, StringComparison.Ordinal);
        Assert.Contains("plugins/plugins.dat=cache with two", renewed, StringComparison.Ordinal);
        Assert.DoesNotContain(VlcCopy.WorkFolder, renewed, StringComparison.Ordinal);
        Assert.Null(Remove());
        Assert.Equal(before.Replace("cache of before", "cache with none", StringComparison.Ordinal), Seen());
        Assert.Null(Remove());
    }

    /// <summary>A source file that changes after the first ones were copied (the check of all files first did not see that) changes nothing in VLC.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_that_changes_during_the_copy_leaves_vlc_as_it_was(bool renew)
    {
        if (renew) Assert.Null(Install("one"));
        string before = Seen();
        Assert.Throws<InvalidDataException>(() => Install("two", step => { if (step == "copy spec/a.json") Write("two/spec/a.json", "evil"); }));
        Assert.Equal(before, Seen());
    }

    [Fact]
    public void A_cache_that_cannot_be_made_gives_the_old_files_and_the_old_cache_back()
    {
        Assert.Null(Install("one"));
        string before = Seen();
        Assert.StartsWith("no cache Nothing was changed", Assert.Throws<IOException>(() => Install("two", null, "no cache")).Message, StringComparison.Ordinal);
        Assert.Equal(before, Seen());
    }

    public static TheoryData<bool, string> Cases => new() { { false, "install" }, { true, "install" }, { true, "remove" }, { false, "remove-module" } };

    /// <summary>At every step: an error there, and the program that ends there. The work after a stop is stopped at every step as well.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void A_failure_or_a_stop_at_any_step_never_leaves_a_half_plugin(bool installed, string act)
    {
        void Act(Action<string>? before)
        {
            if (act == "install") Install("two", before);
            else Remove(before);
        }

        void Fresh()
        {
            foreach (string part in new[] { "ample", VlcCopy.WorkFolder }) if (Directory.Exists(Path.Combine(vlc, part))) Directory.Delete(Path.Combine(vlc, part), true);
            File.Delete(Path.Combine(vlc, "plugins", "demux", VlcCopy.ModuleName));
            Write("VLC/plugins/plugins.dat", "cache of before");
            if (installed) Assert.Null(Install("one"));
            if (act == "remove-module") Write("VLC/plugins/demux/" + VlcCopy.ModuleName, "a module alone");
        }

        Fresh();
        string old = Seen();
        List<string> steps = [];
        Act(steps.Add);
        string done = Seen();
        Assert.NotEqual(old, done);
        Assert.True(steps.Count > 5, string.Join(", ", steps));

        for (int at = 0; at < steps.Count; at++)
        {
            string name = act + " at " + steps[at];
            Fresh();
            int step = 0;
            Exception? failed = Record.Exception(() => Act(_ => { if (step++ == at) throw new IOException("disk"); }));
            // only the tidying after "done" may fail without a word: the new state stands
            if (failed is null) { Assert.Equal(done, Seen(work: false)); Assert.True(at > steps.IndexOf("write done"), name); }
            else Assert.Equal(old, Seen());

            // stopped there, then stopped at each step of the next run, then a run that goes through
            for (int second = 0; ; second++)
            {
                Fresh();
                step = 0;
                Assert.Throws<VlcCopy.StoppedException>(() => Act(_ => { if (step++ == at) throw new VlcCopy.StoppedException(); }));
                step = 0;
                bool stopped = Record.Exception(() => new VlcCopy(vlc, () => null, _ => { if (step++ == second) throw new VlcCopy.StoppedException(); }).Recover()) is VlcCopy.StoppedException;
                new VlcCopy(vlc, () => null).Recover();
                string now = Seen();
                Assert.True(now == old || (now == done && at > steps.IndexOf("write done")), name + ", then at " + second + ":\n" + now);
                if (!stopped || at <= steps.IndexOf("write the state")) break;   // before the state is written the next run has only a folder to delete
            }

            Act(null);   // and the same act works afterwards
            Assert.Equal(done, Seen());
        }
    }

    /// <summary>The work folder goes file by file: a stop in the middle of that leaves half of the old plugin there, and it must not come back.</summary>
    [Fact]
    public void A_stop_while_the_work_folder_is_deleted_never_brings_the_old_plugin_back()
    {
        Install("one");
        string work = Path.Combine(vlc, VlcCopy.WorkFolder);
        Assert.Throws<VlcCopy.StoppedException>(() => Install("two", step =>
        {
            if (step != "delete " + VlcCopy.WorkFolder) return;
            File.Delete(Path.Combine(work, "done"));
            Directory.Delete(Path.Combine(work, "old-host", "docs"), true);
            throw new VlcCopy.StoppedException();
        }));
        string renewed = Seen(work: false);
        Assert.Contains("ample/only-two.dll", renewed, StringComparison.Ordinal);
        new VlcCopy(vlc, () => null).Recover();
        Assert.Equal(renewed, Seen());
    }

    [Fact]
    public void A_folder_that_ample_did_not_make_is_left_alone()
    {
        Write("VLC/ample/mine.txt", "of the person");
        string before = Seen();
        Assert.Contains("was not made by AMPLE", Install("one"), StringComparison.Ordinal);
        Assert.Contains("was not made by AMPLE", Remove(), StringComparison.Ordinal);
        Assert.Equal(before, Seen());
    }
}
