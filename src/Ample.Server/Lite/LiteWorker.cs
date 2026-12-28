using System.Text;
using System.Text.Json;
using Ample.Language;

namespace Ample.Server.Lite;

/// <summary>
/// The other side of an isolated Lite build: a program of its own (<c>Ample.Cli lite-worker</c>) that reads one request from its input (the entry, the limits and the files of the page),
/// builds it in a folder of its own with <see cref="LiteBuilder"/>, writes what it does as one JSON line at a time to its output and the WAV to <c>out.wav</c> in that folder. It holds no
/// session, no project and no connection; the server that started it can kill it at any moment (time, memory, the page going away) without any other part of the server being touched.
/// </summary>
public static class LiteWorker
{
    /// <summary>The first number of a request (the letters LITE), so a wrong program on the other end is noticed at once.</summary>
    public const int Magic = 0x4C495445;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Writes a request (what <see cref="RunAsync"/> reads).</summary>
    /// <param name="output">Where the worker reads from.</param>
    /// <param name="entry">The song to build.</param>
    /// <param name="files">The files of the project.</param>
    /// <param name="limits">The limits that hold for this build.</param>
    /// <param name="cancellationToken">Cancelled when the build is given up.</param>
    /// <returns>A task that ends when everything is written.</returns>
    /// <param name="options">The observation options of this build, or null.</param>
    /// <param name="cacheFolder">The folder of the shared block cache, or null.</param>
    public static async Task WriteRequestAsync(Stream output, string entry, IReadOnlyList<LiteFile> files, LiteLimits limits,
        CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? options = null, string? cacheFolder = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(files);
        using MemoryStream buffer = new();
        using (BinaryWriter w = new(buffer, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(Magic);
            w.Write(entry);
            w.Write(JsonSerializer.Serialize(limits, Json));
            w.Write(JsonSerializer.Serialize(options ?? new Dictionary<string, string>(), Json));   // the observation options of this build
            w.Write(cacheFolder ?? string.Empty);   // the shared build cache folder of the server, or empty
            w.Write(files.Count);
            foreach (LiteFile file in files)
            {
                w.Write(file.Path);
                w.Write(file.Data.Length);
                w.Write(file.Data);
            }
        }

        buffer.Position = 0;
        await buffer.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        await output.FlushAsync(cancellationToken).ConfigureAwait(false);   // it stays open: its end tells the worker to stop (stopAtEnd)
    }

    /// <summary>Reads one request, builds it and reports.</summary>
    /// <param name="input">The request.</param>
    /// <param name="output">Where the JSON lines go (<c>log</c>, then <c>result</c> or <c>error</c>).</param>
    /// <param name="ampleRoot">The AMPLE folder (spec and so on).</param>
    /// <param name="work">The private folder of this build; <c>out.wav</c> is written into it.</param>
    /// <param name="cancellationToken">Cancelled when the worker has to stop.</param>
    /// <returns>0 when it ran to the end (also when the song was refused), 2 for a request that is not one.</returns>
    /// <param name="stopAtEnd">
    /// Whether the end of <paramref name="input"/> after the request stops the build (the server closes it when the page cancels, and it ends with the server): the
    /// blocks that are done still go to the block cache, so the next build of the song goes on from there.
    /// </param>
    public static async Task<int> RunAsync(Stream input, Stream output, string ampleRoot, string work, CancellationToken cancellationToken, bool stopAtEnd = false)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(output);
        using BinaryReader reader = new(input, Encoding.UTF8, leaveOpen: true);
        if (reader.ReadInt32() != Magic) return 2;
        string entry = reader.ReadString();
        LiteLimits limits = JsonSerializer.Deserialize<LiteLimits>(reader.ReadString(), Json) ?? LiteLimits.Default;
        Ample.Engine.Engine.BuildEngine.KeepAtMost(limits.MaxBuildMemoryMegabytes * 1024L * 1024 / 8);
        Dictionary<string, string> options = JsonSerializer.Deserialize<Dictionary<string, string>>(reader.ReadString(), Json) ?? [];
        string cacheFolder = reader.ReadString();
        if (cacheFolder.Length > 0 && !LiteBuildCache.IsCacheFolder(cacheFolder)) return 2;
        int count = reader.ReadInt32();
        if (count < 0 || count > limits.FilesAccepted + 8) return 2;
        List<LiteFile> files = new(count);
        long total = 0;
        for (int i = 0; i < count; i++)
        {
            string path = reader.ReadString();
            int length = reader.ReadInt32();
            total += length;
            if (length < 0 || total > limits.BytesAccepted + (1024 * 1024)) return 2;
            files.Add(new LiteFile(path, reader.ReadBytes(length)));
        }

        using CancellationTokenSource stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (stopAtEnd) _ = StopAtEndAsync(input, stopping);
        StreamWriter lines = new(output, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        object gate = new();
        void Send(object message)
        {
            lock (gate) lines.WriteLine(JsonSerializer.Serialize(message, Json));
        }

        SpecData spec = Ample.Docs.SpecRoot.At(ampleRoot).LoadSpecData();
        // the work after the answer (the block cache, the workspace) is told as "tail" lines: the server writes them to its own log, not to the page
        LiteBuildTail tail = new(line => Send(new { t = "tail", text = line }));
        try
        {
            await AnswerAsync(spec, work, entry, files, limits, options, cacheFolder, tail, Send, stopping.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // the page went away or cancelled: there is no one to answer; the blocks that are done are kept below
        }
        catch (LiteRejectedException rejected)
        {
            Send(new { t = "error", code = rejected.Code, status = rejected.Status, message = rejected.Message });
        }
        finally
        {
            // the page has its answer: the memory of the build (in AnswerAsync, which has ended) goes back before the copy into the cache, which may run a while
            // next to the next build
            files.Clear();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            await tail.WhenIdleAsync().ConfigureAwait(false);
        }

        return 0;
    }

    private static async Task StopAtEndAsync(Stream input, CancellationTokenSource stopping)
    {
        try
        {
            byte[] more = new byte[1];
            while (await input.ReadAsync(more).ConfigureAwait(false) > 0)
            {
                // nothing more is said on this stream: only its end counts
            }

            await stopping.CancelAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // the worker has ended in the meantime
        }
    }

    // builds, writes out.wav and sends the result; everything it holds (the master, the files) is gone when it returns
    private static async Task AnswerAsync(SpecData spec, string work, string entry, List<LiteFile> files, LiteLimits limits, Dictionary<string, string> options,
        string cacheFolder, LiteBuildTail tail, Action<object> send, CancellationToken cancellationToken)
    {
        LiteOutputs kept = new();
        LiteBuildResult result = await LiteBuilder.BuildAsync(spec, work, entry, files, limits, kept, cancellationToken, (text,
            fraction) => send(new { t = "log", text, fraction }), options, cacheFolder.Length > 0 ? cacheFolder : null, tail).ConfigureAwait(false);
        if (result.OutputId is not null && kept.Get(result.OutputId) is { } wav) await File.WriteAllBytesAsync(Path.Combine(work, "out.wav"), wav, cancellationToken).ConfigureAwait(false);
        send(new { t = "result", result });
    }
}
