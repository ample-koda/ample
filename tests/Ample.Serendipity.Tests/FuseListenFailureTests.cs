using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A live tree that nobody awaits and that cannot be made says why (E4, issue 2527): Fuse play, a seek, a remake after an edit and a block heard on its
/// own go through <see cref="FuseChainHost.Launch"/>, as the Pulse start does since 2026-12-13. Before, a take that could not be opened or an instrument
/// that could not be loaded left the other playback stopped, nothing playing and nothing said.
/// </summary>
public sealed class FuseListenFailureTests : IAsyncLifetime
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-fuse-fails-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());

    public Task DisposeAsync()
    {
        session?.Dispose();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a file still open: the temp folder is left
        }

        return Task.CompletedTask;
    }

    [Fact]
    public void Fuse_play_whose_tree_cannot_be_made_says_why_and_plays_nothing()
    {
        StudioSession open = session!;
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            FuseChainHost host = new(() => new Broken(open), () => { });
            List<string> said = [];
            List<(string Level, string Text)> logged = [];
            host.StatusChanged += said.Add;
            host.Logged += (level, text, _) => logged.Add((level, text));
            SongDocument song = new(open, open.FirstSong, File.ReadAllText(open.FirstSong));

            Assert.True(host.PlaySong(song));
            PumpUntil(() => said.Any(l => l.Contains(Broken.Reason, StringComparison.Ordinal)));

            Assert.Contains("Fuse cannot play: " + Broken.Reason, said);
            Assert.Contains(("error", "Fuse cannot play: " + Broken.Reason), logged);
            Assert.False(host.Playing);
        });
    }

    [Fact]
    public void A_launch_that_fails_lets_go_of_the_pause_and_the_place_it_held()
    {
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            FuseChainHost host = new(() => null, () => { });
            List<string> said = [];
            host.StatusChanged += said.Add;
            FieldInfo paused = typeof(FuseChainHost).GetField("pausedWhileMade", BindingFlags.Instance | BindingFlags.NonPublic)!;
            FieldInfo place = typeof(FuseChainHost).GetField("seekTarget", BindingFlags.Instance | BindingFlags.NonPublic)!;
            paused.SetValue(host, true);   // a seek while paused: the tree is made at the place and waits there
            place.SetValue(host, 6.0);

            host.Launch(() => Task.FromException(new IOException(Broken.Reason)), "The seek cannot make the live chain: ");
            PumpUntil(() => said.Count > 0);

            Assert.Equal(["The seek cannot make the live chain: " + Broken.Reason], said);
            Assert.Null(paused.GetValue(host));
            Assert.Null(place.GetValue(host));
            Assert.False(host.TogglePause());   // nothing waits for a pause any more
        });
    }

    [Fact]
    public void Every_live_tree_that_nobody_awaits_is_started_through_Launch()
    {
        // a guard for the pattern itself: a bare `_ = ListenAsync(` or `_ = FuseChainHost.ListenTo(` in the Studio is the 2026-12-13 incident again
        string source = Path.Combine(RepoRoot(), "src", "Ample.Serendipity");
        Regex call = new(@"\bListen(?:Async|To)\(", RegexOptions.None, TimeSpan.FromSeconds(2));
        List<string> bare = [];
        foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).StartsWith("FuseChainHost", StringComparison.Ordinal)
                     || Path.GetFileName(f).StartsWith("MainWindow", StringComparison.Ordinal) || Path.GetFileName(f).StartsWith("PropertiesPanel", StringComparison.Ordinal)))
        {
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (!call.IsMatch(line) || line.StartsWith("///", StringComparison.Ordinal) || line.StartsWith("//", StringComparison.Ordinal)) continue;
                bool declared = Regex.IsMatch(line, @"^(public|private|internal)\b", RegexOptions.None, TimeSpan.FromSeconds(2));
                bool handled = line.Contains("await ", StringComparison.Ordinal) || line.Contains("Launch(", StringComparison.Ordinal) || line.StartsWith("return ", StringComparison.Ordinal)
                    || (i > 0 && lines[i - 1].Contains("fire-and-forget-ok:", StringComparison.Ordinal));
                bool discarded = Regex.IsMatch(line, @"\b_\s*=\s*[^;]*\bListen(?:Async|To)\(", RegexOptions.None, TimeSpan.FromSeconds(2));
                if (discarded && !handled) bare.Add($"{Path.GetFileName(file)}:{i + 1}: {line}");
                else if (!declared && !handled && !line.Contains("ListenTo(", StringComparison.Ordinal) && line.Contains("ListenAsync(", StringComparison.Ordinal))
                {
                    bare.Add($"{Path.GetFileName(file)}:{i + 1}: {line}");
                }
            }
        }

        Assert.True(bare.Count == 0, "a live tree started without Launch (its failure would be silent):\n" + string.Join("\n", bare));
    }

    // pumps the WPF thread until done (a failure that never comes fails here, it is not waited for in silence)
    private static void PumpUntil(Func<bool> done)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!done())
        {
            if (waited.Elapsed > Limit) throw new TimeoutException($"not done after {Limit.TotalSeconds:0} s");
            DispatcherFrame frame = new();
            DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    private static string RepoRoot() => global::Ample.Testing.RepoRoot.Folder;

    // the project of the Studio, but the tree of a song cannot be made (as a take that cannot be opened)
    private sealed class Broken(IFuseProject inner) : IFuseProject
    {
        public const string Reason = "probe: the take cannot be opened";

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public AmpleDocument ParseForPlay(string text) => throw new IOException(Reason);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            throw new IOException(Reason);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            throw new IOException(Reason);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new IOException(Reason);
    }
}
