using System.IO;
using System.Windows.Threading;
using Ample.Serendipity.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>The window of a plugin of the tracker, opened by the panel itself. No window is on the screen: the program of the plugin only says that it has one.</summary>
public sealed class TrackerPluginWindowTests
{
    // each start does what the file "mode" says then
    private const string Program = """
        const fs = require('fs'), dir = process.argv[2], mode = fs.readFileSync(dir + '/mode', 'utf8');
        let buf = Buffer.alloc(0);
        const json = (o, then) => { const p = Buffer.from(JSON.stringify(o)), h = Buffer.alloc(5); h.writeUInt32LE(p.length, 0); h[4] = 1; process.stdout.write(Buffer.concat([h, p]), then); };
        const gone = () => { fs.writeFileSync(dir + '/gone', ''); process.exit(1); };
        process.stdin.on('end', () => process.exit(0));
        process.stdin.on('data', d => {
          buf = Buffer.concat([buf, d]);
          while (buf.length >= 5 && buf.length >= 5 + buf.readUInt32LE(0)) {
            const len = buf.readUInt32LE(0), m = JSON.parse(buf.subarray(5, 5 + len).toString());
            buf = buf.subarray(5 + len);
            if (m.type === 'hello') json({ type: 'hello', standard: '0.2' });
            else if (m.type === 'setup') {
              fs.writeFileSync(dir + '/set-up', '');
              if (mode === 'does not start') process.exit(1);
              else if (mode === 'starts late' || mode.startsWith('crashes')) setTimeout(() => json({ type: 'ready', latency: 0, tail: 0, buses: [] }), 500);
              else json({ type: 'ready', latency: 0, tail: 0, buses: [] });
            }
            else if (m.type === 'gui.open') {
              if (mode === 'refuses') json({ type: 'gui.closed' });
              else if (mode === 'crashes') json({ type: 'gui.size', width: 100, height: 100 }, gone);
              else if (mode === 'crashes at once') gone();
              else json({ type: 'gui.size', width: 100, height: 100 });
            }
          }
        });
        setTimeout(() => process.exit(0), 60000);
        """;

    // Pins: the panel listened for the end of the window only after the plugin had started, so a window that was gone by then kept its slot and could not be opened again
    [Theory]
    [InlineData("does not start", "did not open")]
    [InlineData("refuses", "gave no window")]
    [InlineData("crashes at once", "gave no window")]
    [InlineData("crashes", "")]
    [InlineData("starts late", "")]
    public void The_window_opens_again_after_one_that_did_not_last(string mode, string says)
    {
        string folder = Directory.CreateTempSubdirectory("ample-tracker-window-").FullName;
        try
        {
            string script = Path.Combine(folder, "plugin.js"), file = Path.Combine(folder, "x.dll");
            File.WriteAllText(script, Program);
            File.WriteAllText(file, "a plugin");
            InstalledPlugin plugin = new("legacy.x", "X", "1.0.0", string.Empty, folder, Node(), [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
            {
                Arguments = [script, folder],
                Foreign = new ForeignPlugin("legacy", file, ForeignPlugins.HashFile(file), 0, "AMPT", "1.0.0", "x", 64, true, true, []),
            };
            PluginApprovals approvals = new(Path.Combine(folder, "approvals.json"));
            approvals.Approve(plugin);
            using IDisposable use = PluginApprovals.Use(approvals);
            TrackerStudioRig.Block("plug", rig =>
            {
                rig.View.ShowPanel("Plugins");
                TrackerPluginPanel panel = rig.View.PanelOf<TrackerPluginPanel>();
                panel.Installed = () => [plugin];
                rig.View.Controller.Slot = 1;
                rig.OneStep(() => rig.View.Controller.Host.SetBlock!([("plugin1.mix", "50%")], "Plugin 1: mix"));   // so that it looks again
                panel.Refresh();
                WpfThread.PumpUntil(() => panel.Ready, 0, 20_000, "the plugin is found: " + panel.Says);

                Mode(mode);
                Task opens = panel.OpenAsync();
                if (mode is not "refuses" and not "does not start") WpfThread.PumpUntil(() => File.Exists(Path.Combine(folder, "set-up")), 0, 20_000, "the plugin starts");
                if (mode == "starts late") panel.CloseWindows();   // the workspace closes while the plugin starts
                if (mode.StartsWith("crashes", StringComparison.Ordinal))
                {
                    // the thread of the window stands still meanwhile, so the end comes before the panel listens
                    Assert.True(SpinWait.SpinUntil(() => File.Exists(Path.Combine(folder, "gone")), TimeSpan.FromSeconds(20)), "the plugin did not end");
                    Thread.Sleep(300);   // test-pattern-ok: so that the end is heard; with less the end only comes later, and the check is the same
                }

                TrackerStudioRig.Wait(opens);
                WpfThread.PumpUntil(() => !panel.HasWindow(1), 0, 10_000, "the slot is free");
                Assert.Contains(says, panel.Says, StringComparison.Ordinal);

                Mode("opens");
                TrackerStudioRig.Wait(panel.OpenAsync());
                Assert.True(panel.HasWindow(1), panel.Says);
                panel.CloseWindows();
                Assert.False(panel.HasWindow(1));
            });
        }
        finally
        {
            SpinWait.SpinUntil(() => Deleted(folder), TimeSpan.FromSeconds(10));   // until the program ended
        }

        void Mode(string now) => File.WriteAllText(Path.Combine(folder, "mode"), now);
    }

    // Pins: a save asked the plugin and wrote a file, and then wrote into the song without a look at what had happened meanwhile: an old state went over a newer one
    [Theory]
    [InlineData("the window closes", true)]
    [InlineData("the workspace closes", false)]
    [InlineData("the slot is opened again", false)]
    [InlineData("the slot gets another plugin", false)]
    [InlineData("the block gets another module", false)]
    [InlineData("nothing", true)]
    public void A_save_on_its_way_writes_only_for_the_window_it_belongs_to(string meanwhile, bool writes) => WithPanel((rig, panel, started) =>
    {
        panel.Resting = TimeSpan.Zero;
        TrackerStudioRig.Wait(panel.OpenAsync());
        Held first = Assert.Single(started);
        first.Handle.TellState();
        WpfThread.PumpUntil(() => first.Asked == 1, 0, 20_000, "the plugin is asked");
        switch (meanwhile)
        {
            case "the window closes":
                first.Handle.Close();
                Settle();
                Assert.True(panel.HasWindow(1));   // until what was on its way is kept
                break;
            case "the workspace closes":
                panel.CloseWindows();
                break;
            case "the slot is opened again":
                panel.CloseWindows();
                TrackerStudioRig.Wait(panel.OpenAsync());
                Assert.Equal(2, started.Count);
                break;
            case "the slot gets another plugin":
                rig.View.Controller.Host.SetBlock!([("plugin1.id", "legacy.other")], "Plugin 1: id");
                break;
            case "the block gets another module":
                rig.Song!.SourceEditor.ReplaceChanged(rig.Text.Replace("plug.ampletracker", "plug-two.ampletracker", StringComparison.Ordinal));
                break;
        }

        rig.View.Controller.Refresh();
        rig.Idle();
        string before = rig.Text;
        first.Answer.SetResult(new PluginAnswer([1, 2, 3], new Dictionary<string, double>(), new HashSet<string>()));
        if (writes) WpfThread.PumpUntil(() => rig.Text != before, 0, 20_000, "the state is kept");
        else TrackerStudioRig.Wait(panel.Saved);
        rig.Idle();
        Assert.Equal(writes, rig.Text.Contains("state sha256:", StringComparison.Ordinal));
        if (!writes) Assert.Equal(before, rig.Text);
        if (meanwhile != "the window closes") return;
        WpfThread.PumpUntil(() => !panel.HasWindow(1), 0, 20_000, "the slot is free");
        Assert.True(first.Ended);
    });

    // Pins: as above, for what still stood in the timer when the window closed, and for what the plugin says after that
    [Fact]
    public void What_waits_when_the_window_closes_is_kept_once_and_nothing_after_it() => WithPanel((rig, panel, started) =>
    {
        panel.Resting = TimeSpan.FromHours(1);
        TrackerStudioRig.Wait(panel.OpenAsync());
        Held first = Assert.Single(started);
        first.Handle.TellState();
        Settle();
        Assert.Equal(0, first.Asked);
        first.Handle.Close();
        WpfThread.PumpUntil(() => first.Asked == 1, 0, 20_000, "the plugin is asked");
        first.Handle.TellState();   // it says more after the close
        first.Answer.SetResult(new PluginAnswer([1, 2, 3], new Dictionary<string, double>(), new HashSet<string>()));
        WpfThread.PumpUntil(() => !panel.HasWindow(1), 0, 20_000, "the slot is free");
        rig.Idle();
        string kept = rig.Text;
        Assert.Contains("state sha256:", kept, StringComparison.Ordinal);
        panel.Resting = TimeSpan.Zero;
        first.Handle.TellState();
        Settle();
        Assert.Equal(1, first.Asked);
        Assert.Equal(kept, rig.Text);
    });

    // Pins: closing the workspace left the timers of its windows running
    [Fact]
    public void Nothing_is_asked_of_a_window_that_went_with_its_workspace() => WithPanel((_, panel, started) =>
    {
        panel.Resting = TimeSpan.Zero;
        TrackerStudioRig.Wait(panel.OpenAsync());
        Held first = Assert.Single(started);
        first.Handle.TellState();
        WpfThread.PumpUntil(() => first.Asked == 1, 0, 20_000, "the plugin is asked");
        first.Answer.SetResult(new PluginAnswer([1, 2, 3], new Dictionary<string, double>(), new HashSet<string>()));
        TrackerStudioRig.Wait(panel.Saved);
        first.Handle.TellState();
        panel.CloseWindows();
        first.Handle.TellState();
        Settle();
        Assert.Equal(1, first.Asked);
        Assert.True(first.Ended);
    });

    // everything that stands in the queue of the thread is done, a timer without a wait included
    private static void Settle()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    // a plugin with its window whose answer the test holds
    private sealed class Held
    {
        public Held() => Handle = new PluginEditorHandle(
            _ =>
            {
                Asked++;
                return Answer.Task;
            },
            (_, _) => Task.CompletedTask,
            () => Ended = true,
            Opened());

        public PluginEditorHandle Handle { get; }

        public TaskCompletionSource<PluginAnswer> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Asked { get; private set; }

        public bool Ended { get; private set; }

        private static PluginWindowAnswer Opened()
        {
            PluginWindowAnswer answer = new();
            answer.Hear("gui.opened");
            return answer;
        }
    }

    private static void WithPanel(Action<TrackerStudioRig, TrackerPluginPanel, List<Held>> check)
    {
        string folder = Directory.CreateTempSubdirectory("ample-tracker-window-").FullName, file = Path.Combine(folder, "x.dll");
        try
        {
            File.WriteAllText(file, "a plugin");
            InstalledPlugin plugin = new("legacy.x", "X", "1.0.0", string.Empty, folder, "none", [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
            {
                Foreign = new ForeignPlugin("legacy", file, ForeignPlugins.HashFile(file), 0, "AMPT", "1.0.0", "x", 64, true, true, []),
            };
            PluginApprovals approvals = new(Path.Combine(folder, "approvals.json"));
            approvals.Approve(plugin);
            using IDisposable use = PluginApprovals.Use(approvals);
            TrackerStudioRig.Block(
                "plug",
                rig =>
                {
                    File.Copy(Path.Combine(rig.Root, "trackers", "plug.ampletracker"), Path.Combine(rig.Root, "trackers", "plug-two.ampletracker"));
                    rig.View.ShowPanel("Plugins");
                    TrackerPluginPanel panel = rig.View.PanelOf<TrackerPluginPanel>();
                    List<Held> started = [];
                    panel.Installed = () => [plugin];
                    panel.Starts = (_, _, _, _) =>
                    {
                        started.Add(new Held());
                        return Task.FromResult(started[^1].Handle);
                    };
                    rig.View.Controller.Slot = 1;
                    rig.OneStep(() => rig.View.Controller.Host.SetBlock!([("plugin1.mix", "50%")], "Plugin 1: mix"));   // so that it looks again
                    panel.Refresh();
                    WpfThread.PumpUntil(() => panel.Ready, 0, 20_000, "the plugin is found: " + panel.Says);
                    check(rig, panel, started);
                    panel.CloseWindows();
                },
                TrackerSongs.Song("plug", more: "\nmixer mix {\n  from t.audio -> audio1\n}\n\nmaster m {\n  from mix.audio -> audio\n}\n"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static bool Deleted(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return !Directory.Exists(folder);
        }
    }

    private static string Node()
    {
        string name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        string? found = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
        return found ?? throw new InvalidOperationException("node was not found on PATH; this test needs it to make a plugin program");
    }
}
