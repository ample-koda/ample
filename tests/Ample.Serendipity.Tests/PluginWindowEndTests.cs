using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The end of a plugin window: what the plugin has then goes into the song, and the window opens again, also when the program of the plugin is gone. No window is on the screen:
/// a program only says that it has one, or the running plugin is a stand-in.
/// </summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class PluginWindowEndTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 100  master-seed 5 }\n\n"
        + "plugin-effect fx {\n  plugin \"clap.x\"\n  settings {\n    cutoff 0.2\n  }\n}\n";

    // answers as a glue does. After the two questions of a window that opens it has another state; it says that the window closed when the test asks for that with a file
    private const string Program = """
        const fs = require('fs'), dir = process.argv[2];
        fs.appendFileSync(dir + '/starts', 'x');
        const me = fs.readFileSync(dir + '/starts', 'utf8').length;
        let buf = Buffer.alloc(0), asked = 0;
        const json = (o, then) => { const p = Buffer.from(JSON.stringify(o)), h = Buffer.alloc(5); h.writeUInt32LE(p.length, 0); h[4] = 1; process.stdout.write(Buffer.concat([h, p]), then); };
        const done = () => fs.writeFileSync(dir + '/asked' + me, '');
        process.stdin.on('error', () => {});
        process.stdin.on('data', d => {
          buf = Buffer.concat([buf, d]);
          while (buf.length >= 5 && buf.length >= 5 + buf.readUInt32LE(0)) {
            const len = buf.readUInt32LE(0), m = JSON.parse(buf.subarray(5, 5 + len).toString());
            buf = buf.subarray(5 + len);
            if (m.type === 'hello') json({ type: 'hello', standard: '0.2' });
            else if (m.type === 'setup') json({ type: 'ready', latency: 0, tail: 0, buses: [] });
            else if (m.type === 'gui.open') json({ type: 'gui.size', width: 100, height: 100 });
            else if (m.type === 'state.get') json({ type: 'state', data: asked < 2 ? 'AAAA' : 'BBBB', values: { 7: 0.2 } }, ++asked === 2 ? done : undefined);
          }
        });
        setInterval(() => { if (fs.existsSync(dir + '/stop')) process.exit(0); if (fs.existsSync(dir + '/close' + me)) { json({ type: 'gui.closed' }); fs.unlinkSync(dir + '/close' + me); } }, 20);
        setTimeout(() => process.exit(0), 60000);
        """;

    // Pins: a line that could not reach the plugin made every later step with that window fail, also its end, and the block had no window until the Studio started again
    [Fact]
    public Task A_window_whose_plugin_is_gone_when_a_line_changes_ends_and_opens_again()
    {
        Playing plays = new();
        return WithWindowAsync(plays, (doc, said, until, close) =>
        {
            plays.Gone = true;
            doc.SourceEditor.ReplaceChanged(Song.Replace("0.2", "0.7", StringComparison.Ordinal));
            until(() => plays.Refused > 0, "the line goes to the plugin");
            close();
            Assert.Contains(said, line => line.Contains("did not take", StringComparison.Ordinal));
            plays.Gone = false;
        });
    }

    // Pins: nobody read the answers of the plugin after its window closed, so the last state was lost after a wait of 20 s, and the block had no window meanwhile
    [Fact]
    public Task What_the_plugin_has_when_its_window_closes_goes_into_the_song() => WithWindowAsync(null, (doc, said, _, close) =>
    {
        close();
        Assert.DoesNotContain(said, line => line.Contains("not kept", StringComparison.Ordinal));
        Assert.Contains("  state \"", doc.Text, StringComparison.Ordinal);
    });

    // Pins: what a knob did in the window of one plugin was written on the lines of another one that the block had got meanwhile
    [Fact]
    public Task Nothing_of_a_window_goes_to_another_plugin_on_the_same_block()
    {
        Playing plays = new();
        return WithWindowAsync(plays, (doc, said, until, close) =>
        {
            plays.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            int asked = plays.Asked;
            plays.Turn(0.9);
            close();
            until(() => plays.Asked > asked, "the plugin is asked at the end");
            string other = Song.Replace("clap.x", "clap.y", StringComparison.Ordinal);
            doc.SourceEditor.ReplaceChanged(other);
            plays.Hold.SetResult();
            until(() => !doc.HasPluginWindow("fx"), "the window ends");
            Assert.Equal(other, doc.Text);
            plays.Hold = null;
            doc.SourceEditor.ReplaceChanged(Song);
            until(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, "the song is read");
        }, waits: false);
    }

    // Pins: a window that was closed before the Studio listened stayed on the list of open windows; as for the tracker, where it is a window of its own
    [Fact]
    public Task A_window_that_closed_before_anyone_listened_is_not_open() => WithWindowAsync(
        new Playing { ClosesAtOnce = true }, (doc, _, _, _) => Assert.False(doc.HasPluginWindow("fx")), stays: false);

    private static async Task WithWindowAsync(Playing? plays, Action<SongDocument, List<string>, Action<Func<bool>, string>, Action> test, bool waits = true, bool stays = true)
    {
        string folder = Directory.CreateTempSubdirectory("ample-window-fails-").FullName;
        string? settings = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
        try
        {
            string own = Path.Combine(folder, "settings.json"), script = Path.Combine(folder, "plugin.js"), file = Path.Combine(folder, "x.clap");
            File.WriteAllText(own, """{ "Appearance": { "PluginWindowsInStudio": false } }""");
            Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", own);
            Assert.False(StudioSettings.Load(StudioSettings.DefaultPath).Appearance.PluginWindowsInStudio);
            File.WriteAllText(script, Program);
            File.WriteAllText(file, "a plugin");
            InstalledPlugin plugin = new("clap.x", "X", "1.0.0", string.Empty, folder, Node(), [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
            {
                Kind = "effect",
                Arguments = [script, folder],
                Params = [new PluginParam("cutoff", "Cutoff", 0, 1, 0.1) { Key = "7" }],
                Foreign = new ForeignPlugin("clap", file, ForeignPlugins.HashFile(file), 0, "x", "1.0.0", "x", 64, true, true, []),
            };
            PluginApprovals approvals = new(Path.Combine(folder, "approvals.json"));
            approvals.Approve(plugin);
            using IDisposable use = PluginApprovals.Use(approvals);
            string project = Path.Combine(folder, "project");
            using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(project, "t.amplet"), Song) { FindsPlugin = _ => plugin };
                PluginLiveSessions sessions = PluginLiveSessions.For(doc.ProjectRoot);
                if (plays is not null) sessions.Acquire(new PluginSessionKey(doc.ProjectRoot, "fx", plugin.Id, plugin.Version, string.Empty), () => plays);
                List<string> said = [];
                doc.StatusChanged += said.Add;
                void Until(Func<bool> there, string what) => WpfThread.PumpUntil(there, 0, 10_000, what + "; " + string.Join(" | ", said));
                void Open(int time)
                {
                    Task opens = doc.OpenPluginWindowAsync("fx");
                    Until(() => opens.IsCompleted, "the window opens");
                    Until(() => plays is null ? File.Exists(Path.Combine(folder, "asked" + time)) : plays.Asked >= 2 || (time == 1 && !stays), "window " + time + " is asked");
                    Assert.Equal(stays || time > 1, doc.HasPluginWindow("fx"));
                }

                Until(() => doc.Parsed is not null && !doc.IsChecking, "the song is read");
                void Close(int time, bool ends = true)
                {
                    if (plays is null) File.WriteAllText(Path.Combine(folder, "close" + time), string.Empty);
                    else plays.CloseWindow();
                    if (ends) Until(() => !doc.HasPluginWindow("fx"), "window " + time + " ends");
                }

                Open(1);
                test(doc, said, Until, () => Close(1, waits));
                Open(2);
                Close(2);
                sessions.CloseDocument(doc.ProjectRoot);
                doc.Close();
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", settings);
            // a window that did not end leaves its program behind, with this folder as its own
            File.WriteAllText(Path.Combine(folder, "stop"), string.Empty);
            SpinWait.SpinUntil(() => Deleted(folder), TimeSpan.FromSeconds(10));   // until the program ended
        }
    }

    // the plugin that plays the block, with its window in the same program; that program can be gone without anybody having heard of it
    private sealed class Playing : IPluginEffectBlocks
    {
        public bool Gone { get; set; }

        public TaskCompletionSource? Hold { get; set; }

        public bool ClosesAtOnce { get; set; }

        public int Asked { get; private set; }

        public int Refused { get; private set; }

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => true;

        public IReadOnlyList<float[]> LastAux => [];

        public event Action<JsonObject>? Notice;

        public void Turn(double value) => Notice?.Invoke(new JsonObject { ["type"] = "edited", ["id"] = "7", ["value"] = value, ["gesture"] = "end" });

        public void CloseWindow() => Notice?.Invoke(new JsonObject { ["type"] = "gui.closed" });

        public Task<bool> OpenEditorAsync(string title, long owner, bool embedded, CancellationToken cancellationToken)
        {
            Notice?.Invoke(new JsonObject { ["type"] = "gui.opened" });
            if (ClosesAtOnce) CloseWindow();
            ClosesAtOnce = false;
            return Task.FromResult(true);
        }

        public async Task<byte[]?> GetStateAsync(CancellationToken cancellationToken)
        {
            Asked++;
            if (Hold is { } hold) await hold.Task;
            return Gone ? throw new IOException("The pipe has been ended.") : [1, 2, 3];
        }

        public Task<bool> SetParamAsync(string key, double value, CancellationToken cancellationToken)
        {
            if (!Gone) return Task.FromResult(true);
            Refused++;
            return Task.FromException<bool>(new IOException("The pipe has been ended."));
        }

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken) => Task.FromResult(new float[frames * 2]);

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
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
            // the stop sign may be gone already: it is there again for a program that still runs
            if (!Directory.Exists(folder)) return true;
            File.WriteAllText(Path.Combine(folder, "stop"), string.Empty);
            return false;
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
