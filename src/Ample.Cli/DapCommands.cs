using System.CommandLine;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Cli;

/// <summary>
/// The <c>ample dap</c> command: a Debug Adapter Protocol server on stdio (plan/visual-studio-integration.md, VS06). It debugs the
/// building of a song: helper code is evaluated statement by statement, so a breakpoint on a line of a helper, a step, the call stack
/// and the stack of an error make sense. Nothing runs during playback. Variables are not shown yet.
/// </summary>
internal static class DapCommands
{
    internal static Command Create()
    {
        Command dap = new("dap", "Runs a Debug Adapter Protocol server on stdin and stdout, for editors that debug the build of a song.");
        dap.SetAction(async (_, token) =>
        {
            using DapSession session = new(Console.OpenStandardInput(), Console.OpenStandardOutput());
            return await session.RunAsync(token);
        });
        return dap;
    }

    internal sealed class DapSession(Stream input, Stream output) : IDisposable
    {
        private readonly object writeLock = new();
        private readonly CancellationTokenSource stop = new();
        private int seq;
        private string program = string.Empty;
        private string project = string.Empty;
        private BuildDebugger? debugger;   // the one debugger of a build, shared with other hosts (stops, steps, frames)
        // the breakpoints whose condition cannot be read (they stop every time): path + line -> why; said in the debug console at their first stop
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> unreadable = new(Ample.Core.Abstractions.PathNames.Comparer);
        private Task? build;

        // made on the message loop at the first request that needs it; the build's thread only reads it after configurationDone
        private BuildDebugger Debugger => debugger ??= new BuildDebugger(ResolveFile, OnPaused);

        public void Dispose()
        {
            stop.Cancel();
            debugger?.Dispose();
            stop.Dispose();
        }

        public async Task<int> RunAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                JsonNode? message = await ReadAsync(token);
                if (message is null) return 0;
                Trace("<- " + message.ToJsonString());
                if (!Handle(message)) return 0;
            }

            return 0;
        }

        /// <summary>With AMPLE_DAP_LOG set to a file name, every message to and from the editor is appended there (to see what an editor really sends).</summary>
        private static void Trace(string line)
        {
            string? file = Environment.GetEnvironmentVariable("AMPLE_DAP_LOG");
            if (string.IsNullOrEmpty(file)) return;
            try { File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) + " " + line + Environment.NewLine); }
            catch (IOException) { }
        }

        private bool Handle(JsonNode request)
        {
            string command = (string?)request["command"] ?? string.Empty;
            JsonNode? args = request["arguments"];
            JsonObject body = [];
            bool success = true;
            string? error = null;
            switch (command)
            {
                case "initialize":
                    body["supportsConfigurationDoneRequest"] = true;
                    body["supportsConditionalBreakpoints"] = true;   // a condition is read by DebugCondition
                    Respond(request, true, body, null);
                    Event("initialized", null);
                    return true;
                case "launch":
                    program = Path.GetFullPath((string?)args?["program"] ?? string.Empty);
                    project = Path.GetFullPath((string?)args?["project"] ?? FindProject(program));
                    if ((bool?)args?["stopOnEntry"] ?? false) Debugger.StopOnEntry();
                    break;
                case "setBreakpoints":
                    SetBreakpoints(args, body);
                    break;
                case "configurationDone":
                    build = Task.Run(RunBuildAsync);
                    break;
                case "setExceptionBreakpoints":
                case "setFunctionBreakpoints":
                case "setDataBreakpoints":
                    body["breakpoints"] = new JsonArray();   // nothing to set: AMPLE stops on lines and steps; an error is reported with its stack at the end
                    break;
                case "threads":
                    body["threads"] = new JsonArray(new JsonObject { ["id"] = 1, ["name"] = "build" });
                    break;
                case "stackTrace":
                    body["stackFrames"] = Frames();
                    break;
                case "scopes":
                    body["scopes"] = new JsonArray(new JsonObject
                    {
                        ["name"] = "Locals",
                        ["variablesReference"] = ((int?)args?["frameId"] ?? 0) + 1,   // one scope per frame: reference = frame id + 1
                        ["expensive"] = false,
                    });
                    break;
                case "variables":
                    body["variables"] = Variables((int?)args?["variablesReference"] ?? 1);
                    break;
                case "continue":
                    body["allThreadsContinued"] = true;
                    Debugger.Resume(DebugResume.Continue);
                    break;
                case "next":
                    Debugger.Resume(DebugResume.StepOver);
                    break;
                case "stepIn":
                    Debugger.Resume(DebugResume.StepInto);
                    break;
                case "stepOut":
                    Debugger.Resume(DebugResume.StepOut);
                    break;
                case "disconnect":
                    Respond(request, true, body, null);
                    stop.Cancel();
                    debugger?.Abort();
                    return false;
                default:
                    success = false;
                    error = "Not supported: " + command;
                    break;
            }

            Respond(request, success, body, error);
            return true;
        }

        private static string FindProject(string song)
        {
            for (string? folder = Path.GetDirectoryName(song); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                if (Directory.Exists(Path.Combine(folder, ".ample"))) return folder;
            }

            return Path.GetDirectoryName(song) ?? ".";
        }

        private void SetBreakpoints(JsonNode? args, JsonObject body)
        {
            string path = Path.GetFullPath((string?)args?["source"]?["path"] ?? string.Empty);
            HashSet<int> lines = [];
            Dictionary<int, string> conditions = [];
            Dictionary<int, string> problems = [];
            JsonArray verified = [];
            foreach (JsonNode? bp in args?["breakpoints"]?.AsArray() ?? [])
            {
                int line = (int?)bp?["line"] ?? 0;
                string condition = (string?)bp?["condition"] ?? string.Empty;
                string? problem = condition.Length == 0 ? null : DebugCondition.Check(condition);
                lines.Add(line);
                if (condition.Length > 0) conditions[line] = condition;   // one that cannot be read stops, as in every host (DebugCondition)
                JsonObject answer = new() { ["verified"] = problem is null, ["line"] = line };
                if (problem is not null) answer["message"] = problem;   // a condition that cannot be read is said
                verified.Add(answer);
                if (problem is not null) problems[line] = problem;
            }

            foreach (string key in unreadable.Keys.Where(k => k.StartsWith(path + "\n", Ample.Core.Abstractions.PathNames.Comparison))) unreadable.TryRemove(key, out _);
            foreach ((int line, string problem) in problems) unreadable[UnreadableKey(path, line)] = problem;

            Debugger.SetBreakpoints(path, lines);
            Debugger.SetConditions(path, conditions);
            body["breakpoints"] = verified;
        }

        private async Task RunBuildAsync()
        {
            StringWriter text = new();
            int exit;
            try
            {
                NotePipeline.AmbientDebug.Value = Debugger.Hook;
                string wav = Path.Combine(Path.GetTempPath(), "ample-debug-" + Guid.NewGuid().ToString("N") + ".wav");
                exit = await BuildCommands.RunDirectAsync(text, program, project, wav, stop.Token);
                if (File.Exists(wav)) File.Delete(wav);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                text.WriteLine(ex.Message);
                exit = 1;
            }
            catch (OperationCanceledException)
            {
                exit = 1;
            }

            Event("output", new JsonObject { ["category"] = "console", ["output"] = text + "\n" });
            Event("exited", new JsonObject { ["exitCode"] = exit });
            Event("terminated", null);
        }

        /// <summary>Called on the build's thread when the shared debugger makes the build wait (a breakpoint, a step or the entry).</summary>
        private void OnPaused(DebugPause pause)
        {
            // a breakpoint whose condition cannot be read stops every time: its first stop says why in the debug console, next to the grey breakpoint
            if (pause.Reason == "breakpoint" && unreadable.TryRemove(UnreadableKey(pause.File, pause.Line), out string? why))
            {
                Event("output", new JsonObject
                {
                    ["category"] = "console",
                    ["output"] = $"The condition of the breakpoint at {Path.GetFileName(pause.File)}:{pause.Line} cannot be read, so it stops every time. {why}\n",
                });
            }

            Event("stopped", new JsonObject
            {
                ["reason"] = pause.Reason,
                ["threadId"] = 1,
                ["allThreadsStopped"] = true,
            });
        }

        private static string UnreadableKey(string path, int line) => path + "\n" + line.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private string ResolveFile(string origin)
        {
            if (origin == "song") return program;
            string relative = Path.Combine(project, origin.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(relative) ? Path.GetFullPath(relative) : origin;
        }

        // frame 0 is where the statement runs now (in the innermost helper); frame k is the call that leads into frame k-1,
        // made from the next helper out (or from a block's expression, called "block"); the frames come from the shared debugger
        private JsonArray Frames()
        {
            JsonArray frames = [];
            foreach (DebugFrame frame in debugger?.Current?.Frames ?? [])
            {
                frames.Add(new JsonObject
                {
                    ["id"] = frame.Id,
                    ["name"] = frame.Name,
                    ["source"] = new JsonObject { ["name"] = Path.GetFileName(frame.File), ["path"] = frame.File },
                    ["line"] = frame.Line,
                    ["column"] = frame.Column,
                });
            }

            return frames;
        }

        // one scope per frame: its reference is the frame id + 1
        private JsonArray Variables(int reference)
        {
            JsonArray variables = [];
            DebugFrame? frame = debugger?.Current?.Frames.FirstOrDefault(f => f.Id == reference - 1);
            foreach (NotePipeline.DebugVariable v in frame?.Variables ?? [])
            {
                variables.Add(new JsonObject { ["name"] = v.Name, ["value"] = v.Value, ["type"] = v.Type, ["variablesReference"] = 0 });
            }

            return variables;
        }

        private void Respond(JsonNode request, bool success, JsonObject body, string? error)
        {
            JsonObject message = new()
            {
                ["type"] = "response",
                ["request_seq"] = (int?)request["seq"] ?? 0,
                ["success"] = success,
                ["command"] = (string?)request["command"],
            };
            if (error is not null) message["message"] = error;
            else message["body"] = body;
            Write(message);
        }

        private void Event(string name, JsonObject? body)
        {
            JsonObject message = new() { ["type"] = "event", ["event"] = name };
            if (body is not null) message["body"] = body;
            Write(message);
        }

        private void Write(JsonObject message)
        {
            lock (writeLock)
            {
                message["seq"] = ++seq;
                Trace("-> " + message.ToJsonString());
                byte[] payload = Encoding.UTF8.GetBytes(message.ToJsonString());
                byte[] header = Encoding.ASCII.GetBytes("Content-Length: " + payload.Length + "\r\n\r\n");
                output.Write(header);
                output.Write(payload);
                output.Flush();
            }
        }

        private async Task<JsonNode?> ReadAsync(CancellationToken token)
        {
            int length = -1;
            while (true)
            {
                string? line = await ReadLineAsync(token);
                if (line is null) return null;
                if (line.Length == 0) break;
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = int.Parse(line[15..].Trim(), System.Globalization.CultureInfo.InvariantCulture);
            }

            if (length < 0) return null;
            byte[] buffer = new byte[length];
            int read = 0;
            while (read < length)
            {
                int n = await input.ReadAsync(buffer.AsMemory(read, length - read), token);
                if (n == 0) return null;
                read += n;
            }

            return JsonNode.Parse(buffer);
        }

        private async Task<string?> ReadLineAsync(CancellationToken token)
        {
            StringBuilder line = new();
            byte[] one = new byte[1];
            while (await input.ReadAsync(one, token) == 1)
            {
                if (one[0] == '\n') return line.ToString().TrimEnd('\r');
                line.Append((char)one[0]);
            }

            return line.Length == 0 ? null : line.ToString();
        }
    }
}
