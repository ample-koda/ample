using System.IO;
using System.Windows.Controls;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>Plugin work that nobody awaits comes back to the thread of the window before it touches a control.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class WindowAsideTests
{
    private static readonly string[] Names = ["AMPLE_PLUGIN_SCAN_FOLDERS", "AMPLE_PLUGIN_APPROVALS", "AMPLE_PLUGIN_PATH"];

    [Fact]
    public void The_plugins_window_lists_the_files_it_finds()
    {
        string folder = Directory.CreateTempSubdirectory("ample-plugin-window-").FullName;
        string?[] before = [.. Names.Select(Environment.GetEnvironmentVariable)];
        try
        {
            // nothing of this computer is read or written
            foreach (string name in Names) Environment.SetEnvironmentVariable(name, Path.Combine(folder, name));
            PluginApprovals approvals = new(Path.Combine(folder, "AMPLE_PLUGIN_APPROVALS"));
            approvals.Approve("clap", new string('a', 64), "Zed.clap");
            WpfThread.Run(() =>
            {
                // the list of the computer is read once per process, so a test before this one can have chosen its file
                using IDisposable own = PluginApprovals.Use(approvals);
                PluginManagerWindow window = new();
                ListBox files = ((Grid)window.Content).Children.OfType<ListBox>().Single(l => l.SelectionMode == SelectionMode.Extended);
                WpfThread.PumpUntil(() => files.Items.Count > 0, 0, 15_000, "the list of the plugin files; " + PluginAside.LastError);
                Assert.Equal(["Zed.clap"], files.Items.OfType<ApprovalRow>().Select(r => r.Name));
            });
        }
        finally
        {
            for (int i = 0; i < Names.Length; i++) Environment.SetEnvironmentVariable(Names[i], before[i]);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Work_goes_on_at_the_thread_of_the_window_after_each_wait_and_a_failure_is_told_there() => WpfThread.Run(() =>
    {
        TextBlock text = new();
        string told = string.Empty;
        WindowAside.Start(
            text,
            async () =>
            {
                text.Text = "started";
                // test-pattern-ok: only so that the work ends on another thread; no check depends on the 20 ms
                await Task.Run(() => Thread.Sleep(20)).ConfigureAwait(true);
                text.Text = "done";
                throw new IOException("no disk");
            },
            "test",
            ex => told = text.Text + ": " + ex.Message);
        WpfThread.PumpUntil(() => told.Length > 0, 0, 10_000);
        Assert.Equal("done: no disk", told);
    });

    [Fact]
    public void The_studio_starts_plugin_work_only_in_the_way_that_may_touch_a_control()
    {
        string studio = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string[] direct = [.. Directory.EnumerateFiles(studio, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("PluginAside.Start(", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f)!)];
        Assert.Equal(["WindowAside.cs"], direct);
    }
}
