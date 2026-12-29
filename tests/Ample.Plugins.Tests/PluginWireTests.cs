using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The frames between the host and a plugin program: big states, extra output buses and notices nobody asked for. The plugin is a small node program.</summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class PluginWireTests : IDisposable
{
    // args: number of output buses, state size in bytes, "dirty" to send a stateDirty notice after every audio answer.
    // like the glue it sends as many extra frames as the process message asks for (all of them when the message does not say)
    private const string Fake = """
        const outs = +process.argv[2], stateSize = +process.argv[3], dirty = process.argv[4] === 'dirty';
        let buf = Buffer.alloc(0), calls = 0;
        const send = (kind, payload) => { const h = Buffer.alloc(5); h.writeUInt32LE(payload.length, 0); h[4] = kind; process.stdout.write(Buffer.concat([h, payload])); };
        const json = o => send(1, Buffer.from(JSON.stringify(o)));
        const audio = (frames, v) => { const b = Buffer.alloc(frames * 8); for (let i = 0; i < frames * 2; i++) b.writeFloatLE(v, i * 4); send(2, b); };
        process.stdin.on('data', d => {
          buf = Buffer.concat([buf, d]);
          while (buf.length >= 5) {
            const len = buf.readUInt32LE(0);
            if (buf.length < 5 + len) break;
            const kind = buf[4], body = buf.subarray(5, 5 + len); buf = buf.subarray(5 + len);
            if (kind !== 1) continue;
            const m = JSON.parse(body.toString());
            if (m.type === 'hello') json({ type: 'hello', standard: '0.2' });
            else if (m.type === 'setup') json({ type: 'ready', latency: 0, tail: 0, buses: Array.from({ length: outs }, (_, i) => ({ name: 'o' + i, direction: 'out', channels: 2 })) });
            else if (m.type === 'process') {
              calls++;
              const aux = m.aux === undefined ? outs - 1 : m.aux;
              audio(m.frames, calls * 100);
              for (let b = 1; b <= aux; b++) audio(m.frames, calls * 100 + b);
              if (dirty) json({ type: 'stateDirty' });
            } else if (m.type === 'state.get') {
              const s = Buffer.alloc(stateSize); for (let i = 0; i < stateSize; i++) s[i] = (i * 31 + 7) & 255;
              json({ type: 'state', data: s.toString('base64') });
            } else if (m.type === 'end') process.exit(0);
          }
        });
        """;

    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-wire-" + Guid.NewGuid().ToString("N"));

    public PluginWireTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private static string Node()
    {
        string name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        string? found = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
        return found ?? throw new InvalidOperationException("node was not found on PATH; this test needs it to make a plugin program");
    }

    private async Task<PluginProcess> StartAsync(int outs, int stateSize, bool dirty)
    {
        string script = Path.Combine(root, "fake.js");
        File.WriteAllText(script, Fake);
        string program = Node();
        InstalledPlugin plugin = new("x.y", "XY", "1.0.0", string.Empty, root, program, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Arguments = [script, outs.ToString(System.Globalization.CultureInfo.InvariantCulture), stateSize.ToString(System.Globalization.CultureInfo.InvariantCulture), dirty ? "dirty" : "clean"],
        };
        using IDisposable open = PluginApprovals.AllowAllHere();
        PluginSetup setup = new(44100, 512, 120, 0UL, new Dictionary<string, double>(), null);
        return await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(30), CancellationToken.None);
    }

    [Theory]
    [InlineData(1 << 20)]
    [InlineData(PluginBlobs.MaxBytes)]
    [InlineData(PluginState.MaxBytes)]
    public async Task A_state_of_the_sizes_the_project_allows_comes_back_and_is_read_again_from_the_song_or_the_file(int size)
    {
        using PluginProcess running = await StartAsync(1, size, false);
        byte[] state = await running.GetStateAsync(CancellationToken.None) ?? throw new InvalidOperationException("no state came back");
        Assert.Equal(size, state.Length);
        Assert.Equal((byte)7, state[0]);
        Assert.Equal((byte)(((size - 1) * 31) + 7 & 255), state[^1]);
        string id = PluginState.WriteFile(root, state, "x.y");
        string song = "plugin-instrument cat {\n  plugin \"x.y\"\n  state \"" + id + "\"\n}\n";
        Assert.Equal(state, PluginState.Read(root, Parser.Parse(song, Paths.Spec).Blocks.Single()));
        if (size <= PluginBlobs.MaxBytes)
        {
            Assert.Equal(state, PluginState.Read(root, Parser.Parse(PluginBlobs.Put(song, state), Paths.Spec).Blocks.Single()));
        }
    }

    // a plugin takes the thread that made it for the one with the message loop: made elsewhere, its window waits for ever and stays empty
    [Fact]
    public void The_glue_makes_a_plugin_on_the_thread_its_window_comes_on()
    {
        string sources = Path.Combine(Ample.Testing.RepoRoot.Folder, "src");
        string glue = File.ReadAllText(Path.Combine(sources, "Ample.Plugins.Glue", "Program.cs"));
        // the part the plugin window lies in must not draw over it (a plugin was a grey box after the frame grew), and a new frame hears the size again
        foreach (string file in new[] { "LegacyBackend.cs", "ClapBackend.cs", "Vst3Backend.cs" })
        {
            string[] parts = [.. File.ReadAllLines(Path.Combine(sources, "Ample.Plugins.Glue", file)).Where(l => l.Contains("Native.WsChild |", StringComparison.Ordinal))];
            Assert.Contains("Native.WsClipChildren", Assert.Single(parts), StringComparison.Ordinal);
        }

        Assert.Contains("lastSize = default;", glue[glue.IndexOf("static void OpenWindow(", StringComparison.Ordinal)..], StringComparison.Ordinal);
        Assert.Contains("mainApart = !oneThread && uiWork is not null;", glue, StringComparison.Ordinal);
        Assert.Equal(2, glue.Split("                Make(open, ").Length - 1);   // the setup and the start again of a reset
        string before = Assert.Single(glue.Split("backend = open();").SkipLast(1));
        Assert.Contains("OnMain(() =>", before[^Math.Min(before.Length, 80)..], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Taking_an_approval_back_ends_the_plugin_that_runs_from_that_file_and_no_other()
    {
        // a plugin of the Standard is approved by the files of its folder: each has a folder of its own
        InstalledPlugin Plugin(string name)
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName, script = Path.Combine(folder, "fake.js");
            File.WriteAllText(script, Fake + "\n// " + name);
            return new InstalledPlugin("x." + name, name, "1.0.0", string.Empty, folder, Node(), [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
            {
                Arguments = [script, "1", "0", "clean"],
            };
        }

        InstalledPlugin first = Plugin("first"), second = Plugin("second");
        PluginApprovals list = new(Path.Combine(root, "approvals.json"));
        list.Approve(first);
        list.Approve(second);
        using IDisposable use = PluginApprovals.Use(list);
        PluginSetup setup = new(44100, 512, 120, 0UL, new Dictionary<string, double>(), null);
        using PluginProcess goes = await PluginProcess.StartAsync(first, setup, TimeSpan.FromSeconds(30), CancellationToken.None);
        using PluginProcess stays = await PluginProcess.StartAsync(second, setup, TimeSpan.FromSeconds(30), CancellationToken.None);
        PluginLiveSession session = new(
            new PluginSessionKey("song", "p", first.PrintName, "1.0.0", "1"), new ProcessBlocks(goes),
            () => new ProcessBlocks(PluginProcess.StartAsync(first, setup, TimeSpan.FromSeconds(30), CancellationToken.None).GetAwaiter().GetResult()));
        Assert.Equal(128, (await session.ProcessAsync(64, [], null, null, CancellationToken.None)).Length);

        list.Revoke(PluginApprovals.FormatOf(first), PluginApprovals.HashOf(first));
        await Assert.ThrowsAsync<AmpleException>(() => session.ProcessAsync(64, [], null, null, CancellationToken.None));
        Assert.Equal(PluginSessionState.Failed, session.State);
        Assert.False(await session.TryRestartAsync(CancellationToken.None));   // the live twin tries again: refused
        Assert.Contains("not approved", session.Failure, StringComparison.Ordinal);
        Assert.Equal(128, (await stays.ProcessAsync(64, [], null, null, CancellationToken.None)).Length);
    }

    [Fact]
    public async Task Six_output_buses_stay_in_step_over_several_process_calls()
    {
        using PluginProcess running = await StartAsync(6, 0, false);
        for (int call = 1; call <= 4; call++)
        {
            float[] main = await running.ProcessAsync(64, [], null, null, CancellationToken.None);
            Assert.All(main, x => Assert.Equal(call * 100f, x));
            Assert.Equal(PluginProcess.MaxAux, running.LastAux.Count);
            for (int bus = 0; bus < running.LastAux.Count; bus++) Assert.All(running.LastAux[bus], x => Assert.Equal((call * 100f) + bus + 1, x));
        }
    }

    [Fact]
    public async Task A_state_notice_between_two_audio_answers_does_not_fail_the_second_call()
    {
        using PluginProcess running = await StartAsync(2, 0, true);
        for (int call = 1; call <= 3; call++)
        {
            float[] main = await running.ProcessAsync(32, [], null, null, CancellationToken.None);
            Assert.All(main, x => Assert.Equal(call * 100f, x));
            Assert.All(Assert.Single(running.LastAux), x => Assert.Equal((call * 100f) + 1, x));
        }
    }
}
