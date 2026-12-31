using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A plugin that plays on, a piece at a time, for quick (<see cref="PluginContinuousRun"/>), against a render of the same block. The plugin is a small node program with a memory: an
/// echo whose level a controller turns, and notes that sound until they end; it speaks over the real pipe.
/// </summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class PluginContinuousRunTests : IDisposable
{
    private const int Bar = 88200, Bars = 3;

    private const string Fake = """
        let buf = Buffer.alloc(0), todo = null, got = [], t = 0, spot = 0, level = 1, held = new Map();
        const late = 300, line = new Float64Array(2 * 7001), wait = [];
        const send = (kind, payload) => { const h = Buffer.alloc(5); h.writeUInt32LE(payload.length, 0); h[4] = kind; process.stdout.write(Buffer.concat([h, payload])); };
        const json = o => send(1, Buffer.from(JSON.stringify(o)));
        const clear = () => { line.fill(0); spot = 0; held.clear(); wait.length = 0; for (let i = 0; i < 2 * late; i++) wait.push(0); };
        clear();
        const play = (m, input, key) => {
          const out = Buffer.alloc(m.frames * 8);
          const events = m.events.slice();
          for (let f = 0; f < m.frames; f++) {
            for (const e of events) if ((e.at || 0) === f) {
              if (e.type === 'on') held.set(e.note, { v: e.velocity / 127, p: 0 });
              if (e.type === 'off') held.delete(e.note);
              if (e.type === 'cc') level = e.value / 127;
              if (e.type === 'transport') t = e.bar || 0;
            }
            for (let c = 0; c < 2; c++) {
              let x = input ? input.readFloatLE(8 * f + 4 * c) : 0;
              if (key) x += 0.25 * key.readFloatLE(8 * f + 4 * c);
              for (const [n, h] of held) x += 0.1 * h.v * Math.sin(n * 0.001 * (h.p + c));
              const y = x * level + 0.4 * line[spot];
              line[spot] = y; spot = (spot + 1) % line.length;
              wait.push(y);
              out.writeFloatLE(wait.shift(), 8 * f + 4 * c);
            }
            for (const h of held.values()) h.p++;
          }
          send(2, out);
        };
        process.stdin.on('data', d => {
          buf = Buffer.concat([buf, d]);
          while (buf.length >= 5) {
            const len = buf.readUInt32LE(0);
            if (buf.length < 5 + len) break;
            const kind = buf[4], body = Buffer.from(buf.subarray(5, 5 + len)); buf = buf.subarray(5 + len);
            if (kind === 2) got.push(body);
            else {
              const m = JSON.parse(body.toString());
              if (m.type === 'hello') json({ type: 'hello', standard: '0.2' });
              else if (m.type === 'setup') json({ type: 'ready', latency: late, tail: 0, buses: [{ name: 'main', direction: 'out', channels: 2 }] });
              else if (m.type === 'reset') { clear(); level = 1; }
              else if (m.type === 'process') { todo = m; got = []; }
              else if (m.type === 'end') process.exit(0);
            }
            if (todo && got.length === (todo.input ? 1 : 0) + (todo.key ? 1 : 0)) { const m = todo; todo = null; play(m, m.input ? got[0] : null, m.key ? got[got.length - 1] : null); }
          }
        });
        """;

    private const string Notes = """
        {"notes":[{"bar":1,"beat":0,"beats":2,"pitch":60,"velocity":96},{"bar":1,"beat":3,"beats":6,"pitch":64,"velocity":80},{"bar":3,"beat":1,"beats":1,"pitch":67,"velocity":110}],
        "controls":[{"cc":1,"value":"auto(1:90, 2:40)","unit":"raw"}]}
        """;

    private static readonly SpecData Spec = Paths.Spec;

    private readonly string root = Directory.CreateTempSubdirectory("ample-run-").FullName;
    private readonly IDisposable open = PluginApprovals.AllowAllHere();

    public void Dispose()
    {
        open.Dispose();
        Directory.Delete(root, true);
    }

    private InstalledPlugin Plugin(string kind)
    {
        string script = Path.Combine(root, "fake.js"), name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        File.WriteAllText(script, Fake);
        string node = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists) ?? throw new InvalidOperationException("node was not found on PATH; this test needs it to make a plugin program");
        return new InstalledPlugin("x.y", "XY", "1.0.0", string.Empty, root, node, [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Arguments = [script],
            Kind = kind,
        };
    }

    private static float[] Sound(int seed) => [.. Enumerable.Range(0, 2 * Bars * Bar).Select(i => (float)(0.3 * Math.Sin(((i / 2) + seed) * 0.01 * (1 + (i % 2)))))];

    private RenderRequest Request(string type, string gain, bool keyed = false)
    {
        BlockNode block = new() { Type = type, Name = "p" };
        if (gain.Length > 0) block.Parameters.Add(new Parameter("gain", gain, 0));
        Dictionary<string, byte[]> inputs = type == "plugin-instrument" ? new() { ["notes"] = Encoding.UTF8.GetBytes(Notes) } : new() { ["in"] = Take(Sound(0)) };
        if (keyed) inputs["key"] = Take(Sound(500));
        return new RenderRequest(block, Spec.Templates[type], 44100, Bar, 1, Bars, new HashSet<int> { 1, 2, 3 }, inputs, 1, root) { FloatTakes = true, FloatAll = true };

        static byte[] Take(float[] both) =>
            FloatTake.Encode([.. both.Where((_, i) => i % 2 == 0)], [.. both.Where((_, i) => i % 2 == 1)], 44100);
    }

    // frames [from, to) of the block, begun at a piece
    private static float[] Play(IContinuousRun run, RenderRequest request, long begin, long to, bool keyed)
    {
        run.Begin(request, Bars * Bar, begin);
        bool effect = request.Block.Type == "plugin-effect";
        List<float> made = [];
        for (long at = begin; at < to + run.LatencyFrames; at += run.BlockFrames) made.AddRange(run.Play(Piece(effect ? Sound(0) : null), Piece(keyed ? Sound(500) : null)));
        return [.. made.Skip(2 * run.LatencyFrames).Take((int)(2 * (to - begin)))];

        float[]? Piece(float[]? all)
        {
            if (all is null) return null;
            int at = (int)begin + (made.Count / 2);
            float[] piece = new float[2 * run.BlockFrames];
            for (int i = 0; i < piece.Length && (2 * at) + i < all.Length; i++) piece[i] = all[(2 * at) + i];
            return piece;
        }
    }

    // Pins: the run gives what a render gives, to the bit, when it begins at the first frame; begun again after a jump it has forgotten everything and gives it again
    [Theory]
    [InlineData("plugin-instrument", "", false)]
    [InlineData("plugin-instrument", "-3", false)]
    [InlineData("plugin-effect", "", false)]
    [InlineData("plugin-effect", "-3 dB", true)]
    public async Task A_run_from_the_first_frame_is_the_render_to_the_bit(string type, string gain, bool keyed)
    {
        InstalledPlugin plugin = Plugin(type == "plugin-effect" ? "effect" : "instrument");
        RenderRequest request = Request(type, gain, keyed);
        IBlockRenderer renderer = type == "plugin-effect" ? new StandardEffectRenderer(plugin) : new StandardRenderer(plugin);
        (float[] left, float[] right, _, _) = FloatTake.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data);
        using IContinuousRun run = await ((IContinuousRenderer)renderer).StartRunAsync(request, CancellationToken.None);
        for (int time = 0; time < 2; time++)
        {
            float[] made = Play(run, request, 0, Bars * Bar, keyed);
            Assert.Contains(left, v => Math.Abs(v) > 0.02f);
            Assert.Equal(left, made.Where((_, i) => i % 2 == 0));
            Assert.Equal(right, made.Where((_, i) => i % 2 == 1));
            Play(run, request, 30L * 2048, 40L * 2048, keyed);   // somewhere else in between
        }
    }

    // Pins: after a jump the plugin is told the notes that sound there and where its controllers stand, before the events of the piece
    [Fact]
    public void After_a_jump_the_held_notes_and_the_moved_controllers_come_first()
    {
        FakePluginEffectBlocks blocks = new(0);
        using PluginContinuousRun run = new(Plugin("instrument"), blocks, TimeSpan.FromSeconds(5));
        RenderRequest request = Request("plugin-instrument", string.Empty);
        long place = ((Bar * 3L / 2) + 4000) / 2048 * 2048;   // beat 2 of bar 2: the note of bar 1 beat 3 sounds, the controller stands at 40
        run.Begin(request, Bars * Bar, place);
        Assert.Equal(0, blocks.Resets);   // it has nothing to forget yet
        run.Play(new float[4096], null);
        string[] told = [.. blocks.Events[0].Select(e => e!["type"]!.GetValue<string>())];
        Assert.Equal(["transport", "cc", "on"], told);
        Assert.Equal((40, 64), (blocks.Events[0][1]!["value"]!.GetValue<int>(), blocks.Events[0][2]!["note"]!.GetValue<int>()));
        run.Play(new float[4096], null);
        Assert.Equal(["transport"], blocks.Events[1].Select(e => e!["type"]!.GetValue<string>()));

        // back to the start: the controller goes back to rest, the note is forgotten by the reset
        run.Begin(request, Bars * Bar, 0);
        run.Play(new float[4096], null);
        Assert.Equal(1, blocks.Resets);
        JsonNode[] again = [.. blocks.Events[2].Select(e => e!)];
        Assert.Equal("transport", again[0]["type"]!.GetValue<string>());
        Assert.Equal(("cc", 0), (again[1]["type"]!.GetValue<string>(), again[1]["value"]!.GetValue<int>()));
        Assert.Equal([60], again.Where(e => e["type"]!.GetValue<string>() == "on").Select(e => e["note"]!.GetValue<int>()));
    }

    // Pins: a knob of the window of the plugin reaches the copy that Quick plays with its next piece, in front of the notes, and only the copy of that block
    [Fact]
    public async Task A_knob_that_is_turned_reaches_the_running_plugin_with_its_next_piece()
    {
        FakePluginEffectBlocks blocks = new(0);
        RenderRequest request = Request("plugin-instrument", string.Empty);
        IContinuousRun run = await PluginContinuousRun.StartAsync(Knobs("instrument"), request, _ => Task.FromResult<IPluginEffectBlocks>(blocks));
        run.Begin(request, Bars * Bar, 0);
        run.Play(new float[4096], null);
        PluginFollow.Turned(root, "p", "7", 0.2);
        PluginFollow.Turned(root + Path.DirectorySeparatorChar, "p", "7", 0.6);
        PluginFollow.Turned(root, "other", "7", 0.9);
        run.Play(new float[4096], null);
        run.Play(new float[4096], null);

        Assert.Empty(Params(blocks.Events[0]));
        Assert.Equal([("7", 0.6)], Params(blocks.Events[1]));
        Assert.Empty(Params(blocks.Events[2]));
        Assert.True(PluginTurns.AnyFor(root, "p"));
        Assert.False(PluginTurns.AnyFor(root, "other"));
        run.Dispose();
        Assert.False(PluginTurns.AnyFor(root, "p"));
    }

    // Pins: an instrument whose values or state changed in the song plays on in the program that runs, with exactly what the song says now
    [Fact]
    public async Task Other_values_of_an_instrument_start_no_second_program_and_another_state_does()
    {
        string state = PluginState.WriteFile(root, [1, 2, 3], "x.y");   // first: the folder is the one of the plugin too, and its files are in the key
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5"), two = Knob("0.8"), none = Request("plugin-instrument", string.Empty);
        PlayOnce(await runs.BorrowAsync(renderer, one, CancellationToken.None), one);
        PluginFollow.Turned(root, "p", "8", 0.3);   // turned and undone: the text does not have it
        PlayOnce(await runs.BorrowAsync(renderer, two, CancellationToken.None), two);
        PlayOnce(await runs.BorrowAsync(renderer, two, CancellationToken.None), two);
        PlayOnce(await runs.BorrowAsync(renderer, none, CancellationToken.None), none);

        FakePluginEffectBlocks only = Assert.Single(started);
        Assert.False(only.Disposed);
        Assert.Equal([[], [("7", 0.8)], [], [("7", 0.1)]], only.Events.Select(Params));   // no line: the value the plugin has of its own
        Assert.Equal(3, only.Resets);

        RenderRequest stated = Request("plugin-instrument", string.Empty);
        stated.Block.Parameters.Add(new Parameter("state", state, 0));
        PlayOnce(await runs.BorrowAsync(renderer, stated, CancellationToken.None), stated);
        // another state only goes in at a start
        Assert.Equal(2, started.Count);
        Assert.True(only.Disposed);
        // the same state with a value over it goes on; without that value only the state knows it, so it starts again
        RenderRequest over = Request("plugin-instrument", string.Empty);
        over.Block.Parameters.AddRange([new Parameter("state", state, 0), new Parameter("cutoff", "0.8", 0)]);
        PlayOnce(await runs.BorrowAsync(renderer, over, CancellationToken.None), over);
        Assert.Equal(2, started.Count);
        Assert.Equal([("7", 0.8)], Params(started[1].Events[1]));
        PlayOnce(await runs.BorrowAsync(renderer, stated, CancellationToken.None), stated);
        Assert.Equal(3, started.Count);
        PlayOnce(await runs.BorrowAsync(renderer, none, CancellationToken.None), none);
        Assert.Equal(4, started.Count);
        Assert.All(started, s => Assert.Null(s.LoadedState));

        void PlayOnce(IContinuousRun run, RenderRequest request)
        {
            run.Begin(request, Bars * Bar, 0);
            run.Play(new float[4096], null);
            runs.Return("p", renderer.RunKey(request), run);
        }
    }

    // Pins: a run that took a turn does not count as one with the settings of its key: an Undo gives those back
    [Fact]
    public async Task After_an_undo_the_running_plugin_has_the_values_of_the_song_again()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5");
        IContinuousRun run = await runs.BorrowAsync(renderer, one, CancellationToken.None);
        run.Begin(one, Bars * Bar, 0);
        PluginFollow.Turned(root, "p", "7", 0.9);
        PluginFollow.Turned(root, "p", "8", 0.3);
        run.Play(new float[4096], null);
        runs.Return("p", renderer.RunKey(one), run);
        run = await runs.BorrowAsync(renderer, one, CancellationToken.None);
        run.Begin(one, Bars * Bar, 0);
        run.Play(new float[4096], null);
        Assert.Equal([("7", 0.5), ("8", 0)], Params(Assert.Single(started).Events[1]).Order());
        run.Dispose();
    }

    // Pins: a run that is lent twice without a piece in between forgets the turns of before both times. The second time they stayed, and went over the values of the song
    [Fact]
    public async Task A_run_that_is_lent_again_before_it_played_has_only_the_values_of_the_song()
    {
        FakePluginEffectBlocks blocks = new(0);
        RenderRequest one = Knob("0.5"), two = Knob("0.8"), three = Knob("0.2");
        using IContinuousRun run = await PluginContinuousRun.StartAsync(Knobs("instrument"), one, _ => Task.FromResult<IPluginEffectBlocks>(blocks));
        Assert.True(run.Retune(two, same: false));
        PluginFollow.Turned(root, "p", "7", 0.9);
        Assert.True(run.Retune(three, same: false));
        run.Begin(three, Bars * Bar, 0);
        run.Play(new float[4096], null);
        Assert.Equal([("7", 0.2)], Params(blocks.Events[0]));
    }

    // Pins: a plugin goes on with other values while its delay stays the same; the delay is read at the start only, so with another one, or one it cannot tell, it starts again.
    // An instrument went on with the delay of its start
    [Theory]
    [InlineData("effect", 64, 1)]
    [InlineData("effect", 65, 2)]
    [InlineData("effect", -1, 2)]
    [InlineData("effect", null, 2)]
    [InlineData("instrument", 64, 1)]
    [InlineData("instrument", 65, 2)]
    [InlineData("instrument", -1, 2)]
    public async Task Other_values_of_a_plugin_start_it_again_only_when_its_delay_changes(string kind, int? settled, int programs)
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Foreign(kind), started) { Latency = 64, Settled = settled };
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5", "plugin-" + kind), two = Knob("0.8", "plugin-" + kind);
        runs.Return("p", renderer.RunKey(one), await runs.BorrowAsync(renderer, one, CancellationToken.None));
        using IContinuousRun edited = await runs.BorrowAsync(renderer, two, CancellationToken.None);
        Assert.Equal(programs, started.Count);
        Assert.Equal(programs == 2, started[0].Disposed);
        Assert.Equal(0.8, Assert.Single(started[0].Settled)["7"]);
        edited.Begin(two, Bars * Bar, 0);
        edited.Play(new float[4096], null);
        Assert.Empty(Params(started[^1].Events[0]));   // it has them already
        Assert.Equal(["settle at its start"], started[0].Calls);   // nothing sounded yet
    }

    // Pins: a spare one that never played gets just the values it would be started with, however often the knob turns before it is heard, and goes on without a reset; one that
    // played gets the standard value of what the song says no more
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_spare_effect_that_never_played_is_given_the_values_of_a_fresh_start(bool playedBefore)
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Foreign("effect"), started) { Settled = 0 };
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5", "plugin-effect"), two = Request("plugin-effect", string.Empty), three = Knob("0.9", "plugin-effect");
        IContinuousRun run = await runs.BorrowAsync(renderer, one, CancellationToken.None);
        if (playedBefore)
        {
            run.Begin(one, Bars * Bar, 0);
            run.Play(new float[4096], null);
        }

        runs.Return("p", renderer.RunKey(one), run);
        runs.Return("p", renderer.RunKey(two), await runs.BorrowAsync(renderer, two, CancellationToken.None));
        using IContinuousRun last = await runs.BorrowAsync(renderer, three, CancellationToken.None);
        last.Begin(three, Bars * Bar, 0);
        Assert.Same(run, last);
        Assert.Equal(playedBefore ? ["reset", "settle", "settle"] : ["settle at its start", "settle at its start"], started[0].Calls);
        Assert.Equal(playedBefore ? [0.1] : [], started[0].Settled[0].Values);
        Assert.Equal(0.9, Assert.Single(started[0].Settled[1]).Value);
    }

    // Pins: a spare instrument was cleared before its first sound; its glue then plays silent blocks, so what runs free in it stood somewhere else than in the build
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_spare_instrument_that_never_played_is_not_cleared_before_its_first_sound(bool playedBefore)
    {
        FakePluginEffectBlocks blocks = new(0);
        RenderRequest one = Knob("0.5"), two = Knob("0.8");
        using IContinuousRun run = await PluginContinuousRun.StartAsync(Knobs("instrument"), one, _ => Task.FromResult<IPluginEffectBlocks>(blocks));
        if (playedBefore)
        {
            run.Begin(one, Bars * Bar, 0);
            run.Play(new float[4096], null);
        }

        Assert.True(run.Retune(two, same: false));
        run.Begin(two, Bars * Bar, 0);
        run.Play(new float[4096], null);
        Assert.Equal(playedBefore ? ["reset"] : [], blocks.Calls);
        Assert.Equal([("7", 0.8)], Params(blocks.Events[^1]));
    }

    // Pins: what rings is forgotten before the other values go in, and not after: CHOW Tape Model lost its azimuth when it was cleared after it
    [Fact]
    public async Task An_effect_that_played_is_cleared_before_it_gets_other_values()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Foreign("effect"), started) { Settled = 0 };
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5", "plugin-effect"), two = Knob("0.8", "plugin-effect");
        IContinuousRun first = await runs.BorrowAsync(renderer, one, CancellationToken.None);
        first.Begin(one, Bars * Bar, 0);
        first.Play(new float[4096], null);
        runs.Return("p", renderer.RunKey(one), first);
        using IContinuousRun edited = await runs.BorrowAsync(renderer, two, CancellationToken.None);
        Assert.Same(first, edited);
        edited.Begin(two, Bars * Bar, 0);
        Assert.Equal(["reset", "settle"], started[0].Calls);
    }

    // Pins: an effect that answers no question about its delay is started again for other values, and is not asked
    [Fact]
    public async Task Other_values_of_an_effect_of_the_standard_start_it_again()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("effect"), started);
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5", "plugin-effect"), two = Knob("0.8", "plugin-effect");
        runs.Return("p", renderer.RunKey(one), await runs.BorrowAsync(renderer, one, CancellationToken.None));
        (await runs.BorrowAsync(renderer, two, CancellationToken.None)).Dispose();
        Assert.Equal(2, started.Count);
        Assert.Empty(started[0].Settled);
    }

    // Pins: the first edit finds a plugin that runs, while the one that plays is still lent
    [Fact]
    public async Task A_spare_run_is_the_one_the_first_edit_gets()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5"), two = Knob("0.8");
        using IContinuousRun plays = await runs.BorrowAsync(renderer, one, CancellationToken.None);
        Assert.False(await runs.SpareAsync(renderer, one, most: 0));
        Assert.True(await runs.SpareAsync(renderer, one, most: 1));
        Assert.False(await runs.SpareAsync(renderer, one, most: 9));   // one is ready
        using IContinuousRun edited = await runs.BorrowAsync(renderer, two, CancellationToken.None);
        Assert.NotSame(plays, edited);
        Assert.Equal(2, started.Count);
        edited.Begin(two, Bars * Bar, 0);
        edited.Play(new float[4096], null);
        Assert.Equal([("7", 0.8)], Params(started[1].Events[0]));
    }

    [Fact]
    public async Task There_are_no_more_spare_runs_than_the_limit()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new();
        List<bool> made = [];
        foreach (string name in new[] { "a", "b", "c" }) made.Add(await runs.SpareAsync(renderer, Named(name), most: 2));
        Assert.Equal([true, true, false], made);
        Assert.Equal(2, started.Count);
    }

    // Pins: the programs that wait for blocks that left the song counted as spare ones, so a block that plays got none and its first edit was slow
    [Fact]
    public async Task A_program_of_a_block_that_left_the_song_takes_no_place_of_a_spare_one()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new() { Clock = new TimerClock() };
        foreach (string name in new[] { "a", "b" }) Assert.True(await runs.SpareAsync(renderer, Named(name), most: 2));
        Assert.False(await runs.SpareAsync(renderer, Named("c"), most: 2));
        runs.OfSong(["b", "c", "d"]);
        Assert.True(await runs.SpareAsync(renderer, Named("c"), most: 2));
        Assert.False(await runs.SpareAsync(renderer, Named("d"), most: 2));
        Assert.Equal(3, started.Count);
        Assert.DoesNotContain(started, b => b.Disposed);
    }

    // Pins: an edit while the spare run starts waits for it and starts no third one
    [Fact]
    public async Task An_edit_waits_for_the_spare_run_that_is_on_its_way()
    {
        List<FakePluginEffectBlocks> started = [];
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Renderer renderer = new(Knobs("instrument"), started) { Gate = gate.Task };
        using ContinuousRuns runs = new();
        Task<bool> spare = runs.SpareAsync(renderer, Knob("0.5"), most: 1);
        Task<IContinuousRun> edit = runs.BorrowAsync(renderer, Knob("0.8"), CancellationToken.None);
        Assert.False(edit.IsCompleted);
        gate.SetResult();
        Assert.True(await spare);
        (await edit).Dispose();
        Assert.Single(started);
    }

    // Pins: a spare run that hangs at its start, or that is no use for the edit, does not hold the edit up
    [Theory]
    [InlineData("plugin-instrument", 50)]
    [InlineData("plugin-effect", 600_000)]
    public async Task An_edit_does_not_wait_for_a_spare_run_that_hangs_or_is_no_use(string type, int patience)
    {
        List<FakePluginEffectBlocks> started = [];
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        InstalledPlugin plugin = Knobs(type == "plugin-effect" ? "effect" : "instrument");
        using ContinuousRuns runs = new() { SparePatience = TimeSpan.FromMilliseconds(patience) };
        Task<bool> spare = runs.SpareAsync(new Renderer(plugin, started) { Gate = gate.Task }, Knob("0.5", type), most: 1);
        using IContinuousRun edited = await runs.BorrowAsync(new Renderer(plugin, started), Knob("0.8", type), CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Single(started);
        Assert.False(spare.IsCompleted);
        gate.SetResult();
        await spare;
    }

    // Pins: Stop while the spare run starts leaves no program behind
    [Fact]
    public async Task A_spare_run_that_comes_after_the_end_is_ended()
    {
        List<FakePluginEffectBlocks> started = [];
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ContinuousRuns runs = new();
        Task<bool> spare = runs.SpareAsync(new Renderer(Knobs("instrument"), started) { Gate = gate.Task }, Knob("0.5"), most: 1);
        runs.Dispose();
        gate.SetResult();
        await spare;
        Assert.True(Assert.Single(started).Disposed);
    }

    // Pins: a run that could not take the settings of an edit because something failed was lost while its program ran on
    [Fact]
    public async Task A_run_that_fails_to_take_an_edit_is_ended()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        using ContinuousRuns runs = new();
        RenderRequest one = Knob("0.5");
        FailingRun fails = new();
        runs.Return("p", "another key", fails);
        Assert.Equal("no state", (await Assert.ThrowsAsync<IOException>(() => runs.BorrowAsync(renderer, one, CancellationToken.None))).Message);
        Assert.Equal(1, fails.Ended);
        (await runs.BorrowAsync(renderer, one, CancellationToken.None)).Dispose();   // the next edit starts a new one
        Assert.True(Assert.Single(started).Disposed);
    }

    // a start that fails leaves its place free, and nobody waits for it
    [Fact]
    public async Task A_spare_run_that_does_not_start_gives_its_place_back()
    {
        List<FakePluginEffectBlocks> started = [];
        using ContinuousRuns runs = new();
        Renderer broken = new(Knobs("instrument"), started) { Gate = Task.FromException(new IOException("it stopped")) };
        for (int time = 0; time < 2; time++) await Assert.ThrowsAsync<IOException>(() => runs.SpareAsync(broken, Knob("0.5"), most: 1));
        Assert.True(await runs.SpareAsync(new Renderer(Knobs("instrument"), started), Named("other"), most: 1));
        Assert.Single(started);
    }

    // the limit counts what is on its way, also when many ask at once
    [Fact]
    public async Task Many_that_ask_at_once_get_no_more_spare_runs_than_the_limit()
    {
        List<FakePluginEffectBlocks> started = [];
        TaskCompletionSource gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Renderer renderer = new(Knobs("instrument"), started) { Gate = gate.Task };
        RenderRequest[] asked = [.. Enumerable.Range(0, 24).Select(i => Named("b" + (i % 6)))];
        ContinuousRuns runs = new();
        using Barrier together = new(asked.Length);
        Task<bool>[] all = [.. asked.Select(r => Task.Factory.StartNew(
            () =>
            {
                together.SignalAndWait();
                return runs.SpareAsync(renderer, r, most: 3);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap())];
        while (all.Count(t => t.IsCompleted) < asked.Length - 3) await Task.Yield();
        runs.Dispose();   // Stop, while all three start
        gate.SetResult();
        Assert.Equal(3, (await Task.WhenAll(all)).Count(got => got));
        Assert.Equal(3, started.Count);
        Assert.All(started, s => Assert.True(s.Disposed));
    }

    // Pins: the program of a block that was removed or renamed ran on until Stop or another song
    [Fact]
    public async Task The_program_of_a_block_that_left_the_song_ends_after_a_while()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        TimerClock clock = new();
        using ContinuousRuns runs = new() { Clock = clock };
        runs.OfSong(["p", "other"]);
        RenderRequest one = Knob("0.5"), other = Named("other");
        IContinuousRun plays = await runs.BorrowAsync(renderer, other, CancellationToken.None);
        runs.Return("p", renderer.RunKey(one), await runs.BorrowAsync(renderer, one, CancellationToken.None));
        runs.OfSong(["other"]);
        clock.Advance(ContinuousRuns.KeepsGone / 2);
        runs.OfSong(["p", "other"]);   // an Undo
        clock.Advance(ContinuousRuns.KeepsGone);
        await Task.WhenAll(runs.Leaving);
        Assert.False(started[1].Disposed);

        runs.OfSong([]);
        clock.Advance(ContinuousRuns.KeepsGone);
        await Task.WhenAll(runs.Leaving);
        Assert.True(started[1].Disposed);
        Assert.False(started[0].Disposed);   // the session of before still plays with it
        runs.Return("other", renderer.RunKey(other), plays);
        clock.Advance(ContinuousRuns.KeepsGone);
        await Task.WhenAll(runs.Leaving);
        Assert.True(started[0].Disposed);
    }

    // Pins: ten blocks that were removed kept ten plugin programs, each with the memory of its plugin
    [Fact]
    public async Task Only_the_newest_programs_wait_for_a_block_that_left_the_song()
    {
        List<FakePluginEffectBlocks> started = [];
        Renderer renderer = new(Knobs("instrument"), started);
        TimerClock clock = new();
        using ContinuousRuns runs = new() { Clock = clock };
        string[] names = [.. Enumerable.Range(0, ContinuousRuns.MostGone + 2).Select(n => "b" + n)];
        foreach (string name in names) runs.Return(name, renderer.RunKey(Named(name)), await runs.BorrowAsync(renderer, Named(name), CancellationToken.None));
        for (int left = 1; left <= names.Length; left++) runs.OfSong(names.Skip(left));   // one after the other
        Assert.True(SpinWait.SpinUntil(() => started.Count(b => b.Disposed) == 2, 5000));
        Assert.Equal([true, true, false, false, false, false], started.Select(b => b.Disposed));

        // one that comes back is found again, and waits its whole time when it leaves once more
        runs.OfSong([names[^1]]);
        clock.Advance(ContinuousRuns.KeepsGone / 2);
        runs.OfSong([]);
        clock.Advance(ContinuousRuns.KeepsGone / 2);
        Assert.True(SpinWait.SpinUntil(() => started.Count(b => b.Disposed) == 5, 5000));
        Assert.False(started[^1].Disposed);
        clock.Advance(ContinuousRuns.KeepsGone / 2);
        await Task.WhenAll(runs.Leaving);
        Assert.True(started[^1].Disposed);
    }

    // a clock whose timers go off when the test moves it
    private sealed class TimerClock : TimeProvider
    {
        private readonly List<Timer> timers = [];
        private TimeSpan now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Timer made = new(() => callback(state)) { Due = now + dueTime };
            timers.Add(made);
            return made;
        }

        public void Advance(TimeSpan by)
        {
            now += by;
            Timer[] due = [.. timers.Where(t => t.Due <= now)];
            timers.RemoveAll(due.Contains);
            foreach (Timer timer in due) timer.Go();
        }

        private sealed class Timer(Action what) : ITimer
        {
            public required TimeSpan Due { get; init; }

            public void Go() => what();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
                // it goes off once
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class FailingRun : IContinuousRun
    {
        public int Ended { get; private set; }

        public int BlockFrames => 2048;

        public int LatencyFrames => 0;

        public bool Retune(RenderRequest request, bool same) => throw new IOException("no state");

        public void Begin(RenderRequest request, int length, long frame) => throw new NotSupportedException();

        public float[] Play(float[]? input, float[]? key) => throw new NotSupportedException();

        public void Dispose() => Ended++;
    }

    private RenderRequest Named(string name)
    {
        RenderRequest request = Knob("0.5");
        request.Block.Name = name;
        return request;
    }

    private InstalledPlugin Knobs(string kind) => Plugin(kind) with
    {
        Params = [new PluginParam("cutoff", "Cutoff", 0, 1, 0.1) { Key = "7" }, new PluginParam("mix", "Mix", 0, 1, 0) { Key = "8" }],
    };

    private InstalledPlugin Foreign(string kind) => Knobs(kind) with
    {
        Foreign = new ForeignPlugin("clap", "a.clap", "00", 0, "x.y", "1.0.0", "x", 64, false, true, []),
    };

    private RenderRequest Knob(string cutoff, string type = "plugin-instrument")
    {
        RenderRequest request = Request(type, string.Empty);
        request.Block.Parameters.Add(new Parameter("cutoff", cutoff, 0));
        return request;
    }

    private static (string, double)[] Params(JsonArray events) =>
        [.. events.Where(e => e!["type"]!.GetValue<string>() == "param").Select(e => (e!["id"]!.GetValue<string>(), e["value"]!.GetValue<double>()))];

    private sealed class Renderer(InstalledPlugin plugin, List<FakePluginEffectBlocks> started) : IContinuousRenderer
    {
        public Task Gate { get; init; } = Task.CompletedTask;

        public int Latency { get; init; }

        public int? Settled { get; init; }

        public bool Retunes => PluginContinuousRun.Retunes(plugin);

        public string RunKey(RenderRequest request) => PluginContinuousRun.KeyOf(plugin, request);

        public Task<IContinuousRun> StartRunAsync(RenderRequest request, CancellationToken cancellationToken) => PluginContinuousRun.StartAsync(plugin, request, async _ =>
        {
            await Gate;
            FakePluginEffectBlocks made = new(Latency) { SettledLatency = Settled };
            lock (started) started.Add(made);
            return made;
        });
    }

    [Fact]
    public void A_plugin_that_does_not_answer_or_has_gone_is_an_error_of_AMPLE()
    {
        FakePluginInstrumentBlocks silent = new(0, gated: true);
        using PluginContinuousRun waits = new(Plugin("instrument"), silent, TimeSpan.FromMilliseconds(200));
        waits.Begin(Request("plugin-instrument", string.Empty), Bars * Bar, 0);
        Assert.Contains("gave no sound for 0.2 seconds", Assert.Throws<AmpleException>(() => waits.Play(null, null)).Message, StringComparison.Ordinal);

        using PluginContinuousRun broken = new(Plugin("instrument"), new FakePluginEffectBlocks(0) { Gain = double.NaN }, TimeSpan.FromSeconds(5));
        broken.Begin(Request("plugin-instrument", string.Empty), Bars * Bar, 0);
        Assert.Contains("not a number", Assert.Throws<AmpleException>(() => broken.Play(new float[4096], null)).Message, StringComparison.Ordinal);

        FakePluginInstrumentBlocks gone = new(0);
        using PluginContinuousRun fails = new(Plugin("instrument"), gone, TimeSpan.FromSeconds(5));
        fails.Begin(Request("plugin-instrument", string.Empty), Bars * Bar, 0);
        gone.FailNext();
        Assert.Contains("XY stopped", Assert.Throws<AmpleException>(() => fails.Play(null, null)).Message, StringComparison.Ordinal);
    }

    // Pins: a plugin is started again for what it only reads at its start, and not for the notes or the level of the block
    [Fact]
    public void The_key_of_a_run_is_what_the_plugin_starts_with()
    {
        InstalledPlugin plugin = Plugin("instrument");
        StandardRenderer renderer = new(plugin);
        RenderRequest one = Request("plugin-instrument", string.Empty);
        string key = renderer.RunKey(one);
        Assert.Equal(key, renderer.RunKey(Request("plugin-instrument", "-3")));
        Assert.Equal(key, renderer.RunKey(one with { Inputs = new Dictionary<string, byte[]>() }));
        Assert.NotEqual(key, renderer.RunKey(one with { Seed = 2 }));
        Assert.NotEqual(key, renderer.RunKey(one with { SamplesPerBar = Bar / 2 }));
        string state = PluginState.WriteFile(root, [1, 2, 3], "x.y");
        RenderRequest stated = Request("plugin-instrument", string.Empty);
        stated.Block.Parameters.Add(new Parameter("state", state, 0));
        Assert.NotEqual(key, renderer.RunKey(stated));
    }

    // Pins: a CLAP plugin is told once, at its start, whether it renders: in quick as in a build, and another word in the block starts it again
    [Fact]
    public void A_CLAP_plugin_hears_what_a_build_tells_it_and_starts_again_when_that_changes()
    {
        InstalledPlugin clap = Plugin("instrument") with { Foreign = new ForeignPlugin("clap", "a.clap", "00", 0, "x.y", "1.0.0", "x", 64, false, true, []) };
        StandardRenderer renderer = new(clap);
        RenderRequest told = Request("plugin-instrument", string.Empty), older = Request("plugin-instrument", string.Empty);
        foreach (RenderRequest r in new[] { told, older }) r.Block.Parameters.Add(new Parameter("plugin", "\"clap.x.y\"", 0));
        older.Block.Parameters.Add(new Parameter(ClapRender.Parameter, ClapRender.Legacy, 0));
        Assert.True(PluginRecipe.Of(clap, told, 0).Setup.Offline);
        Assert.False(PluginRecipe.Of(clap, older, 0).Setup.Offline);
        Assert.NotEqual(renderer.RunKey(told), renderer.RunKey(older));
    }

    // Pins: the second input of a VST3 effect goes on or off only at its start, so a key that is connected or taken away starts the plugin again
    [Fact]
    public void A_VST3_effect_starts_with_its_key_as_in_a_build_and_again_when_the_key_goes()
    {
        InstalledPlugin vst = Plugin("effect") with { Foreign = new ForeignPlugin("vst3", "a.vst3", "00", 0, "x.y", "1.0.0", "x", 64, false, true, []) };
        StandardEffectRenderer renderer = new(vst);
        RenderRequest plain = Request("plugin-effect", string.Empty), keyed = Request("plugin-effect", string.Empty, keyed: true);
        keyed.Block.Froms.Add(new FromLine("other", "audio", "key", 0, "other", "audio", "key"));
        Assert.False(PluginRecipe.Of(vst, plain, 0).Setup.Keyed);
        Assert.True(PluginRecipe.Of(vst, keyed, 0).Setup.Keyed);
        Assert.NotEqual(renderer.RunKey(plain), renderer.RunKey(keyed));
    }
}
