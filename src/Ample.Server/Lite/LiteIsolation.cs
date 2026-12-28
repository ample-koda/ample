using System.Diagnostics;
using System.Text.Json;

namespace Ample.Server.Lite;

/// <summary>
/// Runs a Lite build in a process of its own (<c>Ample.Cli lite-worker</c>, see <see cref="LiteWorker"/>) so that a song that makes the build take too long, too much memory or that
/// brings the runtime down can only end its own process: the server keeps serving, the process is killed (with everything it started) when the time is over, when it grows past the
/// memory limit or when the page goes away, and its private folder is deleted afterwards whatever happened. The managed heap of the worker is capped with <c>DOTNET_GCHeapHardLimit</c>.
/// </summary>
/// <param name="workerPath">The worker program.</param>
/// <param name="ampleRoot">The AMPLE folder.</param>
/// <param name="tailLimit">How long a worker may go on after its answer; null for the default (a test makes it short).</param>
internal sealed class LiteIsolation(string workerPath, string ampleRoot, TimeSpan? tailLimit = null)
{
    /// <summary>The most workers that go on with the block cache after their answer at the same time (the one cap of every tail).</summary>
    internal const int MaxAfterAnswer = LiteBuildTail.MaxAfterAnswer;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Gets the work after the answers: a worker that answered goes on with the block cache, and its folder is deleted once it ended.</summary>
    internal LiteBuildTail Tail { get; } = new(limit: tailLimit ?? LiteBuildTail.DefaultLimit + TimeSpan.FromMinutes(1));

    /// <summary>The program to start as a worker: the one named by <c>AMPLE_LITE_WORKER</c>, else this very program when it is Ample.Cli, else the Ample.Cli next to it (run through
    /// <c>dotnet Ample.Cli.dll</c>), else null (no isolation possible).</summary>
    /// <returns>The path, or null.</returns>
    public static string? FindWorker()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_LITE_WORKER") is { Length: > 0 } configured && File.Exists(configured)) return configured;
        if (Environment.ProcessPath is { } current && IsWorker(current)) return current;
        string beside = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "Ample.Cli.exe" : "Ample.Cli");
        return File.Exists(beside) ? beside : null;
    }

    /// <summary>Whether a program is Ample.Cli. Its name is compared whole: on Linux the program has no extension, and the ".Cli" of its name is not one.</summary>
    /// <param name="program">The path of the program.</param>
    internal static bool IsWorker(string program) =>
        Path.GetFileName(program) is { } name
        && (name.Equals("Ample.Cli", StringComparison.OrdinalIgnoreCase) || name.Equals("Ample.Cli.exe", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Takes the secrets out of the environment the worker gets (it would inherit the whole environment of the server: the admin key of Remix, API keys). The worker runs what a visitor
    /// uploaded and starts ffmpeg on uploaded audio; whatever goes wrong in either, the secrets of the server are not in its environment.
    /// </summary>
    internal static void RemoveSecrets(IDictionary<string, string?> environment)
    {
        foreach (string name in environment.Keys.ToArray())
        {
            if (SecretWords.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase))) environment.Remove(name);
        }
    }

    private static readonly string[] SecretWords = ["KEY", "TOKEN", "SECRET", "PASSWORD", "PASSPHRASE", "CREDENTIAL"];

    /// <summary>
    /// The heap a worker may use: four fifths of the memory at which it is stopped. The runtime cleans up hard only near its own limit, so with the two at one
    /// number a build was stopped while it still held memory it could give back (2026-12-27: a song that fits in 2500 MB was stopped at 2500 MB).
    /// </summary>
    /// <param name="limits">The limits.</param>
    /// <returns>The bytes.</returns>
    internal static long HeapBytes(LiteLimits limits) => limits.MaxBuildMemoryMegabytes * 1024L * 1024 / 5 * 4;

    /// <summary>Builds in a worker process.</summary>
    /// <param name="libraryHome">The AMPLE library home (the private folders live in it).</param>
    /// <param name="entry">The song.</param>
    /// <param name="files">The files.</param>
    /// <param name="limits">The limits.</param>
    /// <param name="outputs">Where the audio is kept.</param>
    /// <param name="log">Told what the build does (text and how far, 0 to 1).</param>
    /// <param name="cancellationToken">Cancelled when the page goes away.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="LiteRejectedException">The project is refused, the worker needed too much memory or failed.</exception>
    /// <param name="options">The observation options of this build, or null.</param>
    /// <param name="cacheFolder">The folder of the shared block cache, or null.</param>
    public async Task<LiteBuildResult> BuildAsync(string libraryHome, string entry, IReadOnlyList<LiteFile> files, LiteLimits limits,
        LiteOutputs outputs, Action<string, double>? log, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? options = null,
        string? cacheFolder = null)
    {
        Stopwatch clock = Stopwatch.StartNew();
        string work = Path.Combine(LiteWorkspace.WorkRoot(libraryHome), "job-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        ProcessStartInfo info = new(workerPath)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string argument in new[] { "lite-worker", "--root", ampleRoot, "--work", work }) info.ArgumentList.Add(argument);
        info.Environment["DOTNET_GCHeapHardLimit"] = "0x" + HeapBytes(limits).ToString("x", System.Globalization.CultureInfo.InvariantCulture);
        info.Environment["DOTNET_gcServer"] = "0";
        info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        RemoveSecrets(info.Environment);
        // owned here until the worker answers, then by the tail (it waits for the worker to end and deletes its folder)
        Process process = new() { StartInfo = info };
        CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // the memory watch runs until the worker has ended, also after its answer (the build limit does not stop it)
        CancellationTokenSource watching = new();
        bool handedOver = false;
        limit.CancelAfter(TimeSpan.FromSeconds(limits.BuildSeconds + 25));
        bool memoryExceeded = false, asked = false;
        LiteBuildResult? result = null;
        LiteRejectedException? refused = null;
        try
        {
            try
            {
                process.Start();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                throw new LiteRejectedException("AMPL931", 500, "The build could not be started inside Remix.");
            }

            Task send = Task.Run(async () =>
            {
                try
                {
                    await LiteWorker.WriteRequestAsync(process.StandardInput.BaseStream, entry, files, limits, limit.Token, options, cacheFolder).ConfigureAwait(false);
                    asked = true;
                }
                catch (IOException)
                {
                    // the worker ended before it read everything: its own answer says why
                }
            }, limit.Token);
            Task<string> errors = process.StandardError.ReadToEndAsync(limit.Token);
            Task watch = Task.Run(async () =>
            {
                long cap = limits.MaxBuildMemoryMegabytes * 1024L * 1024;
                try
                {
                    while (!process.HasExited && !watching.IsCancellationRequested)
                    {
                        process.Refresh();
                        if (process.WorkingSet64 > cap) { memoryExceeded = true; Kill(process); return; }
                        await Task.Delay(400, watching.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or OperationCanceledException or ObjectDisposedException)
                {
                    // the worker has ended and was cleaned up
                }
            }, CancellationToken.None);
            while (await process.StandardOutput.ReadLineAsync(limit.Token).ConfigureAwait(false) is { } line)
            {
                using JsonDocument document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                switch (root.GetProperty("t").GetString())
                {
                    case "log":
                        log?.Invoke(root.GetProperty("text").GetString() ?? string.Empty, root.TryGetProperty("fraction", out JsonElement fraction) ? fraction.GetDouble() : -1);
                        break;
                    case "result":
                        result = root.GetProperty("result").Deserialize<LiteBuildResult>(Json);
                        break;
                    case "tail":
                        break;
                    case "error":
                        refused = new LiteRejectedException(root.GetProperty("code").GetString() ?? "AMPL931", root.GetProperty("status").GetInt32(), root.GetProperty("message").GetString() ?? "The build was refused.");
                        break;
                }

                // the answer is there: the worker goes on with the block cache, the page does not wait for it
                if (result is not null) break;
            }

            _ = watch;
            if (result is null)
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                await Task.WhenAny(send, Task.Delay(2000, CancellationToken.None)).ConfigureAwait(false);
                if (memoryExceeded)
                {
                    throw new LiteRejectedException("AMPL939", 413,
                        $"The build needed more than {limits.MaxBuildMemoryMegabytes} MB of memory and was stopped. Make the song smaller.");
                }

                if (refused is not null) throw refused;
                string reference = Guid.NewGuid().ToString("N")[..8];
                await Console.Error.WriteLineAsync($"[AMPLE] lite worker {reference} gave no result (exit {(process.HasExited ? process.ExitCode : -1)}): {(await errors.WaitAsync(TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false)).Trim()}").ConfigureAwait(false);
                throw new LiteRejectedException("AMPL931", 500, $"The build failed inside Remix (reference {reference}).");
            }

            string? id = null;
            string wavFile = Path.Combine(work, "out.wav");
            if (result.Ok && File.Exists(wavFile)) id = outputs.Put(await File.ReadAllBytesAsync(wavFile, cancellationToken).ConfigureAwait(false), limits);
            handedOver = HandOver(process, work, limit, watching);
            // the time of the build is the time until this answer, as the page sees it (the worker's own clock misses its start and the copy of the master)
            return result with { OutputId = id, Seconds = Math.Round(clock.Elapsed.TotalSeconds, 2) };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && asked && !memoryExceeded)
        {
            // the page cancelled: the worker is told to stop (the end of its input) and keeps the blocks that are done, as after an answer
            process.StandardInput.Close();
            handedOver = HandOver(process, work, limit, watching);
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process);
            return new LiteBuildResult(false, [new LiteDiagnostic("AMPL923", "error", 0, 0, $"The build took longer than {limits.BuildSeconds} seconds and was stopped.")], null, limits.BuildSeconds, 0, 0);
        }
        finally
        {
            if (!handedOver) End(process, work, limit, watching);
        }
    }

    /// <summary>
    /// Lets a worker that answered go on with the block cache: the tail reads its lines into the server log, waits for it to end and then kills it (also at the time
    /// limit of the tail) and deletes its folder. At most <see cref="MaxAfterAnswer"/> workers go on at once; past that it returns false and the caller ends the worker now.
    /// </summary>
    internal bool HandOver(Process process, string work, CancellationTokenSource limit, CancellationTokenSource watching)
    {
        return Tail.TryRun(stop => WorkerEnds(process, stop), () => End(process, work, limit, watching));
    }

    // after the answer: the lines of the worker's own tail go to the server log, then the worker ends by itself (the tail's time limit stops it)
    private static async Task<string> WorkerEnds(Process process, CancellationToken stop)
    {
        while (await process.StandardOutput.ReadLineAsync(stop).ConfigureAwait(false) is { } line)
        {
            if (TailLine(line) is { } text) Console.WriteLine("[AMPLE] remix worker: " + text);
        }

        await process.WaitForExitAsync(stop).ConfigureAwait(false);
        return "Worker ended after its answer.";
    }

    // the text of a "tail" line of the worker (cut short), or null for any other line
    internal static string? TailLine(string line)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(line);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("t", out JsonElement t) || t.ValueKind != JsonValueKind.String || t.GetString() != "tail") return null;
            string text = root.TryGetProperty("text", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
            // one line of the server log: no line breaks or other control characters from the worker's process
            text = new string([.. text.Take(300).Select(c => char.IsControl(c) ? ' ' : c)]);
            return text;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void End(Process process, string work, CancellationTokenSource limit, CancellationTokenSource watching)
    {
        Kill(process);
        watching.Cancel();
        Cleanup(work);
        process.Dispose();
        limit.Dispose();
        watching.Dispose();
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // it ended by itself in the meantime
        }
    }

    private static void Cleanup(string work)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Directory.Delete(work, true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(200);
            }
        }
    }
}
