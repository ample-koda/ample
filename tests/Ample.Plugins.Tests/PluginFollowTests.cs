using System.Buffers.Binary;
using System.Text.Json.Nodes;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>M25: the keys play a copy of the plugin of the song. What is turned in the original is heard in the copy, and the copy never changes the original.</summary>
public sealed class PluginFollowTests : IDisposable
{
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-follow-" + Guid.NewGuid().ToString("N"));

    /// <summary>A plugin with one knob: every sample it makes is its level. Its state is the level.</summary>
    private sealed class Knob(double level) : IPluginEffectBlocks
    {
        private double level = level;
        private int loads;

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public event Action<JsonObject>? Notice;

        public double Level
        {
            get => Volatile.Read(ref level);
            set => Volatile.Write(ref level, value);
        }

        public int Loads => Volatile.Read(ref loads);

        public bool GivesState { get; init; } = true;

        public bool LoadsState { get; init; } = true;

        public int MostTurnsInABlock { get; private set; }

        /// <summary>A preset is chosen in its window: the level is another one and it says that its state changed.</summary>
        public void Preset(double to)
        {
            Level = to;
            Notice?.Invoke(new JsonObject { ["type"] = "stateDirty" });
        }

        /// <summary>Its knob is turned in its window.</summary>
        public void Turn(double to) => Notice?.Invoke(new JsonObject { ["type"] = "edited", ["id"] = "level", ["value"] = to, ["gesture"] = "change" });

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            int turns = 0;
            foreach (JsonObject e in events.OfType<JsonObject>().Where(e => (string?)e["type"] == "param"))
            {
                turns++;
                if ((string?)e["id"] == "level") Level = (double)e["value"]!;
            }

            MostTurnsInABlock = Math.Max(MostTurnsInABlock, turns);
            float[] made = new float[frames * 2];
            Array.Fill(made, (float)Level);
            return Task.FromResult(made);
        }

        public Task ResetAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => Task.FromResult(GivesState ? StateOf(Level) : null);

        public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
        {
            if (!LoadsState) return Task.FromResult(false);
            Level = BinaryPrimitives.ReadDoubleLittleEndian(state);
            Interlocked.Increment(ref loads);
            return Task.FromResult(true);
        }

        public void Dispose()
        {
        }
    }

    private static byte[] StateOf(double level)
    {
        byte[] bytes = new byte[8];
        BinaryPrimitives.WriteDoubleLittleEndian(bytes, level);
        return bytes;
    }

    private static InstalledPlugin Plugin() =>
        new("vendor.knob", "Knob", "1.0", "MIT", string.Empty, string.Empty, [new PluginParam("level", "Level", 0, 1, 0.1)],
            new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        { BuiltIn = true };

    public void Dispose() => PluginLiveSessions.Forget(project);

    private PluginLiveSession Song(Knob plugin) => PluginLiveSessions.For(project).Acquire(new PluginSessionKey(project, "lead", "vendor.knob", "1.0", "out:2"), () => plugin);

    // no wait before a state is read: a test waits for what it hears, never for a time
    private PluginLiveInstrument Copy(Knob plugin, double level = 0.1, string state = "") => PluginLiveInstrument.Over(
        "copy", _ => plugin, [], 1 << 22, deviceBufferFrames: 256,
        follower: PluginFollow.Start(project, "lead", new Dictionary<string, double> { ["level"] = level }, state, TimeSpan.Zero));

    private static bool Hears(PluginLiveInstrument copy, double level)
    {
        float[] sound = new float[256];
        return SpinWait.SpinUntil(
            () =>
            {
                // at the pace of a device: a copy that is read faster than it makes sound is past its last frame in seconds, and silent from there on
                int before = copy.Underruns;
                copy.RenderFloat(sound, 128, 2);
                bool heard = Math.Abs(sound[254] - level) < 1e-6;
                if (!heard) Thread.Sleep(copy.Underruns > before ? 20 : 3);   // test-pattern-ok: the pace of a sound device, not a wait for a result
                return heard;
            },
            TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void A_knob_of_the_window_is_heard_in_the_copy_and_the_song_gets_nothing_from_the_keys()
    {
        Knob song = new(0.1), keys = new(0.1);
        PluginLiveSession session = Song(song);
        using PluginLiveInstrument copy = Copy(keys);
        Assert.True(Hears(copy, 0.1));
        song.Turn(0.7);
        Assert.True(Hears(copy, 0.7));
        Assert.True(session.Changes.TryRead(out string key, out double value));   // the turn itself, once: the way it always went
        Assert.Equal(("level", 0.7), (key, value));

        copy.NoteOn(60, 100);
        copy.SetParam("level", 0.9);   // whatever the keys do stays with the copy
        Assert.True(Hears(copy, 0.9));
        Assert.True(session.Changes.IsEmpty);
        Assert.Equal((0.1, 0), (song.Level, song.Loads));   // the song did not ask for a block here, and nobody loaded a state into it
    }

    [Fact]
    public async Task A_knob_of_the_Studio_that_goes_to_the_twin_of_the_song_reaches_the_copy()
    {
        PluginLiveSession session = Song(new Knob(0.1));
        using PluginLiveInstrument copy = Copy(new Knob(0.1));
        await session.ProcessAsync(4, [new JsonObject { ["at"] = 0, ["type"] = "param", ["id"] = "level", ["value"] = 0.4 }], null, null, CancellationToken.None);
        Assert.True(Hears(copy, 0.4));
    }

    [Fact]
    public void A_preset_is_loaded_as_a_whole_and_a_knob_after_it_wins()
    {
        Knob song = new(0.1), keys = new(0.1);
        Song(song);
        using PluginLiveInstrument copy = Copy(keys);
        song.Turn(0.3);
        Assert.True(Hears(copy, 0.3));
        song.Preset(0.6);
        Assert.True(Hears(copy, 0.6));   // the 0.3 of before does not come back over it
        Assert.Equal(1, keys.Loads);
        song.Turn(0.2);
        Assert.True(Hears(copy, 0.2));
        Assert.Equal(0, song.Loads);
    }

    [Fact]
    public void The_copy_starts_with_a_preset_the_song_does_not_have_yet()
    {
        Knob song = new(0.1);
        Song(song);
        song.Preset(0.8);   // nobody followed
        using PluginLiveInstrument copy = Copy(new Knob(0.1));
        Assert.True(Hears(copy, 0.8));
    }

    [Theory]
    [InlineData(false, true, "it gives no state")]
    [InlineData(true, false, "it does not load a state while it runs")]
    public void A_state_that_cannot_be_copied_leaves_the_copy_playing_and_a_line_says_so(bool gives, bool loads, string why)
    {
        Knob song = new(0.1) { GivesState = gives };
        Song(song);
        List<string> log = [];
        PluginLiveSessions.For(project).Said += (block, line) =>
        {
            lock (log) log.Add(block + ": " + line);
        };
        using PluginLiveInstrument copy = Copy(new Knob(0.1) { LoadsState = loads });
        song.Preset(0.6);
        string line = $"The keys play this plugin with the settings it had: {why}.";
        Assert.True(SpinWait.SpinUntil(() => PluginFollow.MessageOf(project, "lead") == line, TimeSpan.FromSeconds(20)));
        Assert.True(Hears(copy, 0.1));
        Assert.False(copy.Failed);
        song.Turn(0.5);
        Assert.True(Hears(copy, 0.5));   // its knobs still follow
        Assert.True(SpinWait.SpinUntil(() => { lock (log) return log.Count > 0; }, TimeSpan.FromSeconds(20)));
        lock (log) Assert.Equal(["lead: " + line], log);
    }

    [Fact]
    public void Two_threads_that_say_something_at_once_do_not_lose_a_line()
    {
        // the copy says that it does not take the state while the reader says that the state was read: the first must stay
        using Barrier start = new(2);
        PluginFeed? feed = null;
        const int rounds = 20_000;
        int lost = 0;
        Thread reader = new(() =>
        {
            for (int i = 0; i < rounds; i++)
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(20))) return;
                feed!.Say(FollowTrouble.Read, string.Empty);
                if (!start.SignalAndWait(TimeSpan.FromSeconds(20))) return;
            }
        });
        reader.IsBackground = true;
        for (int i = 0; i < rounds; i++)
        {
            feed = new PluginFeed(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, _ => { });
            feed.Say(FollowTrouble.Read, "it gives no state");
            if (i == 0) reader.Start();
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(20)));
            feed.Say(FollowTrouble.Load, "it does not load a state while it runs");
            Assert.True(start.SignalAndWait(TimeSpan.FromSeconds(20)));
            if (!feed.Message.Contains("does not load", StringComparison.Ordinal)) lost++;
        }

        Assert.True(reader.Join(TimeSpan.FromSeconds(20)));
        Assert.Equal(0, lost);
    }

    [Fact]
    public void The_last_line_that_is_told_is_the_message_also_when_the_listener_is_slow()
    {
        using ManualResetEventSlim inside = new(false), go = new(false);
        List<string> told = [];
        PluginFeed feed = new(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, line =>
        {
            if (line.Length > 0)
            {
                inside.Set();
                go.Wait(TimeSpan.FromSeconds(20));
            }

            lock (told) told.Add(line);
        });
        Thread copy = new(() => feed.Say(FollowTrouble.Load, "it does not load a state while it runs")) { IsBackground = true };
        copy.Start();
        Assert.True(inside.Wait(TimeSpan.FromSeconds(20)));
        feed.Say(FollowTrouble.Load, string.Empty);   // over, while the first line is still on its way
        Assert.Empty(feed.Message);
        go.Set();
        Assert.True(copy.Join(TimeSpan.FromSeconds(20)));
        Assert.Equal(2, told.Count);
        Assert.Empty(told[^1]);
    }

    [Fact]
    public void A_fast_knob_is_one_value_in_the_next_block()
    {
        PluginFeed feed = new(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, _ => { });
        for (int i = 1; i <= 100_000; i++) feed.Turned("level", i);
        Assert.Equal(1, feed.Kept);
        long taken = 0;
        Assert.Equal([("level", 100_000.0)], feed.Take(ref taken, out byte[]? state));
        Assert.Null(state);
        Assert.Empty(feed.Take(ref taken, out _));
        for (int i = 0; i < PluginFeed.MostKeys + 100; i++) feed.Turned("p" + i, 1);
        Assert.Equal(PluginFeed.MostKeys, feed.Kept);
    }

    [Fact]
    public void Turns_before_a_state_was_read_are_in_it_and_turns_after_go_over_it()
    {
        PluginFeed feed = new(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, _ => { });
        long taken = 0;
        feed.Turned("old", 1);
        feed.Dirty(_ =>
        {
            feed.Turned("new", 2);   // while the plugin answers
            return Task.FromResult<byte[]?>(StateOf(0.5));
        });
        byte[]? state = null;
        IReadOnlyList<(string Key, double Value)> turned = [];
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                taken = 0;
                turned = feed.Take(ref taken, out state);
                return state is not null;
            },
            TimeSpan.FromSeconds(20)));
        Assert.Equal([("new", 2.0)], turned);
        Assert.Equal(StateOf(0.5), state);
    }

    // the song stands still: a knob of the Studio waits for the next block of its plugin, and a preset is read before that block comes
    [Fact]
    public async Task A_knob_that_waits_for_the_next_block_is_not_lost_when_the_state_is_read()
    {
        PluginLiveSession session = Song(new Knob(0.5));
        PluginFeed feed = new(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, _ => { });
        feed.Turned("level", 0.8);
        feed.Turned("tone", 0.3);   // the plugin has this one
        session.SetParam("level", 0.8);
        (byte[]? state, IReadOnlySet<string> waiting) = await session.StateForKeysAsync(CancellationToken.None);
        Assert.Equal(StateOf(0.5), state);
        feed.Dirty(_ => Task.FromResult((state, waiting)));
        Assert.Equal([("level", 0.8)], TakeWithState(feed));
    }

    // the state holds what was turned before it was read; a copy that does not take the state still gets those knobs, also when it started late
    [Fact]
    public void A_knob_from_before_a_state_that_the_copy_refuses_still_reaches_it()
    {
        PluginFeed feed = new(new Dictionary<string, double>(), string.Empty, TimeSpan.Zero, _ => { });
        PluginFollower follower = new(feed, () => { });
        feed.Turned("level", 0.7);
        feed.Dirty(_ => Task.FromResult<byte[]?>(StateOf(0.7)));
        Assert.Empty(TakeWithState(feed));
        Dictionary<string, double> waiting = [];
        follower.Take(new Knob(0.1) { LoadsState = false }, waiting, CancellationToken.None);
        Assert.Equal(0.7, waiting["level"]);
        waiting.Clear();
        Knob takes = new(0.1);
        follower.Again();
        follower.Take(takes, waiting, CancellationToken.None);
        Assert.Empty(waiting);
        Assert.Equal(0.7, takes.Level);
    }

    // the text changes while a copy is being made: a second copy is made with the new text, and the first one goes. Undo then has to reach the second one
    [Fact]
    public void A_copy_that_took_over_while_the_text_changed_hears_the_undo()
    {
        PluginFollower first = PluginFollow.Start(project, "lead", new Dictionary<string, double> { ["level"] = 0.1 }, string.Empty, TimeSpan.Zero);
        PluginFollow.Written(project, Block("0.4"), Plugin());   // as the maker of a copy does before it starts one (LiveMakers.CopyOf)
        PluginFollower second = PluginFollow.Start(project, "lead", new Dictionary<string, double> { ["level"] = 0.4 }, string.Empty, TimeSpan.Zero);
        first.Dispose();
        Dictionary<string, double> waiting = [];
        Knob keys = new(0.4);
        second.Take(keys, waiting, CancellationToken.None);
        waiting.Clear();
        PluginFollow.Written(project, Block("0.1"), Plugin());
        second.Take(keys, waiting, CancellationToken.None);
        Assert.Equal(0.1, waiting["level"]);
        second.Dispose();
    }

    private static IReadOnlyList<(string Key, double Value)> TakeWithState(PluginFeed feed)
    {
        byte[]? state = null;
        IReadOnlyList<(string Key, double Value)> turned = [];
        Assert.True(SpinWait.SpinUntil(
            () =>
            {
                long taken = 0;
                turned = feed.Take(ref taken, out state);
                return state is not null;
            },
            TimeSpan.FromSeconds(20)));
        return turned;
    }

    private static BlockNode Block(string level, double? state = null)
    {
        BlockNode b = new() { Type = "plugin-instrument", Name = "lead" };
        b.Parameters.Add(new Parameter("plugin", "vendor.knob", 0));
        if (level.Length > 0) b.Parameters.Add(new Parameter("level", level, 0));
        if (state is { } s) b.Parameters.Add(new Parameter("state", "\"" + PluginBlobs.IdOf(StateOf(s)) + "\"", 0));
        return b;
    }

    // Undo in the text, or a value that is typed: the copy goes along without a new process
    [Fact]
    public void The_text_of_the_song_turns_the_copy_and_a_line_that_goes_gives_the_default()
    {
        using PluginLiveInstrument copy = Copy(new Knob(0.1));
        PluginFollow.Written(project, Block("0.4"), Plugin());
        Assert.True(Hears(copy, 0.4));
        PluginFollow.Written(project, Block("0.45"), Plugin());
        Assert.True(Hears(copy, 0.45));   // a text after a text is taken at once
        PluginFollow.Written(project, Block(string.Empty), Plugin());
        Assert.True(Hears(copy, 0.1));
    }

    [Fact]
    public void A_text_that_is_behind_the_window_does_not_turn_the_knob_back()
    {
        PluginFeed feed = new(new Dictionary<string, double> { ["level"] = 0.1 }, string.Empty, TimeSpan.Zero, _ => { });
        long taken = 0;
        feed.Turned("level", 0.5);
        feed.Turned("level", 0.6);
        feed.Written(new Dictionary<string, double> { ["level"] = 0.5 }, null, ["level"]);   // written when the knob stood at 0.5
        Assert.Equal([("level", 0.6)], feed.Take(ref taken, out _));
    }

    [Fact]
    public void Another_state_in_the_text_is_loaded_with_the_written_values_over_it()
    {
        PluginFeed feed = new(new Dictionary<string, double> { ["level"] = 0.1, ["tone"] = 1 }, string.Empty, TimeSpan.Zero, _ => { });
        byte[] state = StateOf(0.5);
        Assert.False(feed.HasState(PluginBlobs.IdOf(state)));
        feed.Written(new Dictionary<string, double> { ["level"] = 0.1, ["tone"] = 1 }, state, ["tone"]);
        long taken = 0;
        Assert.Equal([("tone", 1.0)], feed.Take(ref taken, out byte[]? given));
        Assert.Equal(state, given);
        Assert.True(feed.HasState(PluginBlobs.IdOf(state)));   // the same id again is not loaded again
    }

    [Fact]
    public void Only_what_a_copy_cannot_follow_makes_it_again()
    {
        static string Text(BlockNode b) => string.Join('\n', PluginFollow.Fixed(b, Plugin()).Parameters.Select(p => p.Name + " " + p.Value));
        Assert.Equal(Text(Block("0.1")), Text(Block("0.9")));
        Assert.Equal(Text(Block("0.1", 0.2)), Text(Block("0.1", 0.3)));
        Assert.NotEqual(Text(Block("0.1")), Text(Block("0.1", 0.3)));   // a plugin that runs cannot go back to no state
        BlockNode other = Block("0.1");
        other.Parameters.Add(new Parameter("preset", "Bright", 0));
        Assert.NotEqual(Text(Block("0.1")), Text(other));
    }

    [Fact]
    public void A_copy_that_starts_again_gets_what_was_turned_before()
    {
        List<Knob> started = [];
        Knob Next()
        {
            started.Add(new Knob(0.1));
            return started[^1];
        }

        Knob song = new(0.1);
        Song(song);
        PluginFollower follower = PluginFollow.Start(project, "lead", new Dictionary<string, double> { ["level"] = 0.1 }, string.Empty, TimeSpan.Zero);
        song.Turn(0.7);
        Dictionary<string, double> waiting = [];
        follower.Take(Next(), waiting, CancellationToken.None);
        Assert.Equal(0.7, waiting["level"]);
        waiting.Clear();
        follower.Take(started[0], waiting, CancellationToken.None);
        Assert.Empty(waiting);
        follower.Again();
        follower.Take(Next(), waiting, CancellationToken.None);
        Assert.Equal(0.7, waiting["level"]);
        follower.Dispose();
        Assert.Equal(string.Empty, PluginFollow.MessageOf(project, "lead"));
        song.Turn(0.2);   // nobody follows: nothing happens
    }

    [Fact]
    public void The_name_of_a_copy_holds_the_name_of_the_block() =>
        Assert.Equal("my lead", PluginLiveInstrument.OriginalOf(PluginLiveInstrument.OwnNameOf("my lead")));
}
