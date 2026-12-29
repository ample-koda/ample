using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The cold start of Pulse: the song is parsed for play once (not once for the notes pass and again for the tree), and while the one pass runs no take
/// build is queued for a block that waits for it.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class PulseStartParseTests : IAsyncLifetime
{
    private const string Song = """
        composition "start" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        master final {
          from lead.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pulsestart-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        songPath = session.FirstSong;
        await File.WriteAllTextAsync(songPath, Song);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [AudioDeviceFact]
    public void Play_parses_the_song_for_play_once_and_queues_no_take_while_the_pass_runs()
    {
        Counting project = new(session!);
        int parses = 0, jobs = -1;
        string said = string.Empty;
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            FuseChainHost? before = FuseChainHost.Shared;
            StudioAudioOutput.Shared.SilentDevice = true;
            FuseChainHost host = new(() => project, () => { });
            List<string> lines = [];
            host.Logged += (_, line, _) => lines.Add(line);
            host.StatusChanged += line => lines.Add(line);
            FuseChainHost.Shared = host;
            try
            {
                Assert.True(host.PlayPulse(new SongDocument(session!, songPath, Song)));
                DateTime end = DateTime.UtcNow.AddSeconds(60);
                while (!host.Playing && DateTime.UtcNow < end) Pump();
                Assert.True(host.Playing, string.Join(" | ", lines));
                for (int i = 0; i < 20; i++) Pump();   // the branches that wait are made again; nothing is queued for them while the pass is held
                parses = project.ParseForPlay;
                PulseProject? pulse = typeof(FuseChainHost).GetField("pulseProject", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host) as PulseProject;
                jobs = pulse!.JobsQueued;
                said = pulse.BuildBlockAsync(songPath, Song, "lead").GetAwaiter().GetResult().Message;   // the pass still runs: it returns at once
                project.OpenPass();
            }
            finally
            {
                host.Stop();
                FuseChainHost.Shared = before;
                StudioAudioOutput.Shared.SilentDevice = false;
            }
        });
        Assert.Equal(1, parses);
        Assert.Equal(0, jobs);
        Assert.Contains("waits for the pass", said, StringComparison.Ordinal);
    }

    private static void Pump()
    {
        DispatcherFrame frame = new();
        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // the session with the calls counted, and a pass that ends only when the test lets it
    private sealed class Counting(IFuseProject inner) : IFuseProject
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int parses;

        public int ParseForPlay => Volatile.Read(ref parses);

        public void OpenPass() => open.TrySetResult();

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public Ample.Audio.Streaming.TwinMeasures? Measures => inner.Measures;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        AmpleDocument IFuseProject.ParseForPlay(string text)
        {
            Interlocked.Increment(ref parses);
            return inner.ParseForPlay(text);
        }

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public async Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default)
        {
            await open.Task;
            return await inner.PulsePassAsync(songPath, text, notes, ready, cancellationToken);
        }
    }
}
