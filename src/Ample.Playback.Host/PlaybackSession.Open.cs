using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Modules;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Playback.Host.Files;
using Ample.Playback.Host.Protocol;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Playback.Host;

/// <summary>The Pulse input as a source of float frames.</summary>
internal sealed class PulseSource(PulseSession pulse, PhaseClock? phases = null) : IPcmSource
{
    private short[] shortsLeft = [], shortsRight = [];
    private bool pulled, heard;

    public int SampleRate => pulse.SampleRate;

    public long Length => pulse.TailEnd ?? pulse.Length;

    public long Position => pulse.Input.Position;

    public long Underruns => pulse.Input.Underruns;

    public bool Finished => pulse.Input.Finished;

    public string? Failure => pulse.Failure;

    public void Seek(long frame) => pulse.Input.Seek(frame);

    public int PullFloat(Span<float> left, Span<float> right)
    {
        if (!pulled)
        {
            pulled = true;
            phases?.Mark("first-pull");
        }

        int got = PullInput(left, right);
        if (!heard && got > 0)
        {
            heard = true;
            phases?.Mark("first-pcm");
        }

        return got;
    }

    public void Dispose() => pulse.Dispose();

    private int PullInput(Span<float> left, Span<float> right)
    {
        SegmentInput input = pulse.Input;
        int n = Math.Min(left.Length, right.Length);
        if (!pulse.EndSettled && pulse.SongEnd is { } end)
        {
            // where the tail of the master is cut is not known yet: a renderer that is faster than that must not take the quiet frames behind the cut
            n = (int)Math.Min(n, Math.Max(0, end - input.Position));
            if (n == 0) return 0;
        }

        if (input.HasFloat) return input.PullFloat(left[..n], right[..n]);
        if (shortsLeft.Length < n)
        {
            shortsLeft = new short[n];
            shortsRight = new short[n];
        }

        int got = input.Pull(shortsLeft.AsSpan(0, n), shortsRight.AsSpan(0, n));
        for (int i = 0; i < got; i++)
        {
            left[i] = PcmConvert.FromShort(shortsLeft[i]);
            right[i] = PcmConvert.FromShort(shortsRight[i]);
        }

        return got;
    }
}

public sealed partial class PlaybackSession
{
    /// <summary>Opens a song file for playing through the segment engine, with no build first.</summary>
    /// <param name="request">What to open.</param>
    /// <param name="log">Told what is approximated or left out; any thread.</param>
    /// <param name="token">Stops the open.</param>
    /// <returns>The session (paused).</returns>
    public static async Task<PlaybackSession> OpenAsync(PlaybackOpenRequest request, Action<string>? log, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Describe) return await SongFacts.DescribeAsync(request, token).ConfigureAwait(false);
        PhaseClock phases = new(log);   // one line per phase of the start, in the host log: where the seconds before the first sound go
        if (request.UsePreview) throw new PlaybackException(WireError.UnsupportedMode, "playing the embedded master preview is not implemented");
        if (request.Mode == PlaybackMode.Jam) PlaybackModes.Resolve(PlaybackMode.Jam, PulseMode.Exact);   // refuses before any file is touched
        PlaybackOpener.SweepStages(request.TempRoot);   // what a killed host left behind
        PreparedSong song = await PlaybackOpener.PrepareAsync(request.Path, request.TempRoot, token).ConfigureAwait(false);
        phases.Mark("prepared");
        try
        {
            PhysicalFileSystem fs = new();
            SystemClock clock = new();
            // the project id comes from the manifest and needs neither the spec nor the parse: it is read while the spec is loaded and the song is parsed
            (Guid id, (SpecData spec, AmpleDocument doc)) = await Overlap.BothAsync(
                async () =>
                {
                    using OpenProject project = await ProjectStore.OpenAsync(fs, clock, song.Root, readOnly: true, token).ConfigureAwait(false);
                    return project.Manifest.Id;
                },
                () =>
                {
                    SpecData loaded = SongFacts.Spec(request.SpecFolder);   // read once per host: a host plays many songs
                    using ModuleService modules = ModuleService.WithUserLibrary(song.ReadsFrom ?? song.Root, new SystemClock());   // read in place
                    modules.MigrationCheck = false;   // a player offers no fixes: the second parse that checks the migration fix is not made (0.4 s of Transcendence)
                    return (loaded, AmpleVersions.ForBuild(modules.ParseExpanded(song.Text, loaded)));
                }).ConfigureAwait(false);

            phases.Mark("parsed");
            (doc, IReadOnlyList<string> without) = HostTrackers.Playable(doc, song.Root, token);   // plugins of another computer do not stop the song
            IReadOnlyList<string> problems = Problems(doc);   // a song that can play still does; the player says what the editor and the build say
            foreach (string problem in problems) log?.Invoke(problem);
            PulseOptions fromSong = PulseOptions.Resolve(null, doc.Settings);
            // a song that names no Pulse mode would resolve to Jam (the Studio's live tree), which this host does not play: it plays exact then, and says so
            bool songSaysMode = doc.Settings is not null && doc.Settings.ContainsKey("pulse.mode");
            bool defaulted = request.Mode == PlaybackMode.FromSong && !songSaysMode;
            PulseMode mode = PlaybackModes.Resolve(request.Mode, defaulted ? PulseMode.Exact : fromSong.Mode);
            PulseOptions options = fromSong with { Mode = mode };
            // the checkpoints outlive the temporary stage: the host's cache folder, with keys that do not name the stage (a song cannot choose the folder)
            // the host's own folder (HostCache.Resolve: --cache or the user's local app data), never the song or the project; float takes are never kept
            options = options with { Keep = false };
            // a quarter of the cache keeps the takes of the blocks that play from their take (HostTakes), the rest the checkpoints
            long takesCap = request.CacheBytes / HostTakes.ShareOfCache;
            if (request.CacheFolder is { Length: > 0 } cache) options = options with { CheckpointFolder = cache, CheckpointBytes = request.CacheBytes - takesCap };
            // the takebank lives in the temporary stage and goes with it: it is written without waiting for the disk
            Takebank bank = Takebank.OpenScratch(fs, clock, song.Root);
            Takebank? kept = HostTakes.Open(request.CacheFolder, log);
            bool carried = Directory.Exists(Path.Combine(song.Root, ProjectLayout.AmpleFolder, PluginSounds.Folder));
            CancellationTokenSource closing = new();   // disposed when the song is let go
            Task keeping = Task.CompletedTask;
            song.Releasing = () =>
            {
                // the copy into the kept takes reads the stage: it stops before the stage goes (a cancelled copy ends at its next take)
                closing.Cancel();
                try
                {
                    keeping.Wait(TimeSpan.FromSeconds(10));
                }
                catch (AggregateException)
                {
                }

                closing.Dispose();
                bank.Release();   // its kept connections hold the database in the stage
            };
            BuildEngine engine = new(bank, spec, id, song.Root, null, kept) { ShowProjectPaths = true };
            PulseSession pulse;
            try
            {
                pulse = await PulseSession.OpenAsync(engine, bank, spec, doc, song.Root, options, log, token).ConfigureAwait(false);
            }
            catch (NotSupportedException e)
            {
                throw new PlaybackException(WireError.UnsupportedMode, e.Message);
            }
            catch (OperationCanceledException) when (kept is not null)
            {
                await KeepOfStoppedOpen(bank, kept, takesCap, carried, log).ConfigureAwait(false);
                throw;
            }
            catch (AmpleException e) when (problems.Count == 0)
            {
                throw new PlaybackException(WireError.OpenFailed, e.Message);
            }
            catch (Exception e) when (problems.Count > 0 && e is (InvalidOperationException or AmpleException))
            {
                // a song that cannot start says what is wrong with it, not only which part could not be made
                throw new PlaybackException(WireError.OpenFailed, string.Join("; ", [e.Message, .. problems]));
            }

            phases.Mark("session");   // the plan, the twins and what they load (packs, SoundFonts) are in here
            if (kept is not null) keeping = KeepAfterFirstSound(pulse, bank, kept, takesCap, carried, log, closing.Token);
            bool isFloat = pulse.Input.HasFloat;
            List<string> warnings = [.. song.Warnings, .. without, .. problems];
            if (defaulted) warnings.Add("the song sets no Pulse mode: exact is used");
            PlaybackInfo info = new(pulse.SampleRate, 2, pulse.Length, song.Title, PlaybackModes.ToPlayback(mode), isFloat, warnings)
            {
                Meta = SongFacts.Of(doc, song.Title).Meta,
            };
            // addendum C2: the exact sound is rendered from the start in the background into memory, so a seek into what is rendered is answered at once; a mode that
            // swaps an approximation for the exact sound later is not frozen this way
            IPcmSource played = new PulseSource(pulse, phases);
            if (mode == PulseMode.Exact && request.RenderAheadBytes > 0) played = new RenderAheadSource(played, request.RenderAheadBytes);
            return new PlaybackSession(played, info, song);
        }
        catch
        {
            song.Dispose();
            throw;
        }
    }

    // the open was stopped (the player gave up, or the person did): the takes that were finished stay, so the next try goes on where this one was instead of rendering
    // them again. It has a short limit of its own, because the player's connection waits for the end of the open; a failure is told
    private static async Task KeepOfStoppedOpen(Takebank stage, Takebank kept, long cap, bool carried, Action<string>? log)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(10));
        await CopyKept(stage, kept, cap, carried, log, limit.Token).ConfigureAwait(false);
    }

    /// <summary>The errors of a song in the words of the other hosts (a limit or a capability of the project, a mistake in the text), the first ones only.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>One line each.</returns>
    internal static IReadOnlyList<string> Problems(AmpleDocument doc) =>
        [.. doc.Diagnostics.Where(d => d.Severity == Severity.Error).Take(MaxProblems).Select(d => $"line {d.Line}: {d.Code} {d.Message}")];

    private const int MaxProblems = 8;

    // after the first sound (the copy reads and writes whole takes, and must not slow the start), the takes of the stage go to the kept takes; a failure is told
    private static Task KeepAfterFirstSound(
        PulseSession pulse, Takebank stage, Takebank kept, long cap, bool carried, Action<string>? log, CancellationToken token) =>
        Task.Run(
            async () =>
            {
                try
                {
                    await pulse.Input.FirstPrimed.WaitAsync(token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                await CopyKept(stage, kept, cap, carried, log, token).ConfigureAwait(false);
            },
            token);

    private static async Task CopyKept(Takebank stage, Takebank kept, long cap, bool carried, Action<string>? log, CancellationToken token)
    {
        try
        {
            (int copied, int dropped) = await HostTakes.KeepAsync(stage, kept, cap, carried, token).ConfigureAwait(false);
            log?.Invoke($"kept takes: {copied} copied, {dropped} dropped (cap {cap >> 20} MB)");
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or AmpleException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
        {
            log?.Invoke("kept takes: not copied: " + e.Message);
        }
    }
}
