using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Plugins.Glue;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// What a plugin gets when it is made again: the newest state, and over it only what is newer. The program that hosts a plugin and the Studio both do this, so the cases stand here
/// once and run against each: "set" and "send" give the knob a value with a block and without one, "state" gives the plugin a state in which the knob is at 0.9, "bare" one that does
/// not carry the knob, "turn" turns the knob in the window of the plugin, "preset" is a state that was chosen in the plugin, "read" asks for the state, "hold" and "free" keep its main thread busy.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class PluginMadeAgainTests
{
    public static TheoryData<string, string, string> Cases => new()
    {
        { "send 0.2, block, state", "given", "" },
        { "send 0.2, block, state, block, send 0.6, block", "given", "0.6" },
        { "send 0.2, block, state, send 0.6", "given", "0.6" },
        { "send 0.2, state, block", "given", "" },   // it waited: it never goes over the state
        { "send 0.2, state, send 0.6, block", "given", "0.6" },
        { "turn 0.2, state, block", "given", "" },   // no block came between: the turn waited, and is older than the state
        { "turn 0.2, state, turn 0.6, block", "given", "0.6" },
        { "turn 0.2, block, state", "given", "" },
        { "send 0.2, block, bare", "given", "0.2" },
        { "send 0.2, block, preset, read", "chosen", "" },
        { "send 0.2, block, preset, send 0.6, read", "chosen", "0.6" },
        { "send 0.2, block, preset, send 0.6, read, block, read", "chosen", "0.6" },
        { "hold, state, send 0.6, block, free, read", "given", "0.6" },   // the block gave the value to the plugin, and the state then went over it
        { "hold, state, send 0.6, block, free, read, block, read", "given", "0.6" },
    };

    [WindowsTheory("the window of a VST3 plugin is one of Windows")]
    [MemberData(nameof(Cases))]
    [InlineData("send 0.2, block, turn 0.2, preset", "chosen", "")]   // chosen in the window, and a jump before anybody asked for the state
    [InlineData("send 0.2, block, turn 0.2, preset, send 0.6", "chosen", "0.6")]
    [InlineData("state, block, turn 0.2, preset, read, block", "chosen", "")]
    [InlineData("send 0.2, block, turn 0.2, preset, state", "given", "")]
    public void The_program_that_hosts_the_plugin(string steps, string state, string over)
    {
        nint made = FakeVst3Plugin.Fresh();
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(made), new JsonObject { ["live"] = true });
        ManualResetEventSlim? menu = null;
        foreach (string step in Steps(steps))
        {
            switch (step.Split(' ')[0])
            {
                case "send":
                    glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = Number(step) });
                    break;
                case "block":
                    glue.Block([]);
                    break;
                case "turn":
                    glue.OpenWindow();
                    glue.Wait("gui.size");
                    FakeVst3Plugin.Move(Number(step));
                    glue.Wait("edited");
                    glue.Send(new JsonObject { ["type"] = "gui.close" });
                    glue.Wait("gui.closed");
                    break;
                case "state" or "bare":
                    FakeVst3Plugin.Carried = step == "state" ? 0.9 : null;
                    glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AQEB" });
                    break;
                case "preset":
                    FakeVst3Plugin.Sound = [2, 2, 2];
                    FakeVst3Plugin.Choose(0.9);
                    break;
                case "read":
                    glue.Send(new JsonObject { ["type"] = "state.get" });
                    glue.Wait("state");
                    break;
                case "hold":
                    glue.OpenWindow();
                    glue.Wait("gui.size");
                    FakeVst3Plugin.Menu = menu = new();
                    glue.Send(new JsonObject { ["type"] = "param", ["id"] = "7", ["value"] = 0.3 });   // the window shows it: the menu opens there
                    Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Mains.ContainsKey("menu"), TimeSpan.FromSeconds(20)), "the menu did not open");
                    break;
                case "free":
                    FakeVst3Plugin.Menu = null;
                    menu!.Set();
                    Assert.True(SpinWait.SpinUntil(() => Answers(glue), TimeSpan.FromSeconds(20)), "the main thread did not come back");
                    glue.Send(new JsonObject { ["type"] = "gui.close" });
                    glue.Wait("gui.closed");
                    break;
            }
        }

        if (Settled(steps)) Assert.Equal(Final(over), FakeVst3Plugin.Shown);
        FakeVst3Plugin.Voice.Drones = true;   // it does not get silent, so a jump makes it again
        glue.Send(new JsonObject { ["type"] = "reset" });
        Assert.True(SpinWait.SpinUntil(() => FakeVst3Plugin.Made == 2, TimeSpan.FromSeconds(20)), "it was not made again");
        FakeVst3Plugin.Blocks.Clear();
        glue.Block([]);
        Assert.Equal(state == "given" ? [1, 1, 1] : new byte[] { 2, 2, 2 }, FakeVst3Plugin.Sound);
        Assert.Equal(over, string.Join(' ', FakeVst3Plugin.Blocks.SelectMany(b => b).Select(b => Text(b.Value)).Distinct()));
        menu?.Dispose();
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_Studio(string steps, string state, string over)
    {
        Model first = new(), second = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first, () => second);
        foreach (string step in Steps(steps))
        {
            switch (step.Split(' ')[0])
            {
                case "send":
                    session.SetParam("7", Number(step));
                    break;
                case "block":
                    await BlockAsync(session);
                    break;
                case "turn":
                    first.Turn(Number(step));
                    break;
                case "state" or "bare":
                    first.Carried = step == "state" ? 0.9 : null;
                    await session.LoadStateAsync([1, 1, 1], CancellationToken.None);
                    break;
                case "preset":
                    (first.State, first.Knob) = ([2, 2, 2], 0.9);
                    break;
                case "read":
                    await session.GetStateAsync(CancellationToken.None);
                    break;
                case "hold":
                    first.Held = [];
                    break;
                case "free":
                    first.Free();
                    break;
            }
        }

        if (Settled(steps)) Assert.Equal(Final(over), first.Knob);
        await AgainAsync(session, first, second, state == "given" ? [1, 1, 1] : [2, 2, 2], over);
    }

    // a CLAP plugin has a turn of its window itself, so the program only writes it down: made again it got the turn over a newer state
    [Fact]
    public void A_turn_in_the_window_of_a_CLAP_plugin_is_older_than_a_state_that_comes_after_it()
    {
        nint made = FakeClapPlugin.Fresh();
        using GlueOnPipes glue = new("clap", () => ClapBackend.OpenEntry(made));
        glue.Send(new JsonObject { ["type"] = "gui.open", ["title"] = "Test" });
        Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Turns > 0, TimeSpan.FromSeconds(20)), "the window did not open");
        FakeClapPlugin.Moves.Enqueue((7, 0.2));
        Assert.Equal(0.2, (double)glue.Wait("edited")["value"]!);
        glue.Send(new JsonObject { ["type"] = "gui.close" });
        glue.Wait("gui.closed");
        FakeClapPlugin.Has = 0.9;
        glue.Send(new JsonObject { ["type"] = "state.set", ["data"] = "AQEB" });
        FakeClapPlugin.Voice.Drones = true;
        glue.Block([]);
        glue.Send(new JsonObject { ["type"] = "reset" });
        Assert.True(SpinWait.SpinUntil(() => FakeClapPlugin.Order.Count(o => o == "create") == 2, TimeSpan.FromSeconds(20)), "it was not made again");
        FakeClapPlugin.Blocks.Clear();
        glue.Block([]);
        Assert.DoesNotContain(FakeClapPlugin.Blocks.SelectMany(b => b), e => e.Value == 0.2);
    }

    // Pins: the instrument of the song kept values in a queue of its own, where a state of its session did not see them
    [Fact]
    public async Task A_value_of_the_instrument_of_the_song_is_older_than_a_state_that_comes_after_it()
    {
        Model first = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first);
        using PluginLiveInstrument song = Playing(session);
        Assert.True(song.SetParam("7", 0.2));   // it has enough sound ahead: no block takes the value
        first.Carried = 0.9;
        await session.LoadStateAsync([1, 1, 1], CancellationToken.None);
        GoesOn(song);
        Assert.Equal((0.9, 0), (first.Knob, first.Got.Count));
        Assert.True(song.SetParam("7", 0.6));
        GoesOn(song);
        Assert.Equal(0.6, first.Knob);
    }

    // Pins: a value that the instrument of the song sent with a block was in no book, so a plugin that was started again did not get it
    [Fact]
    public async Task A_value_of_the_instrument_of_the_song_comes_back_when_the_plugin_starts_again()
    {
        Model first = new(), second = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first, () => second);
        using (PluginLiveInstrument song = Playing(session))
        {
            song.SetParam("7", 0.2);
            GoesOn(song);
        }

        await AgainAsync(session, first, second, [], "0.2");
    }

    // Pins: the place was taken under a lock and the value written to the queue after it, so two callers could leave the older value as the last one
    [Theory]
    [InlineData("knob", "knob")]
    [InlineData("knob", "window")]
    [InlineData("window", "knob")]
    [InlineData("earlier", "knob")]
    public async Task Of_two_values_at_once_the_plugin_ends_on_the_one_that_is_kept(string one, string other)
    {
        Model first = new(), second = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first, () => second);
        long place = PluginLiveSession.NextPlace();
        Thread? late = null;
        session.BeforeSend = () =>
        {
            session.BeforeSend = null;
            late = new Thread(() => Give(other, 0.7));
            late.Start();
            // it is through, or it waits for this one
            Assert.True(SpinWait.SpinUntil(() => late.Join(0) || late.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(20)), "the second value hangs");
        };
        Give(one, 0.3);
        late!.Join();
        await BlockAsync(session);
        Assert.Equal(0.7, first.Knob);
        await AgainAsync(session, first, second, [], "0.7");

        void Give(string who, double value)
        {
            if (who == "knob") session.SetParam("7", value);
            else if (who == "window") session.WindowEdited("7", value, "change");
            else session.SetEarlier("7", value, place);
        }
    }

    // Pins: what was set before the instrument played in the session went in as the newest value, also over a state that the session got meanwhile (from the keys or the window)
    [Theory]
    [InlineData("send 0.2, state", 0.9)]
    [InlineData("state, send 0.2", 0.2)]
    [InlineData("send 0.2, state, send 0.6", 0.6)]
    [InlineData("turn 0.4, text", 0.0)]   // it waits in the queue of the session
    [InlineData("send 0.2, turn 0.4", 0.4)]
    [InlineData("turn 0.4, send 0.2", 0.2)]
    [InlineData("send 0.2, text", 0.0)]   // the keys or the window started the plugin from a newer text of the song
    [InlineData("text, send 0.2", 0.2)]
    [InlineData("send 0.2, bare", 0.0)]   // a value that waited goes with the others, also when the state does not carry the knob
    public async Task A_value_that_is_set_before_the_instrument_of_the_song_plays_keeps_its_place(string steps, double last)
    {
        Model first = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first);
        using ManualResetEventSlim starts = new();
        using PluginLiveInstrument song = PluginLiveInstrument.Over(
            "song",
            token =>
            {
                starts.Wait(token);
                return new SessionBlocks(session);
            },
            [],
            1 << 22);
        foreach (string step in Steps(steps))
        {
            if (step.StartsWith("send", StringComparison.Ordinal))
            {
                song.SetParam("7", Number(step));
            }
            else if (step.StartsWith("turn", StringComparison.Ordinal))
            {
                first.Turn(Number(step));
            }
            else if (step == "text")
            {
                session.StartedFrom(PluginLiveSession.NextPlace());
            }
            else
            {
                first.Carried = step == "state" ? 0.9 : null;
                await session.LoadStateAsync([1, 1, 1], CancellationToken.None);
            }
        }

        starts.Set();
        Assert.True(SpinWait.SpinUntil(() => song.ProducedFrames >= 8192, TimeSpan.FromSeconds(20)), "it did not start");
        Assert.Equal(last, first.Knob);
    }

    private static PluginLiveInstrument Playing(PluginLiveSession session)
    {
        PluginLiveInstrument song = PluginLiveInstrument.Over("song", _ => new SessionBlocks(session), [], 1 << 22);
        Assert.True(SpinWait.SpinUntil(() => song.ProducedFrames >= 8192, TimeSpan.FromSeconds(20)), "it did not start");
        return song;
    }

    // the song plays a moment, so blocks are made again
    private static void GoesOn(PluginLiveInstrument song)
    {
        long to = song.ProducedFrames + 2048;
        song.Render(new int[4096 * 2], 4096, 2);
        Assert.True(SpinWait.SpinUntil(() => song.ProducedFrames >= to, TimeSpan.FromSeconds(20)), "no block was made");
    }

    // Pins: a state that did not get to the plugin made what was set before it count as older, and a restart lost it
    [Theory]
    [InlineData("refused")]
    [InlineData("fails")]
    [InlineData("cancelled")]
    public async Task A_state_that_does_not_get_there_changes_nothing(string how)
    {
        Model first = new(), second = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first, () => second);
        await session.LoadStateAsync([1, 1, 1], CancellationToken.None);
        session.SetParam("7", 0.2);
        await BlockAsync(session);
        session.SetParam("8", 0.4);   // still waits
        first.OnState = how switch
        {
            "refused" => Task.FromResult(false),
            "fails" => Task.FromException<bool>(new IOException("The pipe is being closed.")),
            _ => Task.FromCanceled<bool>(new CancellationToken(true)),
        };
        Task loads = session.LoadStateAsync([3, 3, 3], CancellationToken.None);
        if (how == "refused") await loads;
        else await Assert.ThrowsAnyAsync<Exception>(() => loads);
        await AgainAsync(session, first, second, [1, 1, 1], "0.2 0.4");
    }

    // the state is on its way when the program of the plugin stops: made again it gets that one, with what was set after it
    [Fact]
    public async Task A_plugin_that_stops_right_after_a_state_was_sent_gets_that_state()
    {
        Model first = new(), second = new();
        using PluginLiveSession session = new(new PluginSessionKey("song", "fx", "x", "1.0.0", string.Empty), first, () => second);
        session.SetParam("7", 0.2);
        await BlockAsync(session);
        first.Gone = true;
        await session.LoadStateAsync([3, 3, 3], CancellationToken.None);
        session.SetParam("7", 0.6);
        await AgainAsync(session, first, second, [3, 3, 3], "0.6");
    }

    private static async Task AgainAsync(PluginLiveSession session, Model first, Model second, byte[] state, string over)
    {
        first.Gone = true;
        await Assert.ThrowsAnyAsync<Exception>(() => BlockAsync(session));
        Assert.True(await session.TryRestartAsync(CancellationToken.None));
        await BlockAsync(session);
        Assert.Equal(state, second.State);
        Assert.Equal(over, string.Join(' ', second.Got.Select(Text).Order(StringComparer.Ordinal)));
    }

    private static Task<float[]> BlockAsync(PluginLiveSession session) => session.ProcessAsync(8, [], new float[16], null, CancellationToken.None);

    private static bool Answers(GlueOnPipes glue)
    {
        glue.Send(new JsonObject { ["type"] = "state.get" });
        return glue.Wait("state")["data"] is not null;
    }

    // a block ran after all that was given: the plugin has the value it will have again, or the one of its state
    private static bool Settled(string steps) => steps.EndsWith("block", StringComparison.Ordinal) || steps.EndsWith("block, read", StringComparison.Ordinal);

    private static double Final(string over) => over.Length == 0 ? 0.9 : double.Parse(over, CultureInfo.InvariantCulture);

    private static string[] Steps(string steps) => steps.Split(", ");

    private static double Number(string step) => double.Parse(step.Split(' ')[1], CultureInfo.InvariantCulture);

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    // the program of the plugin as the Studio sees it, with one knob ("7") that its state can carry
    private sealed class Model : IPluginEffectBlocks
    {
        private readonly HashSet<string> untaken = [];
        private double? late;

        public event Action<JsonObject>? Notice;

        public byte[] State { get; set; } = [];

        public double Knob { get; set; }

        public double? Carried { get; set; }

        public List<double> Got { get; } = [];

        public List<double>? Held { get; set; }   // the values that blocks took while a state waits

        public Task<bool>? OnState { get; set; }

        public bool Gone { get; set; }

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public bool StateBusy => Held is not null;

        public IReadOnlyDictionary<string, double> LastValues => Held is null ? new Dictionary<string, double> { ["7"] = Knob } : [];

        public IReadOnlyCollection<string> LastUntaken => [.. untaken];

        public void Turn(double to) => Notice?.Invoke(new JsonObject { ["type"] = "edited", ["id"] = "7", ["value"] = to, ["gesture"] = "change" });

        // the state goes over what the blocks gave; that goes over the state again with the next block
        public void Free()
        {
            if (Held!.Count > 0) untaken.Add("7");
            Knob = Carried ?? Knob;
            late = Held.Count > 0 ? Held[^1] : null;
            Held = null;
        }

        public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) =>
            Gone ? Task.FromException<byte[]?>(new IOException("The pipe has been ended.")) : Task.FromResult(StateBusy ? null : State);

        public async Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
        {
            if (OnState is { } answer && !await answer) return false;
            State = state;
            if (Held is null) Knob = Carried ?? Knob;
            return true;
        }

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            if (Gone) return Task.FromException<float[]>(new AmpleException("AMP5270", "it stopped"));
            if (late is { } again) Knob = again;
            late = null;
            untaken.Clear();
            foreach (JsonNode? e in events)
            {
                double value = (double)e!["value"]!;
                Got.Add(value);
                if ((string?)e["id"] == "7") Knob = value;
                Held?.Add(value);
            }

            return Task.FromResult(new float[frames * 2]);
        }

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public void Dispose()
        {
        }
    }
}
