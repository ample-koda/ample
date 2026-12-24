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
    private static byte[]? initialState;
    private static readonly Dictionary<string, double> applied = new(StringComparer.Ordinal);   // what the host set since setup (also inside blocks): a reset puts it back
    private static bool dirty;

    /// <summary>Called by a backend when the plugin says its state changed.</summary>
    internal static void StateDirty() => dirty = true;

    // the word of a block that keeps the VST3 host of ample 3 and older (Vst3Host.Legacy: the glue knows nothing of the language)
    private const string OldVst3 = "ample-legacy-v0.3.1";

    private static int Main(string[] args)
    {
        Native.BeDpiAware();
        try
        {
            bool old = args.Length > 2 && args[^1] == OldVst3;
            if (old) args = args[..^1];
            if (args.Length == 2 && args[0] == "--scan") return Scan(args[1], old);
            if (args.Length is 3 or 4 && args[0] == "--run")
            {
                int index = args.Length == 4 && int.TryParse(args[3], NumberStyles.None, CultureInfo.InvariantCulture, out int i) ? i : 0;
                return Run(args[1], args[2], index, old);
            }

            Console.Error.WriteLine("usage: ample-plugin-glue --scan <file> | --run <clap|legacy|vst3> <file> [index], and at the end " + OldVst3 + " for the VST3 host of ample 3");
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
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

    private static int Scan(string path, bool old)
    {
        string format = FormatOf(path);
        List<ScanInfo> found = format switch
        {
            "clap" => ClapBackend.ScanFile(path),
            "vst3" => Vst3Backend.ScanFile(path, old),
            "legacy" => OneOf(LegacyBackend.Open(path)),
            _ => throw new InvalidOperationException("The file is not a plugin file."),
        };
        Console.Out.WriteLine(JsonSerializer.Serialize(found));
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

    private static int Run(string format, string path, int index, bool old)
    {
        Stream input = Console.OpenStandardInput(), output = Console.OpenStandardOutput();
        wire = new Wire(input, output);
        queue = [];
        Thread reader = new(() =>
        {
            while (true)
            {
                (byte, byte[])? frame = wire.Read();
                queue.Add(frame);
                if (frame is null) return;
            }
        }) { IsBackground = true, Name = "pipe" };
        reader.Start();
        int sampleRate = 44100, maxFrames = 2048;
        double tempo = 120;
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
                        wire.Send(new JsonObject { ["type"] = "hello", ["standard"] = "0.2", ["glue"] = format, ["sharedEditor"] = StartEditorThread(format) });
                        break;
                    case "setup":
                        sampleRate = (int)Num(message, "sampleRate", 44100);
                        maxFrames = (int)Math.Clamp(Num(message, "maxFrames", 2048), 64, 8192);
                        tempo = Num(message, "tempo", 120);
                        backend = Open(format, path, index, old);
                        backend.Setup(sampleRate, maxFrames, tempo);
                        initialState = null;
                        applied.Clear();
                        if (message["state"] is JsonValue sv && sv.TryGetValue(out string? state) && !string.IsNullOrEmpty(state))
                        {
                            initialState = Convert.FromBase64String(state);
                            backend.SetState(initialState);
                        }

                        if (message["params"] is JsonObject values)
                        {
                            foreach ((string key, JsonNode? v) in values)
                            {
                                if (v is not JsonValue n || !n.TryGetValue(out double d)) continue;
                                backend.SetParam(key, d);
                                applied[key] = d;
                            }
                        }

                        wire.Send(new JsonObject
                        {
                            ["type"] = "ready", ["latency"] = backend.Latency, ["tail"] = backend.Tail,
                            ["buses"] = new JsonArray([.. backend.Info.Buses.Select(b => (JsonNode)new JsonObject { ["name"] = b.Name, ["direction"] = b.Direction, ["channels"] = b.Channels })]),
                        });
                        break;
                    case "process":
                        DoProcess(message);
                        break;
                    case "param":
                        backend?.SetParam(Text(message, "id"), Num(message, "value", 0));
                        applied[Text(message, "id")] = Num(message, "value", 0);
                        break;
                    case "reset":
                        // a seek or a stop: what rings is cleared by starting the plugin again with the same setup, state and values. A plugin that has its window
                        // open keeps it (the window belongs to the instance); the host then hears the tail until it dies away. No answer: the host does not wait for one.
                        // the format's own reset (CLAP reset, VST2 suspend and resume) is tried first and keeps the window; the reopen is the fallback
                        if (backend is not null && backend.Reset())
                        {
                            // cleared in place
                        }
                        else if (backend is not null && !windowOpen)
                        {
                            backend.Dispose();
                            backend = Open(format, path, index, old);
                            backend.Setup(sampleRate, maxFrames, tempo);
                            if (initialState is not null) backend.SetState(initialState);
                            foreach ((string id, double value) in applied) backend.SetParam(id, value);
                        }

                        break;
                    case "state.set":
                        // the state a window made, for a plugin that started again: kept so that a reset loads it too
                        if (backend is not null && message["data"] is JsonValue setValue && setValue.TryGetValue(out string? setText) && !string.IsNullOrEmpty(setText))
                        {
                            initialState = Convert.FromBase64String(setText);
                            backend.SetState(initialState);
                        }

                        break;
                    case "state.get":
                        wire.Send(new JsonObject { ["type"] = "state", ["data"] = backend?.GetState() is { } bytes ? Convert.ToBase64String(bytes) : null });
                        break;
                    case "gui.open":
                        if (uiWork is { } openOn) openOn.Add(() => OpenWindow(message));
                        else OpenWindow(message);
                        break;
                    case "gui.close":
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
            // the editor thread ends first: it must not touch a plugin that is being closed
            uiWork?.CompleteAdding();
            uiThread?.Join(2000);
            backend?.Dispose();
        }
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
        while (!work.IsCompleted)
        {
            try
            {
                if (work.TryTake(out Action? job, 15)) job();
                if (!windowOpen) continue;
                if (dirty)
                {
                    dirty = false;
                    wire!.Send(new JsonObject { ["type"] = "stateDirty" });
                }

                Pump();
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
        windowOpen = backend.OpenWindow(
            Text(message, "title"),
            owner,
            Num(message, "embed", 0) != 0,
            (id, value, gesture) =>
            {
                wire!.Send(new JsonObject { ["type"] = "edited", ["id"] = id, ["value"] = value, ["gesture"] = gesture });
                if (uiWork is not null && gesture != "begin" && pendingEdits.Count < 4096) pendingEdits.Enqueue((id, value));   // no blocks come in a window process: capped
            },
            () =>
            {
                windowOpen = false;
                wire!.Send(new JsonObject { ["type"] = "gui.closed" });
            });
        if (!windowOpen) wire!.Send(new JsonObject { ["type"] = "gui.closed" });
        else TellSize();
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
                    backend.SetTransport(new Transport(
                        Num(e, "tempo", 120), (int)Num(e, "num", 4), (int)Num(e, "den", 4), (long)Num(e, "frame", 0), Num(e, "beats", 0), Num(e, "playing", 1) != 0));
                    continue;
                }

                // a kind this glue does not know is left out, so a newer host can send more than an older glue plays
                if (!Ev.Known(type)) continue;
                events.Add(new Ev((int)Num(e, "at", 0), type, (int)Num(e, "note", 0), (int)Num(e, "velocity", 100), Text(e, "id"), Num(e, "value", 0))
                {
                    Channel = (int)Math.Clamp(Num(e, "channel", 0), 0, 15),
                });
                if (type == "param") applied[Text(e, "id")] = Num(e, "value", 0);
            }
        }

        // what the person moved in the window since the last block goes into this one, as the host's own changes do
        while (pendingEdits.TryDequeue(out (string Id, double Value) edit))
        {
            events.Add(new Ev(0, "param", 0, 100, edit.Id, edit.Value));
            applied[edit.Id] = edit.Value;
        }

        events = [.. events.OrderBy(e => e.At)];   // stable: at one frame a note off the host sent first stays before a note on
        float[] output = new float[frames * 2];
        backend.Process(frames, events, input, key, output);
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

    // waits for the next frame; while a plugin window is open the thread also serves the window and its idle work
    private static (byte Kind, byte[] Payload)? Next()
    {
        while (true)
        {
            if (queue!.TryTake(out (byte, byte[])? frame, windowOpen ? 15 : 200)) return frame;
            if (windowOpen && uiWork is null)
            {
                if (dirty)
                {
                    dirty = false;
                    wire!.Send(new JsonObject { ["type"] = "stateDirty" });
                }

                Pump();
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

    private static void Pump()
    {
        if (!OperatingSystem.IsWindows()) return;
        while (Native.PeekMessage(out Native.Msg msg, 0, 0, 0, Native.PmRemove))
        {
            Native.TranslateMessage(ref msg);
            Native.DispatchMessage(ref msg);
        }
    }

    private static string Text(JsonObject o, string name) => o[name] is JsonValue v && v.TryGetValue(out string? s) ? s ?? string.Empty : string.Empty;

    // a number a host sent as an integer (a window handle) or as a fraction
    private static double Num(JsonObject o, string name, double fallback) =>
        o[name] is not JsonValue v ? fallback : v.TryGetValue(out double d) ? d : v.TryGetValue(out long l) ? l : v.TryGetValue(out int i) ? i : fallback;
}
