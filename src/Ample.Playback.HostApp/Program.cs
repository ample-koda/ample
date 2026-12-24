using System.IO.Pipes;
using System.Text.RegularExpressions;
using Ample.Playback.Host;
using Ample.Playback.Host.Protocol;

namespace Ample.Playback.HostApp;

/// <summary>
/// Entry point. <c>ample-vlc-host --serve ample-vlc-&lt;32 hex&gt; --client-pid &lt;n&gt; [--spec folder] [--temp folder] [--cache folder] [--cache-bytes n]</c>:
/// one host for every song of the player process (the plugin of AMPLE 0.3 and later). <c>--pipe ample-vlc-&lt;32 hex&gt;</c> instead connects to a pipe the
/// player made (one host per song, the first plugins). Audio goes only over the pipes; text goes to stderr.
/// </summary>
internal static partial class Program
{
    private const int ConnectSeconds = 10;

    [GeneratedRegex(@"\Aample-vlc-[0-9a-f]{32}\z")]
    private static partial Regex PipeNamePattern();

    // Program.Plugins.cs; a build without plugins has none
    static partial void InstallPlugins(string[] args);

    private static async Task<int> Main(string[] args)
    {
        // a program the host starts by name (ffmpeg) is never taken from the folder the player was started in (Fable review, finding 1)
        Environment.CurrentDirectory = AppContext.BaseDirectory;
        string? pipe = null, serve = null, spec = null, temp = null, cache = null;
        int clientPid = 0;
        long? cacheBytes = null;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--pipe" when i + 1 < args.Length:
                    pipe = args[++i];
                    break;
                case "--serve" when i + 1 < args.Length:
                    serve = args[++i];
                    break;
                case "--client-pid" when i + 1 < args.Length:
                    if (!int.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out clientPid) || clientPid <= 0)
                    {
                        Console.Error.WriteLine("--client-pid is a process id");
                        return 2;
                    }

                    break;
                case "--spec" when i + 1 < args.Length:
                    spec = args[++i];
                    break;
                case "--temp" when i + 1 < args.Length:
                    temp = args[++i];
                    break;
                case "--cache" when i + 1 < args.Length:
                    cache = args[++i];
                    break;
                case "--cache-bytes" when i + 1 < args.Length:
                    if (!long.TryParse(args[++i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long parsed))
                    {
                        Console.Error.WriteLine("--cache-bytes is a number of bytes");
                        return 2;
                    }

                    cacheBytes = parsed;
                    break;
                default:
                    Console.Error.WriteLine(
                        "usage: ample-vlc-host (--serve <name> --client-pid <n> | --pipe <name>) [--spec <folder>] [--temp <folder>] [--cache <folder>] [--cache-bytes <n>]");
                    return 2;
            }
        }

        string? name = serve ?? pipe;
        if (name is null || (serve is not null && pipe is not null) || !PipeNamePattern().IsMatch(name))
        {
            Console.Error.WriteLine("give --serve or --pipe with a name like ample-vlc-<32 lowercase hex digits>");
            return 2;
        }

        if (serve is not null && clientPid == 0)
        {
            Console.Error.WriteLine("--serve needs --client-pid");
            return 2;
        }

        InstallPlugins(args);
        spec ??= SpecFolder(AppContext.BaseDirectory);
        using CancellationTokenSource stop = new();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };
        Action<string> log = line => Console.Error.WriteLine(line);
        VlcPluginSettings first = VlcPluginSettings.Load();
        (string? cacheFolder, long cap) = HostCache.Resolve(cache, cacheBytes ?? first.CacheBytes, log);
        OpenSession open = (request, sessionLog, token) =>
            PlaybackSession.OpenAsync(request with { SpecFolder = spec, TempRoot = temp, CacheFolder = cacheFolder, CacheBytes = cap }, sessionLog, token);
        try
        {
            if (serve is not null)
            {
                if (!OperatingSystem.IsWindows())
                {
                    Console.Error.WriteLine("--serve needs Windows in this phase");
                    return 2;
                }

                using PipeListener listener = new(serve, clientPid, log);
                // the settings are read again for every song: a change on the Tune-up page counts from the next one
                HostServer server = new(
                    listener,
                    stream => new HostConnection(stream, open, log, VlcPluginSettings.Load()).RunAsync(stop.Token),
                    () => VlcPluginSettings.Load().KeepAlive,
                    log);
                await server.RunAsync(stop.Token).ConfigureAwait(false);
                return 0;
            }

            using NamedPipeClientStream client = new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(ConnectSeconds));
                await client.ConnectAsync(limit.Token).ConfigureAwait(false);
            }

            HostConnection connection = new(client, open, log, first);
            await connection.RunAsync(stop.Token).ConfigureAwait(false);
            return 0;
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("could not reach the player in time");
            return 1;
        }
        catch (IOException e)
        {
            // FIRST_PIPE_INSTANCE: someone else made a pipe of this name first
            Console.Error.WriteLine("the pipe could not be made: " + e.Message);
            return 1;
        }
    }

    /// <summary>
    /// The AMPLE folder with spec/ and docs/: next to the host (a copy in VLC's folder, a build), else two folders up (the installed layout
    /// &lt;AMPLE&gt;\vlc-plugin\ample, where the install folder holds them). Null when neither has them: the open then says what is missing.
    /// </summary>
    /// <param name="hostFolder">The host's own folder.</param>
    /// <returns>The folder, or null.</returns>
    internal static string? SpecFolder(string hostFolder)
    {
        string here = Path.GetFullPath(hostFolder);
        foreach (string candidate in new[] { here, Path.GetFullPath(Path.Combine(here, "..", "..")) })
        {
            if (Directory.Exists(Path.Combine(candidate, "spec")) && Directory.Exists(Path.Combine(candidate, "docs"))) return candidate;
        }

        return null;
    }
}
