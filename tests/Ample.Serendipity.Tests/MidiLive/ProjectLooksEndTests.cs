using System.IO;
using System.Text.RegularExpressions;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// A tree looks in the takes of the project while it is made. That look ends with the project, and neither the song nor the keys end the other's. The look of these
/// tests waits at a gate, so nothing depends on how fast it is.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed partial class ProjectLooksEndTests : IAsyncLifetime
{
    private const string Song = """
        composition "looks" { ample 4  tempo 120  master-seed 7 }

        drum-voice sticks at 1 for 2 {
          voice snare { preset 909-snare }
          pattern snare:x...x...x...x...
        }

        mixer tops {
          from sticks.audio -> audio1
        }

        master out {
          tail on
          from tops.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-looks-end-" + Guid.NewGuid().ToString("N"));
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private Gate? project;
    private LiveInstruments? live;

    private string Root => Path.Combine(folder, "project");

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Root, global::Ample.Testing.RepoRoot.Folder);
        project = new Gate(session);
        output.LiveLatency = LiveLatencyChoices.Safe;
        output.AttachForTests(new AudioMix(44100, 2));
        live = NewKeys(output, session.Spec);
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.All });
    }

    // DisposeAsync lets go of it: made here, because the analyzer knows no IAsyncLifetime (CA1001)
    private static LiveInstruments NewKeys(StudioAudioOutput output, SpecData spec) => new(output, spec) { Playhead = () => 0 };

    public async Task DisposeAsync()
    {
        project!.Open.TrySetResult();
        await live!.Effects.WaitAsync(TimeSpan.FromSeconds(30));
        live.Dispose();
        output.Dispose();
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private Task<CancellationToken> Keys()
    {
        live!.ForSong(LiveTarget.Melody, session!.Parse(Song), session.Spec, session.ProjectRoot, "sticks", 0, project, session.FirstSong, Song);
        return project!.Asked(1);
    }

    [Fact]
    public async Task A_project_that_is_closed_during_a_look_of_the_keys_is_let_go()
    {
        List<string> said = [];
        Func<string, string, BuildRun?>? log = FuseChainHost.OpenLog;
        FuseChainHost.OpenLog = (block, kind) =>
        {
            lock (said) said.Add(kind + ": " + block);
            return null;
        };
        try
        {
            CancellationToken look = await Keys();
            live!.EndBuilds(project);
            session!.Dispose();
            session = null;
            await live.Effects.WaitAsync(TimeSpan.FromSeconds(30));   // the gate is shut: only its end lets it go
            Assert.True(look.IsCancellationRequested);
            Directory.Delete(folder, recursive: true);
            Assert.False(live.EffectsOf(LiveTarget.Melody).Failed);
            lock (said) Assert.Empty(said);
        }
        finally
        {
            FuseChainHost.OpenLog = log;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_ends_the_look_of_the_song_and_the_project_of_the_keys_that_of_the_keys(bool stop)
    {
        CancellationToken ofKeys = await Keys();
        AmpleDocument parsed = session!.ParseForPlay(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "out", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        List<Stream> opened = [];
        Task<FuseChainVoice?> song = FuseChainHost.SubVoiceAsync(project!, session.FirstSong, Song, parsed, plan, rate, 2, opened);
        CancellationToken ofSong = await project!.Asked(2);
        if (stop) FuseChainHost.CancelBuilds(project);
        else live!.EndBuilds(project);
        if (stop) Assert.Null(await song.WaitAsync(TimeSpan.FromSeconds(30)));   // ended, and nothing is thrown
        else await live!.Effects.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal((stop, !stop), (ofSong.IsCancellationRequested, ofKeys.IsCancellationRequested));
        project.Open.SetResult();
        if (!stop)
        {
            FuseChainVoice? made = await song.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.NotNull(made);
            made.RetireAll();
        }

        await live!.Effects.WaitAsync(TimeSpan.FromSeconds(30));
        foreach (Stream s in opened) await s.DisposeAsync();
    }

    // Stop between two looks: the rest of the tree took the token of the next Play, which nobody had cancelled, and was made to its end
    [Fact]
    public async Task A_tree_that_is_stopped_asks_nothing_with_the_token_of_the_next_Play()
    {
        project!.Open.SetResult();
        AmpleDocument parsed = session!.ParseForPlay(Song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "out", new FuseChainHost.Played(rate, 0), new FuseSettings())!.Plan;
        List<Stream> opened = [];
        FuseChainHost.BuildsOfThisTree(project);
        FuseChainHost.CancelBuilds(project);   // while the plan is made, before the first look
        Assert.Null(await FuseChainHost.SubVoiceAsync(project, session.FirstSong, Song, parsed, plan, rate, 2, opened).WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.Equal(0, project.Count);

        FuseChainHost.BuildsOfThisTree(project);   // the next Play
        FuseChainVoice? made = await FuseChainHost.SubVoiceAsync(project, session.FirstSong, Song, parsed, plan, rate, 2, opened).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.NotNull(made);
        Assert.True(project.Count > 0, "the tree asked nothing: this test proves nothing");
        made.RetireAll();
        foreach (Stream s in opened) await s.DisposeAsync();
    }

    // a build that a person asks for by name, not the making of a tree: one in each of these files
    private static readonly string[] WithoutEnd = ["AssistantTools.Build.cs", "SongDocument.Automation.cs"];

    [GeneratedRegex(@"\.(?:CachedBlockAsync|BuildBlockAsync|BuildBlockDataAsync)\(")]
    private static partial Regex Asks();

    [GeneratedRegex(@"\b(?:stop|token|cancel|cancellationToken|CancellationToken|\w+\.Token)\b")]
    private static partial Regex HasEnd();

    /// <summary>The lines that ask a project for a take or data and say nothing of its end.</summary>
    /// <param name="source">C# source.</param>
    /// <returns>The lines.</returns>
    internal static List<int> Endless(string source)
    {
        List<int> found = [];
        foreach (Match ask in Asks().Matches(source))
        {
            int start = source.LastIndexOf('\n', ask.Index) + 1;
            if (source[start..ask.Index].Contains("//", StringComparison.Ordinal)) continue;
            int i = ask.Index + ask.Length;
            for (int depth = 1; i < source.Length && depth > 0; i++) depth += source[i] == '(' ? 1 : source[i] == ')' ? -1 : 0;
            if (!HasEnd().IsMatch(source[ask.Index..i])) found.Add(source[..ask.Index].Count(c => c == '\n') + 1);
        }

        return found;
    }

    private static readonly string[] Folders = ["MidiLive", "Performance", "Playback", "Remote"];

    [Fact]
    public void Every_ask_of_a_project_says_what_ends_it()
    {
        Assert.Equal(2, Assert.Single(Endless("x = await p.BuildBlockAsync(a, F(b), stop);\ny = await p.CachedBlockAsync(a, F(b));\n// p.CachedBlockAsync(a)")));
        string source = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        string[] files =
        [
            .. Directory.EnumerateFiles(source, "*.cs"),
            // a folder that is not in every copy of the sources is looked at where it is
            .. Folders.Select(f => Path.Combine(source, f)).Where(Directory.Exists).SelectMany(f => Directory.EnumerateFiles(f, "*.cs")),
        ];
        string[] found = [.. files.SelectMany(f => Endless(File.ReadAllText(f)).Select(l => Path.GetFileName(f) + ":" + l)).Order(StringComparer.Ordinal)];
        Assert.True(found.Select(l => l.Split(':')[0]).SequenceEqual(WithoutEnd), "without an end: " + string.Join(", ", found));
    }

    // the project; a look in its takes waits until the test opens the gate, or until it is ended
    private sealed class Gate(StudioSession inner) : IFuseProject
    {
        private readonly TaskCompletionSource<CancellationToken>[] asked = [New(), New()];
        private int count;

        /// <summary>Gets how many looks were asked.</summary>
        public int Count => Volatile.Read(ref count);

        public TaskCompletionSource Open { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => ((IFuseProject)inner).StaleBlocks;

        private static TaskCompletionSource<CancellationToken> New() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>What ends the first or the second look; done when it waits at the gate.</summary>
        public Task<CancellationToken> Asked(int number) => asked[number - 1].Task.WaitAsync(TimeSpan.FromSeconds(30));

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public AmpleDocument ParseForPlay(string text) => inner.ParseForPlay(text);

        public async Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default)
        {
            int number = Interlocked.Increment(ref count);
            if (number <= asked.Length) asked[number - 1].SetResult(cancellationToken);
            await Open.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            return await inner.CachedBlockAsync(songPath, text, block, port, cancellationToken).ConfigureAwait(false);
        }

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            ((IFuseProject)inner).BuildBlockAsync(songPath, text, block, port, cancellationToken, run);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }
}
