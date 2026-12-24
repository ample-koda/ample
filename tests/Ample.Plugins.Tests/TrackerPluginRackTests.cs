using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Plugins.Glue;
using Ample.Plugins.Standard;
using Ample.Storage.Projects;
using Ample.Storage.Takes;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Plugins.Tests;

/// <summary>The plugins of a tracker module: which one is meant, when it may run, what it is told, and what happens when it is not there (TEST-MATRIX-product.md section 9).</summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class TrackerPluginRackTests : IDisposable
{
    private const uint Id = 0x414D5054;   // "AMPT"
    private const string Master = "master m {\n  from t.audio -> audio\n}\n";
    private const int Quantum = 512;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-tracker-plugins-").FullName;
    private readonly Func<TrackerPluginRequest, TrackerPluginFacts>? look = TrackerPluginHost.Look;
    private readonly Func<TrackerPluginRequest, CancellationToken, TrackerPluginRack>? open = TrackerPluginHost.Open;
    private readonly IDisposable approvals;
    private readonly List<InstalledPlugin> installed = [];
    private readonly List<Tone> started = [];
    private Func<Tone> make = () => new Tone();

    public TrackerPluginRackTests()
    {
        approvals = PluginApprovals.Use(new PluginApprovals(Path.Combine(folder, "approvals.json")));
        TrackerPluginHosting hosting = new(() => installed, (plugin, setup, _) =>
        {
            Tone tone = make();
            tone.Setup = setup;
            tone.Plugin = plugin;
            started.Add(tone);
            return tone;
        });
        TrackerPluginHost.Look = hosting.Look;
        TrackerPluginHost.Open = hosting.Open;
    }

    public void Dispose()
    {
        TrackerPluginHost.Look = look;
        TrackerPluginHost.Open = open;
        approvals.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private InstalledPlugin Plugin(string name, string version = "1.0.0", string unique = "AMPT", bool approve = true)
    {
        string home = Path.Combine(folder, name + version);
        Directory.CreateDirectory(home);
        string file = Path.Combine(home, name + ".dll");
        File.WriteAllText(file, name + version);
        InstalledPlugin plugin = new(
            "test." + name, name, version, string.Empty, home, "none", [new PluginParam("level", "Level", 0, 1, 0.5) { Key = "0" }],
            new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Foreign = new ForeignPlugin("legacy", file, ForeignPlugins.HashFile(file), 0, unique, version, "AMPLE", 64, false, true, []),
        };
        installed.Add(plugin);
        if (approve) PluginApprovals.Current.Approve(plugin);
        return plugin;
    }

    private async Task<(Takebank Bank, BuildEngine Engine, string Root)> ProjectAsync(string name = "proj")
    {
        string root = Path.Combine(folder, name);
        PhysicalFileSystem fs = new();
        using OpenProject project = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "tracker");
        TrackerSongs.CopyTo(root, "plug");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        return (bank, new BuildEngine(bank, Paths.Spec, project.Manifest.Id, root), root);
    }

    private static async Task<BlockResult> BuildAsync(BuildEngine engine, string lines = "")
    {
        AmpleDocument doc = Parser.Parse(TrackerSongs.Song("plug", lines, more: Master), Paths.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await engine.BuildAsync(doc, new BuildOptions());
        return report.Blocks.Single(b => b.Block == "t");
    }

    private static float[] Sound(Takebank bank, BlockResult block, string role = "mix")   // the port audio of a tracker is mix in the takebank
    {
        using Stream stream = bank.OpenData(bank.GetTake(block.TakeId!).Data.Single(d => d.Role == role).DataId);
        using MemoryStream copy = new();
        stream.CopyTo(copy);
        return FloatTake.Decode(copy.ToArray()).Left;
    }

    private static string Said(Takebank bank, BlockResult block)
    {
        using Stream stream = bank.OpenData(bank.GetTake(block.TakeId!).Data.Single(d => d.Role == "warnings").DataId);
        return new StreamReader(stream).ReadToEnd();
    }

    private static TrackerPluginRequest Request(string root, bool live = false, params TrackerPluginLine[] lines)
    {
        TrackerLoaded loaded = TrackerSongs.Load("plug");
        TrackerSettingsResult settings = TrackerSongs.Settings(loaded, TrackerSongs.Block(("file", "plug.ampletracker")));
        return new TrackerPluginRequest(root, loaded.Module, TrackerDependencies.Plugins(loaded.Module), lines, 44_100, live)
        {
            Plan = TrackerPlayer.Prepare(loaded.Module, settings.Options, TrackerLimits.Default, CancellationToken.None),
        };
    }

    [Fact]
    [Trait("Tracker", "G-01")]
    public async Task A_plugin_that_is_not_installed_stops_the_build_with_its_slot_name_and_number_and_plugins_off_plays_without_it()
    {
        (Takebank bank, BuildEngine engine, _) = await ProjectAsync();
        BlockResult stopped = await BuildAsync(engine);
        Assert.Equal("failed", stopped.Status);
        Assert.Contains("AMP5812", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Slot 1", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Test tone", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("414D5054", stopped.Message, StringComparison.Ordinal);

        BlockResult off = await BuildAsync(engine, "  plugins off\n"), silent = await BuildAsync(engine, "  missing silent\n");
        Assert.Equal(["rendered", "rendered"], (string[])[off.Status, silent.Status]);
        Assert.Contains("plugins off", Said(bank, off), StringComparison.Ordinal);
        Assert.Contains("Slot 1", Said(bank, silent), StringComparison.Ordinal);
        Assert.Contains(Sound(bank, silent), v => v != 0);   // channel 1 is a sample and is heard
        Assert.Empty(started);
    }

    [Fact]
    [Trait("Tracker", "G-02")]
    public async Task A_plugin_that_is_not_approved_is_never_started_whatever_is_done_with_the_module()
    {
        InstalledPlugin plugin = Plugin("tone", approve: false);
        (_, BuildEngine engine, string root) = await ProjectAsync();
        TrackerLoaded loaded = TrackerSongs.Load("plug");
        _ = TrackerDependencies.Plugins(loaded.Module);
        TrackerPluginFacts facts = TrackerPluginHost.Look!(Request(root));
        Assert.Contains("Approve it in the Studio", Assert.Single(facts.Missing), StringComparison.Ordinal);
        BlockNode block = TrackerSongs.Block(("file", "trackers/plug.ampletracker"));
        Assert.NotNull(TrackerLive.TakeReason(block, root));

        BlockResult stopped = await BuildAsync(engine);
        Assert.Equal("failed", stopped.Status);
        Assert.Contains("AMP5812", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Approve it in the Studio", stopped.Message, StringComparison.Ordinal);
        Assert.Empty(started);

        PluginApprovals.Current.Approve(plugin);
        Assert.Equal("rendered", (await BuildAsync(engine)).Status);
        Assert.Single(started);
    }

    [Fact]
    [Trait("Tracker", "G-02")]
    public async Task A_VST3_plugin_that_only_older_songs_can_use_is_not_taken_for_a_tracker_and_is_never_started()
    {
        InstalledPlugin made = Plugin("tone");
        ForeignPlugin vst3 = made.Foreign! with { Format = "vst3" };
        InstalledPlugin older = made with { Foreign = vst3, OldHost = true }, now = made with { Foreign = vst3, Old = older };
        TrackerPluginLine line = new(1, "test.tone", string.Empty, true, 10000);
        installed.Clear();
        installed.Add(older);
        (_, BuildEngine engine, string root) = await ProjectAsync();
        Assert.Contains("songs up to ample 3", Assert.Single(TrackerPluginHost.Look!(Request(root, false, line)).Missing), StringComparison.Ordinal);
        BlockResult stopped = await BuildAsync(engine, "  plugin 1 {\n    id \"test.tone\"\n  }\n");
        Assert.Contains("songs up to ample 3", stopped.Message, StringComparison.Ordinal);
        Assert.Empty(started);

        installed.Clear();
        installed.Add(now);
        PluginApprovals.Current.Approve(now);
        Assert.Empty(TrackerPluginHost.Look!(Request(root, false, line)).Missing);
    }

    [Fact]
    [Trait("Tracker", "G-03")]
    [Trait("Speed", "Slow")]
    public async Task Notes_and_parameters_reach_the_plugin_at_their_frame_of_a_quantum()
    {
        Plugin("tone");
        (_, BuildEngine engine, _) = await ProjectAsync();
        Assert.Equal("rendered", (await BuildAsync(engine)).Status);
        Tone tone = Assert.Single(started);
        Assert.Equal(Quantum, tone.Setup!.MaxFrames);
        Assert.All(tone.Blocks, b => Assert.Equal(Quantum, b.Frames));
        (long Frame, JsonObject Event)[] events = [.. tone.Blocks.SelectMany((b, i) => b.Events.Select(e => (Frame: ((long)i * Quantum) + (int)e!["at"]!, Event: e.AsObject())))];
        (long on, JsonObject note) = Assert.Single(events, e => (string)e.Event["type"]! == "on");
        Assert.Equal(TrackerSongs.Row, on);
        Assert.Equal(60, (int)note["note"]!);
        Assert.Equal(0, (int)note["channel"]!);
        (long moved, JsonObject level) = Assert.Single(events, e => (string)e.Event["type"]! == "param");
        Assert.Equal(2 * TrackerSongs.Row, moved);
        Assert.Equal("0", (string)level["id"]!);
        Assert.Equal(64 / 127.0, (double)level["value"]!, 2);
        Assert.Contains(events, e => (string)e.Event["type"]! == "off" && e.Frame == 3 * TrackerSongs.Row);

        // the plugin is told the tempo and the place with every block
        JsonObject first = tone.Blocks[0].Events[0]!.AsObject(), later = tone.Blocks[21].Events[0]!.AsObject();
        Assert.Equal("transport", (string)first["type"]!);
        Assert.Equal(125, (double)first["tempo"]!, 6);
        Assert.Equal(0, (double)first["beats"]!, 9);
        Assert.Equal(21 * Quantum / (double)TrackerSongs.Row / 4, (double)later["beats"]!, 9);
    }

    [Fact]
    [Trait("Tracker", "G-03")]
    public void A_midi_message_in_pieces_becomes_one_event_and_a_system_message_stays_whole()
    {
        InstalledPlugin plugin = Plugin("tone");
        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder), CancellationToken.None);
        ITrackerPlugins plugins = rack.Plugins;
        Assert.True(plugins.Has(1));
        Assert.False(plugins.Has(2));
        Assert.False(plugins.Exact);
        Assert.Null(plugins.SaveState(1));
        plugins.Send(1, new TrackerPluginEvent(3, TrackerPluginEventKind.RawMidi, 1, 0x40_3C_91, 3, 1));
        plugins.Send(1, new TrackerPluginEvent(4, TrackerPluginEventKind.RawMidi, 1, 0x03_02_01_F0, 4, 0));
        plugins.Send(1, new TrackerPluginEvent(4, TrackerPluginEventKind.RawMidi, 1, 0xF7, 1, 1));
        plugins.Send(1, new TrackerPluginEvent(5, TrackerPluginEventKind.ProgramChange, 2, 7, 129, 0));
        plugins.Send(1, new TrackerPluginEvent(6, TrackerPluginEventKind.Bend, 1, 8192, 0, 0));
        plugins.Send(1, new TrackerPluginEvent(7, TrackerPluginEventKind.Parameter, 1, 5, 0, 1));   // the plugin has one parameter
        plugins.Process(1, new float[2 * Quantum], new float[2 * Quantum], Quantum);
        JsonObject[] sent = [.. Assert.Single(started).Blocks.Single().Events.Skip(1).Select(e => e!.AsObject())];
        Assert.Equal(["on", "midi", "cc", "cc", "program", "bend"], sent.Select(e => (string)e["type"]!));
        Assert.Equal((1, 60, 64), ((int)sent[0]["channel"]!, (int)sent[0]["note"]!, (int)sent[0]["velocity"]!));
        Assert.Equal("F0010203F7", (string)sent[1]["id"]!);
        Assert.Equal((0, 1), ((int)sent[2]["note"]!, (int)sent[2]["value"]!));
        Assert.Equal((32, 1), ((int)sent[3]["note"]!, (int)sent[3]["value"]!));
        Assert.Equal((1, 7), ((int)sent[4]["channel"]!, (int)sent[4]["note"]!));
        Assert.Equal(0, (double)sent[5]["value"]!, 12);
        Assert.Equal("test.tone", plugin.Id);
    }

    [Fact]
    [Trait("Tracker", "G-03")]
    public void The_glue_makes_the_same_bytes_of_the_events()
    {
        Assert.Equal(((byte)0xC3, (byte)7, (byte)0), new Ev(0, "program", 7, 0, string.Empty, 0) { Channel = 3 }.Midi()!.Value);
        Assert.Equal(((byte)0xB2, (byte)74, (byte)64), new Ev(0, "cc", 74, 0, string.Empty, 64) { Channel = 2 }.Midi()!.Value);
        Assert.Equal(((byte)0xE0, (byte)0x21, (byte)0x43), new Ev(0, "bend", 0, 0, string.Empty, (((0x43 << 7) | 0x21) / 8192.0) - 1).Midi()!.Value);
        Assert.Equal((byte)0x95, new Ev(0, "on", 60, 100, string.Empty, 0) { Channel = 5 }.Status(0x90));
        Assert.Equal([0xF0, 1, 2, 3, 0xF7], new Ev(0, "midi", 0, 0, "F0010203F7", 0).Message()!.Select(b => (int)b));
        Assert.Equal([0xF8], new Ev(0, "midi", 0, 0, "F8", 0).Message()!.Select(b => (int)b));
        foreach (string wrong in (string[])["", "F", "zz", "903C40", "F00102", new string('0', (2 * Ev.MaxMessage) + 2)]) Assert.Null(new Ev(0, "midi", 0, 0, wrong, 0).Message());
        Assert.True(Ev.Known("program") && Ev.Known("midi"));
        Assert.False(Ev.Known("transport"));
    }

    [Fact]
    [Trait("Tracker", "G-04")]
    public async Task The_state_comes_from_the_module_and_a_changed_one_is_a_file_of_its_own()
    {
        InstalledPlugin plugin = Plugin("tone");
        (_, BuildEngine engine, string root) = await ProjectAsync();
        byte[] module = await File.ReadAllBytesAsync(Path.Combine(root, "trackers", "plug.ampletracker"));
        byte[] bank = [1, 9, 8, 7];
        TrackerModule had = TrackerSongs.Load("plug").Module;
        TrackerModule with = had with { Plugins = [TrackerPluginState.WithHostState(had.Plugins[0], "vst2", bank)] };
        TrackerPluginNeed need = Assert.Single(TrackerDependencies.Plugins(with));
        Assert.Equal(bank, TrackerPluginHosting.StateOf(root, with, new TrackerPluginMatch(need, null, plugin, string.Empty)));

        byte[] changed = [1, 1, 2, 3, 4];
        string id = TrackerPluginHosting.KeepState(root, plugin, changed);
        TrackerPluginLine line = new(1, string.Empty, id, true, 10000);
        Assert.Equal(changed, TrackerPluginHosting.StateOf(root, with, new TrackerPluginMatch(need, line, plugin, string.Empty)));
        Assert.Equal("rendered", (await BuildAsync(engine, $"  plugin 1 {{\n    state \"{id}\"\n  }}\n")).Status);
        Assert.Equal(changed, Assert.Single(started).Setup!.State);
        Assert.Equal(module, await File.ReadAllBytesAsync(Path.Combine(root, "trackers", "plug.ampletracker")));

        // a slot that is mapped to another plugin does not get the state of the plugin it had
        InstalledPlugin other = Plugin("other", unique: "OTHR");
        Assert.Null(TrackerPluginHosting.StateOf(root, with, new TrackerPluginMatch(need, new TrackerPluginLine(1, other.Id, string.Empty, true, 10000), other, string.Empty)));
        AmpleException gone = Assert.Throws<AmpleException>(() =>
            TrackerPluginHosting.StateOf(root, with, new TrackerPluginMatch(need, line with { State = "sha256:" + new string('a', 64) }, plugin, string.Empty)));
        Assert.Equal("AMP5351", gone.DiagnosticCode);
    }

    [Fact]
    [Trait("Tracker", "G-05")]
    public async Task A_slot_plays_the_plugin_it_is_mapped_to_and_else_the_newest_with_its_number()
    {
        Plugin("tone");
        Plugin("tone", "1.10.0");
        Plugin("tone", "1.9.0");
        Plugin("other", unique: "OTHR");
        (_, BuildEngine engine, _) = await ProjectAsync();
        await BuildAsync(engine);
        await BuildAsync(engine, "  plugin 1 {\n    id \"test.other\"\n  }\n");
        Assert.Equal(["1.10.0", "1.0.0"], started.Select(t => t.Plugin!.Version));
        Assert.Equal(["test.tone", "test.other"], started.Select(t => t.Plugin!.Id));
        Assert.Equal("AMPT", TrackerPluginHosting.UniqueText(Id));
        Assert.Equal("A_B_", TrackerPluginHosting.UniqueText(0x4101_4200));
    }

    [Fact]
    [Trait("Tracker", "G-06")]
    public async Task A_plugin_that_dies_stops_a_build_with_its_slot_and_live_play_goes_on_without_it()
    {
        Plugin("tone");
        make = () => new Tone { DiesAt = 5 };
        (_, BuildEngine engine, string root) = await ProjectAsync();
        BlockResult stopped = await BuildAsync(engine);
        Assert.Equal("failed", stopped.Status);
        Assert.Contains("AMP5812", stopped.Message, StringComparison.Ordinal);
        Assert.Contains("Slot 1", stopped.Message, StringComparison.Ordinal);
        Assert.True(Assert.Single(started).Disposed);
        Assert.Null(PluginToolprints.Read(root, "tracker.vst2.414d5054"));   // no take was made with it

        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(root, live: true), CancellationToken.None);
        TrackerPluginSlots slots = Assert.IsType<TrackerPluginSlots>(rack.Plugins);
        List<string> told = [];
        slots.Trouble += told.Add;
        float[] input = new float[2 * Quantum], output = new float[2 * Quantum];
        for (int i = 0; i < 20; i++)
        {
            Array.Fill(output, 1);
            slots.Process(1, input, output, Quantum);
            if (i >= 5) Assert.All(output, v => Assert.Equal(0, v));
        }

        Assert.False(slots.Has(1));
        Assert.Equal(0, slots.Latency(1));
        Assert.Contains("Slot 1", Assert.Single(told), StringComparison.Ordinal);
        Assert.Equal(told, slots.Said);
    }

    [Fact]
    [Trait("Tracker", "G-06")]
    public void The_mix_of_the_block_scales_an_instrument_and_blends_an_effect()
    {
        Plugin("tone");
        float[] output = new float[2 * Quantum];
        using (TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder, false, new TrackerPluginLine(1, string.Empty, string.Empty, true, 2500)), CancellationToken.None))
        {
            rack.Plugins.Send(1, new TrackerPluginEvent(0, TrackerPluginEventKind.NoteOn, 1, 60, 127, 0));
            rack.Plugins.Process(1, new float[2 * Quantum], output, Quantum);
        }

        Assert.All(output, v => Assert.Equal(Tone.Level / 4, v, 6));
        installed[0] = installed[0] with { Kind = "effect" };
        float[] input = [.. Enumerable.Repeat(0.8f, 2 * Quantum)];
        using (TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder, false, new TrackerPluginLine(1, string.Empty, string.Empty, true, 5000)), CancellationToken.None))
        {
            rack.Plugins.Process(1, input, output, Quantum);
        }

        Assert.All(output, v => Assert.Equal((0.8f + (0.8f * Tone.Through)) / 2, v, 5));
    }

    [Fact]
    [Trait("Tracker", "G-07")]
    [Trait("Speed", "Slow")]
    public async Task Two_builds_are_equal_and_the_take_is_made_again_when_the_file_of_the_plugin_changes()
    {
        InstalledPlugin plugin = Plugin("tone");
        (Takebank one, BuildEngine first, string root) = await ProjectAsync("one");
        (Takebank two, BuildEngine second, _) = await ProjectAsync("two");
        BlockResult a = await BuildAsync(first), b = await BuildAsync(second);
        Assert.True(Sound(one, a).AsSpan().SequenceEqual(Sound(two, b)));
        Assert.Equal("cached", (await BuildAsync(first)).Status);
        TrackerPluginFacts facts = TrackerPluginHost.Look!(Request(root));
        Assert.Contains(plugin.Foreign!.FileHash, facts.Identity, StringComparison.Ordinal);

        await File.WriteAllTextAsync(plugin.Foreign.File, "another build of it");
        InstalledPlugin changed = plugin with { Foreign = plugin.Foreign with { FileHash = ForeignPlugins.HashFile(plugin.Foreign.File) } };
        installed[0] = changed;
        Assert.Contains("another hash", Assert.Single(TrackerPluginHost.Look!(Request(root)).Missing), StringComparison.Ordinal);
        PluginApprovals.Current.Approve(changed);
        Assert.Equal("rendered", (await BuildAsync(first)).Status);
    }

    [Fact]
    [Trait("Tracker", "G-08")]
    public async Task A_computer_without_the_plugin_plays_the_take_that_was_made_with_it()
    {
        Plugin("tone");
        (Takebank bank, BuildEngine engine, _) = await ProjectAsync();
        float[] made = Sound(bank, await BuildAsync(engine));
        installed.Clear();
        started.Clear();
        BlockResult kept = await BuildAsync(engine);
        Assert.Equal("cached", kept.Status);
        Assert.True(made.AsSpan().SequenceEqual(Sound(bank, kept)));

        // a block that changed needs the plugin, and one that lets it be silent never uses the take that was made with it
        BlockResult changed = await BuildAsync(engine, "  gain -3 dB\n");
        Assert.Equal("failed", changed.Status);
        Assert.Contains("AMP5812", changed.Message, StringComparison.Ordinal);
        BlockResult silent = await BuildAsync(engine, "  missing silent\n");
        Assert.Equal("rendered", silent.Status);
        Assert.False(made.AsSpan().SequenceEqual(Sound(bank, silent)));
        Assert.Empty(started);
    }

    [Theory]
    [InlineData("instrument", true, false)]
    [InlineData("instrument", true, true)]
    [InlineData("effect", false, false)]
    [InlineData("effect", false, true)]
    [Trait("Tracker", "G-06")]
    public void The_core_is_told_what_the_plugin_says_it_is_in_a_build_and_live(string kind, bool instrument, bool live)
    {
        Plugin("tone");
        installed[0] = installed[0] with { Kind = kind };
        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder, live: live), CancellationToken.None);
        Assert.Equal(instrument, rack.Plugins.IsInstrument(1));
        Assert.Null(rack.Plugins.IsInstrument(2));   // an empty slot says nothing
    }

    [Fact]
    [Trait("Tracker", "G-13")]
    public void A_live_plugin_that_dies_is_told_to_who_watches_also_afterwards()
    {
        Plugin("tone");
        make = () => new Tone { DiesAt = 1 };
        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder, live: true), CancellationToken.None);
        List<string> early = [], late = [];
        rack.Watch!(early.Add);
        for (int i = 0; i < 3; i++) rack.Plugins.Process(1, new float[2 * Quantum], new float[2 * Quantum], Quantum);
        Assert.Contains("Slot 1", Assert.Single(early), StringComparison.Ordinal);
        rack.Watch!(late.Add);
        Assert.Equal(early, late);
    }

    [Fact]
    [Trait("Tracker", "G-10")]
    public void A_live_plugin_is_told_the_beat_of_the_place_where_a_player_begins()
    {
        Plugin("tone");
        TrackerPluginRequest request = Request(folder, live: true);
        using TrackerPluginRack rack = TrackerPluginHost.Open!(request, CancellationToken.None);
        rack.Place!(request.Module, request.Plan!, 8L * TrackerSongs.Row);
        for (int i = 0; i < 2; i++) rack.Plugins.Process(1, new float[2 * Quantum], new float[2 * Quantum], Quantum);
        double[] beats = [.. Assert.Single(started).Blocks.Select(b => (double)b.Events[0]!["beats"]!)];
        Assert.Equal(2, beats[0], 9);
        Assert.Equal(2 + (Quantum / (double)TrackerSongs.Row / 4), beats[1], 9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Tracker", "G-10")]
    public void After_a_jump_a_live_plugin_is_as_it_began_and_then_gets_the_values_of_the_place(bool state)
    {
        Plugin("tone");
        byte[]? kept = state ? [1, 2, 3] : null;
        make = () => new Tone { State = kept };
        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder, live: true), CancellationToken.None);
        void Block() => rack.Plugins.Process(1, new float[2 * Quantum], new float[2 * Quantum], Quantum);
        Tone tone = Assert.Single(started);
        rack.Plugins.Send(1, new TrackerPluginEvent(7, TrackerPluginEventKind.Parameter, 0, 0, 0, 0.75f));
        rack.Plugins.Send(1, new TrackerPluginEvent(7, TrackerPluginEventKind.Controller, 2, 7, 30, 0));
        rack.Plugins.Send(1, new TrackerPluginEvent(7, TrackerPluginEventKind.Bend, 2, 9000, 0, 0));
        Block();
        Assert.Equal(1, tone.Asked);

        rack.Plugins.Reset(1);
        rack.Plugins.Send(1, new TrackerPluginEvent(0, TrackerPluginEventKind.Parameter, 0, 0, 0, 0.25f));
        Block();
        Assert.Equal(state ? 1 : 0, tone.Restored.Count);
        if (state) Assert.Equal(kept, tone.Restored[0]);
        string[] told = [.. tone.Blocks[^1].Events.Skip(1).Select(e => $"{e!["type"]} {e["value"]}")];
        string[] want = [.. state ? Array.Empty<string>() : ["param 0.5"], "cc 100", "bend 0", "param 0.25"];
        Assert.Equal(want, told);
        Assert.Equal(1, tone.Asked);

        // nothing was moved in between: the second reset asks for nothing and sets nothing but what the block before it moved
        rack.Plugins.Reset(1);
        rack.Plugins.Reset(1);
        Block();
        Assert.Equal(state ? 2 : 0, tone.Restored.Count);
    }

    [Fact]
    [Trait("Tracker", "G-10")]
    public void A_build_never_asks_a_plugin_for_its_state()
    {
        Plugin("tone");
        using TrackerPluginRack rack = TrackerPluginHost.Open!(Request(folder), CancellationToken.None);
        rack.Plugins.Send(1, new TrackerPluginEvent(0, TrackerPluginEventKind.Parameter, 0, 0, 0, 0.75f));
        rack.Plugins.Process(1, new float[2 * Quantum], new float[2 * Quantum], Quantum);
        Assert.Equal(0, Assert.Single(started).Asked);
    }

    /// <summary>A plugin of the tests: an instrument that holds a level from the frame of a note on to the frame of its note off, and lets a part of an input through.</summary>
    private sealed class Tone : IPluginEffectBlocks
    {
        public const float Level = 0.25f, Through = 0.5f;
        private bool held;

        public PluginSetup? Setup { get; set; }

        public InstalledPlugin? Plugin { get; set; }

        public int DiesAt { get; init; } = int.MaxValue;

        public List<(int Frames, JsonArray Events)> Blocks { get; } = [];

        public bool Disposed { get; private set; }

        /// <summary>Gets the state it gives when it is asked.</summary>
        public byte[]? State { get; init; }

        public int Asked { get; private set; }

        public List<byte[]> Restored { get; } = [];

        public int Latency => 0;

        public int Tail => 0;

        public bool SharedEditor => false;

        public IReadOnlyList<float[]> LastAux => [];

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            if (Blocks.Count >= DiesAt) throw new AmpleException("AMP5270", "The plugin ended.");
            Blocks.Add((frames, (JsonArray)events.DeepClone()));
            float[] output = new float[2 * frames];
            for (int i = 0; i < frames; i++)
            {
                foreach (JsonNode? e in events)
                {
                    if ((int)e!["at"]! == i && (string)e["type"]! is "on" or "off") held = (string)e["type"]! == "on";
                }

                output[2 * i] = (held ? Level : 0) + ((input?[2 * i] ?? 0) * Through);
                output[(2 * i) + 1] = (held ? Level : 0) + ((input?[(2 * i) + 1] ?? 0) * Through);
            }

            return Task.FromResult(output);
        }

        public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(State);
        }

        public Task<bool> SetStateAsync(byte[] state, CancellationToken cancellationToken)
        {
            Restored.Add(state);
            return Task.FromResult(true);
        }

        public Task ResetAsync(CancellationToken cancellationToken)
        {
            held = false;
            return Task.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }
}
