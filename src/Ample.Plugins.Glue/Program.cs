using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Plugins.Glue;

/// <summary>
/// The glue. <c>--scan file</c> prints what a file holds as one line of JSON. <c>--run format file [index]</c> speaks the Standard (0.2) on its pipes.
/// It takes a file path from the machine's own catalogue (the Studio), never from a project, and never writes anywhere.
/// </summary>
internal static class Program
{
    private static Wire? wire;
    private static BlockingCollection<(byte Kind, byte[] Payload)?>? queue;
    private static IBackend? backend;
    private static volatile bool windowOpen;
    private static BlockingCollection<Action>? uiWork;   // the jobs of the editor thread; null: the window is served by the main loop (a window process)
    private static readonly ConcurrentQueue<(string Id, double Value)> pendingEdits = new();   // edits of the window that go into the next process call
    private static bool mainApart;   // the thread of the window is also the one that makes, keeps and ends the plugin (every format asks for one main thread)
    private static volatile bool mainHeld;   // the main thread did not come to a job in time and had no turn since: a menu of the plugin is open
    private static byte[]? initialState;
    private static volatile bool stateCameLate;   // a state that waited for the main thread is in now: what was set meanwhile is newer and goes over it again
    private static readonly KeptValues applied = new();   // what the host set since setup (also inside blocks): a reset puts it back
    private static bool dirty;
    private static volatile bool unread;   // the plugin can have another state than the last one that went over the wire: its window was open, or it said so
    private static readonly TimeSpan PumpFor = TimeSpan.FromMilliseconds(10);

    /// <summary>Called by a backend when the plugin says its state changed.</summary>
    internal static void StateDirty() => dirty = unread = true;

    // the word of a block that keeps the VST3 host of ample 3 and older (Vst3Host.Legacy: the glue knows nothing of the language)
    private const string OldVst3 = "ample-legacy-v0.3.1";

    private static int Main(string[] args)
    {
        using OwnPipes pipes = OwnPipes.Take();
        return Launch(args, pipes);
    }

    /// <summary>Does what the command line asks.</summary>
    /// <param name="args">The words of the command line.</param>
    /// <param name="pipes">The pipes to the host.</param>
    /// <param name="standIn">Makes the plugin of a test in place of the one in the file.</param>
    /// <returns>The exit code.</returns>
    internal static int Launch(string[] args, OwnPipes pipes, Func<string, IBackend>? standIn = null)
    {
        Native.BeDpiAware();
        try
        {
            bool old = args.Length > 2 && args[^1] == OldVst3;
            if (old) args = args[..^1];
            if (args.Length == 2 && args[0] == "--scan") return Scan(args[1], old, pipes.Output, standIn);
            if (args.Length is 3 or 4 && args[0] == "--run")
            {
                int index = args.Length == 4 && int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out int i) ? i : 0;
                return Serve(args[1], () => standIn?.Invoke(args[1]) ?? Open(args[1], args[2], index, old), pipes.Input, pipes.Output, oneThread: old);
            }

            OwnPipes.Line(
                pipes.Errors, "usage: ample-plugin-glue --scan <file> | --run <clap|legacy|vst3> <file> [index], and at the end " + OldVst3 + " for the VST3 host of ample 3");
            return 2;
        }
        catch (Exception ex)
        {
            OwnPipes.Line(pipes.Errors, ex.Message);
            return 1;
        }
    }

    private static string FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".clap" => "clap",
        ".vst3" => "vst3",
        ".dll" => "legacy",
        _ => string.Empty,
    };

    private static int Scan(string path, bool old, Stream output, Func<string, IBackend>? standIn)
    {
        string format = FormatOf(path);
        List<ScanInfo> found = format switch
        {
            { Length: > 0 } when standIn is not null => OneOf(standIn(format)),
            "clap" => ClapBackend.ScanFile(path),
            "vst3" => Vst3Backend.ScanFile(path, old),
            "legacy" => OneOf(LegacyBackend.Open(path)),
            _ => throw new InvalidOperationException("The file is not a plugin file."),
        };
        OwnPipes.Line(output, JsonSerializer.Serialize(found));
        return 0;
    }

    private static List<ScanInfo> OneOf(IBackend one)
    {
        using (one) return [one.Info];
    }

    private static IBackend Open(string format, string path, int index, bool old) => format switch
    {
        "clap" => ClapBackend.Open(path, index),
        "vst3" => Vst3Backend.Open(path, index, old),
        "legacy" => LegacyBackend.Open(path),
        _ => throw new InvalidOperationException("Unknown format."),
    };

    /// <summary>Serves one plugin on two streams until the host ends it. One at a time in a process.</summary>
    /// <param name="format">The format.</param>
    /// <param name="open">Makes the plugin.</param>
    /// <param name="input">What the host sends.</param>
    /// <param name="output">What the host reads.</param>
    /// <param name="oneThread">Whether the thread that renders also makes and keeps the plugin: the VST3 host of ample 3, which stays as it was.</param>
    /// <returns>The exit code.</returns>
    internal static int Serve(string format, Func<IBackend> open, Stream input, Stream output, bool oneThread = false)
    {
        mainHeld = false;
        Wire pipe = wire = new Wire(input, output);
        BlockingCollection<(byte Kind, byte[] Payload)?> frames = queue = [];
        Thread reader = new(() =>
        {
            while (true)
            {
                (byte, byte[])? frame = pipe.Read();
                frames.Add(frame);
                if (frame is null) return;
            }
        })
        { IsBackground = true, Name = "pipe" };
        reader.Start();
        int sampleRate = 44100, maxFrames = 2048;
        double tempo = 120;
        playsLive = rendersBuild = getsKey = soundsOn = false;
        told = null;
        held.Clear();
        pedals.Clear();
        try
        {
            while (true)
            {
                (byte Kind, byte[] Payload)? frame = Next();
                if (frame is null) return 0;
                if (frame.Value.Kind != 1) continue;
                JsonObject message = JsonNode.Parse(frame.Value.Payload) as JsonObject ?? [];
                switch (Text(message, "type"))
                {
                    case "hello":
                        wire.Send(new JsonObject { ["type"] = "hello", ["standard"] = "0.2", ["glue"] = format, ["sharedEditor"] = StartEditorThread(format), ["settles"] = true });
                        mainApart = !oneThread && uiWork is not null;
                        break;
                    case "setup":
                        sampleRate = (int)Num(message, "sampleRate", 44100);
                        maxFrames = (int)Math.Clamp(Num(message, "maxFrames", 2048), 64, 8192);
                        tempo = Num(message, "tempo", 120);
                        playsLive = message["live"] is JsonValue lv && lv.TryGetValue(out bool live) && live;
                        rendersBuild = message["offline"] is JsonValue ov && ov.TryGetValue(out bool offline) && offline;
                        getsKey = message["keyed"] is JsonValue kv && kv.TryGetValue(out bool keyed) && keyed;
                        initialState = message["state"] is JsonValue sv && sv.TryGetValue(out string? state) && !string.IsNullOrEmpty(state)
                            ? Convert.FromBase64String(state) : null;
                        Make(open, sampleRate, maxFrames, tempo);
                        applied.Clear();
                        stateCameLate = false;

                        if (message["params"] is JsonObject values)
                        {
                            foreach ((string key, JsonNode? v) in values)
                            {
                                if (v is not JsonValue n || !n.TryGetValue(out double d)) continue;
                                backend!.SetParam(key, d);
                                applied.Set(key, d);
                            }
                        }

                        (int latency, int tail) = (0, 0);
                        OnMain(() => (latency, tail) = (backend!.Latency, backend.Tail));
                        toldLatency = latency;
                        wire.Send(new JsonObject
                        {
                            ["type"] = "ready",
                            ["latency"] = latency,
                            ["tail"] = tail,
                            ["buses"] = new JsonArray([.. backend!.Info.Buses.Select(b => (JsonNode)new JsonObject { ["name"] = b.Name, ["direction"] = b.Direction, ["channels"] = b.Channels })]),
                        });
                        break;
                    case "process":
                        DoProcess(message);
                        break;
                    case "param":
                        backend?.SetParam(Text(message, "id"), Num(message, "value", 0));
                        applied.Set(Text(message, "id"), Num(message, "value", 0));
                        break;
                    case "settle":
                        wire.Send(new JsonObject { ["type"] = "settled", ["latency"] = Settled(message, maxFrames) });
                        break;
                    case "reset":
                        // a seek or a stop. No answer: the host does not wait for one. The plugin is cleared where it stands; one that does not get silent is started again
                        // with the same setup, state and values, which took Surge XT half a second at every jump. A plugin that has its window open keeps it (the window
                        // belongs to the instance); the host then hears what still rings until it dies away
                        if (backend is not null && !Cleared(sampleRate, maxFrames) && !windowOpen)
                        {
                            // a preset that nobody asked for yet. Only live: a build has the state of the song and nothing else, whatever the plugin says of itself
                            if (unread && playsLive) TryOnMain(() => Keep(backend.GetState(), backend.Values()), later: false);
                            backend.StopRendering();
                            OnMain(backend.Dispose);
                            Make(open, sampleRate, maxFrames, tempo);
                            unread = false;   // the plugin it was about is gone, also when it could not be asked
                            foreach ((string id, double value) in applied.Now) backend.SetParam(id, value);
                            applied.Again();
                        }

                        held.Clear();
                        pedals.Clear();
                        break;
                    case "state.set":
                        // the state a window made, for a plugin that started again: kept so that a reset loads it too
                        if (backend is not null && message["data"] is JsonValue setValue && setValue.TryGetValue(out string? setText) && !string.IsNullOrEmpty(setText))
                        {
                            byte[] given = Convert.FromBase64String(setText);
                            initialState = given;
                            soundsOn = false;   // another sound, which may well end
                            TakeEdits(null);   // a turn in the window that no block took yet is older too
                            applied.StateGiven(applied.Mark());   // what the song says over it comes after it
                            backend.DropWaiting();
                            // a menu of the plugin holds its main thread: the state then waits there, and the blocks go on
                            if (TryOnMain(
                                () =>
                                {
                                    backend?.SetState(given);
                                    applied.Again();   // what blocks took while the state waited is gone now
                                    applied.Said(Says(backend?.Values() ?? []));
                                    stateCameLate = true;
                                },
                                later: true)) stateCameLate = false;
                        }

                        break;
                    case "state.get":
                        byte[]? bytes = null;
                        IReadOnlyList<(string Key, double Value)> now = [];
                        unread = windowOpen;   // before the question: a change while it is answered counts again
                        if (TryOnMain(
                            () =>
                            {
                                (bytes, now) = (backend?.GetState(), backend?.Values() ?? []);
                                if (playsLive) Keep(bytes, now);   // a build that asks is made again with the state of the song, as one that does not
                            },
                            later: false))
                        {
                            // with what every knob says at this moment: the lines the song has of them follow the state
                            JsonObject said = [];
                            foreach ((string key, double value) in now) if (double.IsFinite(value)) said[key] = value;
                            wire.Send(new JsonObject
                            {
                                ["type"] = "state",
                                ["data"] = bytes is not null ? Convert.ToBase64String(bytes) : null,
                                ["values"] = said,
                                ["untaken"] = new JsonArray([.. applied.Untaken.Select(key => (JsonNode)key)]),   // here the host has a newer value than the plugin says
                            });
                        }
                        else
                        {
                            unread = true;
                            wire.Send(new JsonObject { ["type"] = "state", ["data"] = null, ["busy"] = true });   // the host asks again
                        }

                        break;
                    case "gui.open":
                        if (uiWork is { } openOn) openOn.Add(() => OpenWindow(message));
                        else OpenWindow(message);
                        break;
                    case "gui.close":
                        backend?.Flush();   // the last moves, while the window can still tell them
                        if (uiWork is { } closeOn) closeOn.Add(CloseWindow);
                        else CloseWindow();
                        break;
                    case "end":
                        return 0;
                    default:
                        // never silent: a host that sends what this glue does not know hears it (the plugin session fails with this text)
                        wire.Send(new JsonObject { ["type"] = "error", ["message"] = "Unknown message type: " + Text(message, "type") });
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            wire.Send(new JsonObject { ["type"] = "error", ["message"] = ex.Message });
            return 1;
        }
        finally
        {
            // the editor thread ends first: it must not touch a plugin that is being closed. With a main thread apart it closes the plugin itself, as its last work
            bool apart = mainApart;
            backend?.StopRendering();
            if (apart)
            {
                uiWork!.Add(() =>
                {
                    IBackend? last = backend;
                    windowOpen = false;   // no turn for the window after this
                    backend = null;
                    last?.Dispose();
                });
            }

            uiWork?.CompleteAdding();
            uiThread?.Join(2000);
            if (!apart) backend?.Dispose();
            backend = null;
            mainApart = false;
            uiThread = null;
            uiWork = null;
            windowOpen = false;
        }
    }

    // makes the plugin and starts it, with the state it has to begin with
    private static void Make(Func<IBackend> open, int sampleRate, int maxFrames, double tempo)
    {
        OnMain(() =>
        {
            backend = open();
            backend.Live = playsLive;
            backend.Offline = rendersBuild;
            backend.Keyed = getsKey;
            backend.Setup(sampleRate, maxFrames, tempo);
            if (initialState is not null) backend.SetState(initialState);
        });
        backend!.StartRendering();
        played = false;
    }

    private static bool played;   // it made a block, heard or not: it is not as it was at its start any more
    private static bool playsLive, rendersBuild, getsKey;
    private static int toldLatency;

    // a plugin that got another latency while it plays wants to be switched off and on for it. The host hears the new one and places the block with it from the next
    // start. Not in a build: what it did before the first block is in the first answer, and a restart would cut its sound
    private static void RestartWhenAsked()
    {
        if (!playsLive || !backend!.WantsRestart || mainHeld) return;   // a menu is open: at a later block
        int latency = toldLatency;
        backend.StopRendering();
        try
        {
            TryOnMain(
                () =>
                {
                    backend.Restart();
                    latency = backend.Latency;
                },
                later: false);
        }
        finally
        {
            backend.StartRendering();
        }

        if (latency == toldLatency) return;
        toldLatency = latency;
        wire!.Send(new JsonObject { ["type"] = "latency", ["latency"] = latency });
    }

    // On the main thread: what the plugin is now, for instance after a preset that was chosen in its window. Made again it has to be that. A turn that still waits is older when the
    // plugin says another value by now
    private static void Keep(byte[]? state, IReadOnlyList<(string Key, double Value)> now)
    {
        if (state is not { Length: > 0 } || backend is not { } running) return;
        Func<string, double?> says = Says(now);
        initialState = state;
        applied.Said(says);
        if (running.HasOwnEdits) return;
        for (int i = pendingEdits.Count; i > 0 && pendingEdits.TryDequeue(out (string Id, double Value) edit); i--)
        {
            if (says(edit.Id) is not { } value || KeptValues.Same(value, edit.Value)) pendingEdits.Enqueue(edit);
        }
    }

    // the turns in the window since the last block: a plugin that has them itself is only written down, another one gets them with the block, if there is one
    private static void TakeEdits(List<Ev>? events)
    {
        while (pendingEdits.TryDequeue(out (string Id, double Value) edit))
        {
            if (backend!.HasOwnEdits) applied.Set(edit.Id, edit.Value, taken: true);
            else events?.Add(new Ev(0, "param", 0, 100, edit.Id, edit.Value));
        }
    }

    private static Func<string, double?> Says(IReadOnlyList<(string Key, double Value)> now)
    {
        Dictionary<string, double> said = new(StringComparer.Ordinal);
        foreach ((string key, double value) in now) said[key] = value;
        return key => said.TryGetValue(key, out double value) ? value : null;
    }

    // other values for an effect that waits or plays on.
    // One that made no block yet gets them as at its start: they go in with its first block, and nothing is played before it. A block of silence would move its swing, its clock and
    // its glides on, a block further for every edit, and its first sound would not be that of the build.
    // One that played gets them with a block of silence and says the latency it has then. Its song stands still for that block. Not switched off and on: CHOW Tape Model forgets
    // its azimuth there. -1: it wants to be switched off and on, or a menu is open, so the latency is not known and the host starts it again
    private static int Settled(JsonObject message, int maxFrames)
    {
        JsonObject values = message["params"] as JsonObject ?? [];
        bool atItsStart = message["unplayed"] is JsonValue uv && uv.TryGetValue(out bool unplayed) && unplayed;
        if (atItsStart)
        {
            if (played || !backend!.ForgetParams()) return -1;
            applied.Clear();
        }

        foreach ((string key, JsonNode? node) in values)
        {
            if (node is not JsonValue v || !v.TryGetValue(out double value)) continue;
            backend!.SetParam(key, value);
            applied.Set(key, value);
        }

        if (atItsStart) return toldLatency;   // the latency of a start is asked before its first block too
        played = true;
        if (told is { } last) backend!.SetTransport(last with { Playing = false });
        long begun = applied.Mark();
        backend!.Process(maxFrames, [], backend.Info.Kind == "effect" ? new float[maxFrames * 2] : null, null, new float[maxFrames * 2]);
        applied.BlockRan(begun);
        if (told is { } place) backend.SetTransport(place);
        int latency = -1;
        // a plugin can tell its main thread with a message that it has another latency: that thread takes its messages between two jobs, so it is asked in the second one
        if (TryOnMain(() => { }, later: false)) TryOnMain(() => latency = backend.Latency, later: false);
        return backend.WantsRestart ? -1 : latency;
    }

    // how long the thread that renders waits for a busy main thread before it goes on: well under the time after which the host calls a plugin hung
    private const int BusyMs = 100;

    // and how long once it was found busy: a menu can stay open for minutes and the host asks for the state every second, while the sound waits
    private const int HeldMs = 10;

    private static readonly HashSet<(int Channel, int Note)> held = [];   // the notes the host holds down
    private static readonly HashSet<(int Channel, int Number)> pedals = [];   // and the pedals
    private static Transport? told;   // the last place in the song, when the host says one
    private static bool soundsOn;   // it did not get silent at an earlier reset: a drone, a long echo. It is started again at once

    // how soft counts as silent (-70 dB: a plugin can hiss by itself, Speldosa does at -78), how long it must stay so (the time between two echoes), and how
    // long the plugin may take to get there
    private const float Silent = 3e-4f;
    private const double SilentSeconds = 1;
    private static readonly TimeSpan SilentWithin = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan SureWithin = TimeSpan.FromMilliseconds(500);   // for one that is silent by then and not yet for so long

    // clears the plugin where it stands: lets go of what is held (the reset of a format says nothing of notes, and Surge XT plays them on), resets it, and lets what still
    // rings run out unheard. False: it still sounds, or its format has no reset
    private static bool Cleared(int sampleRate, int maxFrames)
    {
        if (soundsOn && !windowOpen) return false;
        played = true;
        float[] output = new float[maxFrames * 2];
        float[]? nothing = backend!.Info.Kind == "effect" ? new float[maxFrames * 2] : null;
        if (told is { } last) backend.SetTransport(last with { Playing = false });   // a sequencer or an arpeggio of the plugin stands still
        List<Ev> letGo = [.. pedals.Select(p => new Ev(0, "cc", p.Number, 0, string.Empty, 0) { Channel = p.Channel }),
            .. held.Select(h => new Ev(0, "off", h.Note, 0, string.Empty, 0) { Channel = h.Channel })];
        if (letGo.Count > 0) backend.Process(maxFrames, letGo, nothing, null, output);
        bool? cleared = ResetInPlace(backend.Reset);
        if (cleared == false) return false;
        bool leftOut = cleared is null;
        bool silent = RunsOut(sampleRate, maxFrames, nothing, output, out bool sounding);
        if (told is { } place) backend.SetTransport(place);
        // left out: the main thread was busy, which says nothing of how the plugin has to be cleared at the next place. With a window that is a menu, which can stay open, so
        // it rings on; without one the work ends by itself, and the plugin is made again
        if (leftOut && !silent) return windowOpen;
        soundsOn = sounding;
        return silent;
    }

    // lets what still rings run out unheard. False: it was not silent for long enough, and a plugin that is slow can be silent and not have shown it; "sounding" is one that surely was not
    private static bool RunsOut(int sampleRate, int maxFrames, float[]? nothing, float[] output, out bool sounding)
    {
        long since = System.Diagnostics.Stopwatch.GetTimestamp(), quiet = 0;
        do
        {
            backend!.Process(maxFrames, [], nothing, null, output);
            quiet = IsSilent(output) && backend.Aux.All(IsSilent) ? quiet + maxFrames : 0;
        }
        while (quiet < SilentSeconds * sampleRate && System.Diagnostics.Stopwatch.GetElapsedTime(since) < (quiet > 0 ? SureWithin : SilentWithin));

        sounding = quiet == 0;
        return quiet >= SilentSeconds * sampleRate;
    }

    // a value that is no number is not silent
    private static bool IsSilent(float[] sound) => Array.TrueForAll(sound, v => Math.Abs(v) < Silent);

    // what the host holds down after an event: the pedals that keep a note sounding are hold, sostenuto and the second hold
    private static void Remember(Ev e)
    {
        if (e.Type == "on" && e.Velocity > 0) held.Add((e.Channel, e.Note));
        else if (e.Type is "on" or "off") held.Remove((e.Channel, e.Note));
        else if (e.Type == "cc" && (e.Note is 64 or 66 or 69))
        {
            if (e.Value > 0) pedals.Add((e.Channel, e.Note));
            else pedals.Remove((e.Channel, e.Note));
        }
    }

    // clears what rings with the call of the format. A plugin that wants it on its main thread and has a menu open keeps ringing
    // Null: it was left out for that
    private static bool? ResetInPlace(Func<bool> reset)
    {
        if (!backend!.ResetsOnMain) return reset();
        bool cleared = false;
        return TryOnMain(() => cleared = reset(), later: false) ? cleared : null;
    }

    // does work on the thread the plugin sees as its main thread and waits for it; the thread that renders asks for no block meanwhile
    private static void OnMain(Action work) => DoOnMain(work, Timeout.Infinite, later: false);

    // as OnMain, but a main thread that is held (a menu of the plugin is open) is not waited for: the work is then left out, or done when that thread is free again
    private static bool TryOnMain(Action work, bool later) => DoOnMain(work, mainHeld ? HeldMs : BusyMs, later);

    private static bool DoOnMain(Action work, int patience, bool later)
    {
        if (!mainApart)
        {
            work();
            return true;
        }

        const int Waits = 0, Begun = 1, LeftOut = 2;
        int stage = Waits;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? fault = null;
        ManualResetEventSlim begun = new(), done = new();   // not disposed: work that is done later still sets them
        uiWork!.Add(() =>
        {
            if (Interlocked.CompareExchange(ref stage, Begun, Waits) != Waits) return;
            begun.Set();
            try
            {
                work();
            }
            catch (Exception ex)
            {
                fault = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
            }

            done.Set();
        });
        if (!begun.Wait(patience) && (later || Interlocked.CompareExchange(ref stage, LeftOut, Waits) == Waits))
        {
            mainHeld = true;
            return false;
        }

        done.Wait();
        fault?.Throw();
        return true;
    }

    private static Thread? uiThread;

    // the plugin's window lives on a thread of its own with its own message loop, next to the thread that renders: only a format with a window in the glue says so
    private static bool StartEditorThread(string format)
    {
        if (format is not ("clap" or "legacy" or "vst3")) return false;
        if (uiThread is not null) return true;
        try
        {
            uiWork = new BlockingCollection<Action>();
            Thread thread = new(EditorLoop) { IsBackground = true, Name = "plugin editor" };
            if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            uiThread = thread;
            return true;
        }
        catch (Exception ex) when (ex is ThreadStartException or OutOfMemoryException or InvalidOperationException)
        {
            uiWork = null;
            return false;
        }
    }

    private static void EditorLoop()
    {
        BlockingCollection<Action> work = uiWork!;
        bool left = false;   // messages wait: this round does not wait for work first
        while (!work.IsCompleted)
        {
            try
            {
                mainHeld = false;
                int wait = left ? 0 : 15;
                left = false;
                if (work.TryTake(out Action? job, wait)) job();
                if (!windowOpen)
                {
                    if (mainApart) left = Pump();   // a plugin can have work for its main thread without a window
                    continue;
                }

                if (dirty)
                {
                    dirty = false;
                    wire!.Send(new JsonObject { ["type"] = "stateDirty" });
                }

                left = Pump();
                backend?.Idle();
                TellSize();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException)
            {
                // the plugin or the pipe went away: the window is over
                windowOpen = false;
            }
        }
    }

    private static void CloseWindow()
    {
        bool was = windowOpen;
        backend?.CloseWindow();
        windowOpen = false;
        // the host's idle reader ends on this notice (also when the host closed the window itself)
        if (was && uiWork is not null) wire!.Send(new JsonObject { ["type"] = "gui.closed" });
    }

    private static void OpenWindow(JsonObject message)
    {
        if (backend is null) return;
        nint owner = (nint)(long)Num(message, "owner", 0);
        lastSize = default;   // a window that opens again tells its size again, also when it is the same
        try
        {
            unread = true;
            windowOpen = backend.OpenWindow(
                Text(message, "title"),
                owner,
                Num(message, "embed", 0) != 0,
                (id, place, gesture) =>
                {
                    JsonObject edited = new() { ["type"] = "edited", ["id"] = id, ["gesture"] = gesture };
                    if (place is { } known) edited["value"] = known;   // none when the hand took the knob or let it go: that says nothing about its place
                    wire!.Send(edited);
                    if (place is { } value && uiWork is not null && gesture != "begin" && pendingEdits.Count < 4096) pendingEdits.Enqueue((id, value));   // no blocks come in a window process: capped
                },
                () =>
                {
                    windowOpen = false;
                    wire!.Send(new JsonObject { ["type"] = "gui.closed" });
                });
        }
        catch (InvalidOperationException)
        {
            windowOpen = false;   // the host hears it below
        }

        if (!windowOpen)
        {
            wire!.Send(new JsonObject { ["type"] = "gui.closed" });
            return;
        }

        wire!.Send(new JsonObject { ["type"] = "gui.opened" });   // a window that floats tells no size
        TellSize();
    }

    private static void DoProcess(JsonObject message)
    {
        if (backend is null) throw new InvalidOperationException("process before setup");
        int frames = (int)Num(message, "frames", 0);
        float[]? input = null, key = null;
        if (message["input"] is JsonValue iv && iv.TryGetValue(out bool hasInput) && hasInput) input = Wire.Floats(NextAudio());
        if (message["key"] is JsonValue kv && kv.TryGetValue(out bool hasKey) && hasKey) key = Wire.Floats(NextAudio());
        List<Ev> events = [];
        if (message["events"] is JsonArray list)
        {
            foreach (JsonNode? node in list)
            {
                if (node is not JsonObject e) continue;
                string type = Text(e, "type");
                if (type == "transport")
                {
                    // the tempo, the meter and the place in the song of this block: not an event of the plugin
                    told = new Transport(
                        Num(e, "tempo", 120), (int)Num(e, "num", 4), (int)Num(e, "den", 4), (long)Num(e, "frame", 0), Num(e, "beats", 0), Num(e, "playing", 1) != 0);
                    backend.SetTransport(told.Value);
                    continue;
                }

                // a kind this glue does not know is left out, so a newer host can send more than an older glue plays
                if (!Ev.Known(type)) continue;
                events.Add(new Ev((int)Num(e, "at", 0), type, (int)Num(e, "note", 0), (int)Num(e, "velocity", 100), Text(e, "id"), Num(e, "value", 0))
                {
                    Channel = (int)Math.Clamp(Num(e, "channel", 0), 0, 15),
                });
            }
        }

        // what the person moved in the window since the last block goes into this one, as the host's own changes do
        TakeEdits(events);

        RestartWhenAsked();
        long begun = applied.Mark();   // a state that is loaded while this block runs makes them wait again
        if (stateCameLate)
        {
            // only what was in force before this block: what is scheduled in it comes at its own frame
            stateCameLate = false;
            foreach ((string id, double value) in applied.Now) backend.SetParam(id, value);
        }

        events = [.. events.OrderBy(e => e.At)];   // stable: at one frame a note off the host sent first stays before a note on
        events.ForEach(Remember);
        float[] output = new float[frames * 2];
        played = true;
        backend.Process(frames, events, input, key, output);
        applied.BlockRan(begun);
        foreach (Ev e in events) if (e.Type == "param") applied.Set(e.Param, e.Value, taken: true);   // in force from here on
        wire!.SendAudio(output, frames);
        // exactly the number of extra frames the host asked for (zeros for a bus the plugin does not have)
        int aux = (int)Math.Clamp(Num(message, "aux", 0), 0, 8);
        for (int i = 0; i < aux; i++) wire.SendAudio(i < backend.Aux.Length ? backend.Aux[i] : new float[frames * 2], frames);
        if (!windowOpen) dirty = false;   // a notice is only sent to a session that has a window (see Next), never between audio frames
    }

    private static byte[] NextAudio()
    {
        (byte Kind, byte[] Payload)? frame = Next();
        return frame is { Kind: 2 } audio ? audio.Payload : throw new InvalidOperationException("audio was expected");
    }

    // waits for the next frame. While a plugin window is open and no frame comes, the plugin is asked for what was moved in it; without a thread of its own the window
    // is served here too
    private static (byte Kind, byte[] Payload)? Next()
    {
        bool left = false;   // messages wait, only where this thread takes them itself
        while (true)
        {
            if (queue!.TryTake(out (byte, byte[])? frame, !windowOpen ? 200 : left ? 0 : 15)) return frame;
            left = false;
            if (windowOpen) backend?.Flush();
            if (windowOpen && uiWork is null)
            {
                if (dirty)
                {
                    dirty = false;
                    wire!.Send(new JsonObject { ["type"] = "stateDirty" });
                }

                left = Pump();
                backend?.Idle();
                TellSize();
            }
        }
    }

    // a plugin can change the size of its window after it is shown: the host follows
    private static void TellSize()
    {
        if (backend is null || !windowOpen) return;
        (int width, int height) = backend.WindowSize;
        if (width <= 0 || height <= 0 || (width, height) == lastSize) return;
        lastSize = (width, height);
        wire!.Send(new JsonObject { ["type"] = "gui.size", ["width"] = width, ["height"] = height });
    }

    private static (int, int) lastSize;

    // the messages of the window, for a short while: one that draws without a rest (CHOW Tape Model) always has a next one, and the rest of the loop has to come round too.
    // True when messages may be left. On the thread that also takes the frames of the host a frame goes before the next message
    private static bool Pump()
    {
        if (!OperatingSystem.IsWindows()) return false;
        long since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (Native.PeekMessage(out Native.Msg msg, 0, 0, 0, Native.PmRemove))
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
            if (System.Diagnostics.Stopwatch.GetElapsedTime(since) >= PumpFor || (uiWork is null && queue!.Count > 0)) return true;
        }

        return false;
    }

    private static string Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;

    // a number a host sent as an integer (a window handle) or as a fraction
    private static double Num(JsonObject o, string name, double fallback) =>
        o[name] is not JsonValue v ? fallback : v.TryGetValue(out double d) ? d : v.TryGetValue(out long l) ? l : v.TryGetValue(out int i) ? i : fallback;
}
