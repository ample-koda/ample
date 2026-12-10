namespace Ample.Core.Tests;

/// <summary>The checkpoint store clears out only its own files: nothing it did not write, and nothing behind a link that leads out of its folder.</summary>
public sealed class CheckpointDiskLinkTests
{
    [Fact]
    public void Trimming_leaves_files_behind_a_junction_and_files_the_store_did_not_write()
    {
        if (!OperatingSystem.IsWindows()) return;   // a junction; a symbolic link elsewhere needs the same rule and is not tested here
        string root = Path.Combine(Path.GetTempPath(), "ample-ckp-link-" + Guid.NewGuid().ToString("N"));
        string store = Path.Combine(root, "pulse-state"), outside = Path.Combine(root, "outside");
        Directory.CreateDirectory(Path.Combine(store, "state"));
        Directory.CreateDirectory(outside);
        string mine = Path.Combine(outside, "mine.ckp"), foreign = Path.Combine(store, "state", "notes.txt");
        File.WriteAllBytes(mine, new byte[4096]);
        File.WriteAllBytes(foreign, new byte[4096]);
        System.Diagnostics.ProcessStartInfo link = new("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in new[] { "/c", "mklink", "/J", Path.Combine(store, "state", "ab"), outside }) link.ArgumentList.Add(a);   // paths made here, no outside input
        using (System.Diagnostics.Process made = System.Diagnostics.Process.Start(link)!) made.WaitForExit();
        Assert.True(File.Exists(Path.Combine(store, "state", "ab", "mine.ckp")), "the junction was not made");

        CheckpointDisk disk = new(store, 600);   // a budget that one state passes
        for (int i = 0; i < 8; i++)
        {
            long[] state = [.. Enumerable.Range(0, 32).Select(k => (long)((k * 7919) + i))];
            disk.StoreState(StateLedger.HashOf(state), state);
        }

        Assert.True(File.Exists(mine), "a file behind the junction was removed");
        Assert.True(File.Exists(foreign), "a file the store did not write was removed");
        Directory.Delete(Path.Combine(store, "state", "ab"));   // the link itself, not what it points at
        Directory.Delete(root, recursive: true);
    }
}
