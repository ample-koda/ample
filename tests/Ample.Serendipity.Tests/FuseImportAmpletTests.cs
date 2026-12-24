using System.IO;
using Ample.Docs;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>P8 (plan/amplet-render-block/pulse-live.md): in Pulse an import-amplet block plays the song it imports live, through that song's own plan.</summary>
public sealed class FuseImportAmpletTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static string Inner(int ample) => $$"""
        composition "inner" { ample {{ample}}  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 2 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120
        }

        synth lead {
          from melody.notes -> notes
        }

        pan spread {
          pan 40
          from lead.audio -> audio
        }

        volume level {
          gain -3
          from spread.audio -> audio
        }

        master out {
          from level.audio -> audio
        }
        """;

    private const string Outer = """
        composition "outer" { ample 3  tempo 120  master-seed 5 }

        import-amplet intro at 1 for 2 {
          file songs/inner
        }

        mixer mix {
          from intro.audio -> audio1
        }

        master top {
          from mix.audio -> audio
        }
        """;

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static FusePolicy Pulse(int innerAmple) => new(Pulse: true)
    {
        Imports = (BlockNode node, AmpleDocument importing, out string why) =>
        {
            why = string.Empty;
            string text = Inner(innerAmple);
            return new ImportedSong("songs/inner.amplet", text, Parse(text), "out", "audio", 1);
        },
    };

    [Fact]
    public void In_Pulse_the_imported_song_plays_through_its_own_plan()
    {
        FusePlan plan = FusePlan.For(Parse(Outer), Spec, "top", policy: Pulse(3))!;
        FusePlan branch = plan.Inputs!.Values.Single();
        Assert.Equal("intro", branch.Source);
        Assert.Equal(string.Empty, branch.Why);
        ImportedPlan imported = Assert.IsType<ImportedPlan>(branch.Imported);
        Assert.Equal("out", imported.Plan.Target);
        Assert.Equal("lead", imported.Plan.Source);   // the synth plays from its notes: nothing of the inner song is a take
        Assert.Equal(["spread", "level", "out"], imported.Plan.Live);
        Assert.NotNull(imported.Plan.NotesFrom);
    }

    [Fact]
    public void Without_a_resolver_the_take_plays()
    {
        FusePlan plan = FusePlan.For(Parse(Outer), Spec, "top", policy: new FusePolicy(Pulse: true))!;
        Assert.Null(plan.Inputs!.Values.Single().Imported);
    }

    [Fact]
    public void Another_ample_version_plays_the_take_and_says_why()
    {
        FusePlan branch = FusePlan.For(Parse(Outer), Spec, "top", policy: Pulse(2))!.Inputs!.Values.Single();
        Assert.Null(branch.Imported);
        Assert.Contains("imports an ample 2 song into an ample 3 song", branch.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Imports_deeper_than_the_build_allows_play_the_take()
    {
        FusePolicy deep = Pulse(3) with { Depth = FusePlan.MaxImportDepth };
        FusePlan branch = FusePlan.For(Parse(Outer), Spec, "top", policy: deep)!.Inputs!.Values.Single();
        Assert.Null(branch.Imported);
        Assert.Contains("deep", branch.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void A_baked_import_plays_its_take_even_with_a_resolver()
    {
        // P1 (review): the owner chose the take; a resolver must not make it live
        string baked = Outer.Replace("import-amplet intro at 1 for 2 {", "import-amplet intro at 1 for 2 bake {", StringComparison.Ordinal);
        FusePlan branch = FusePlan.For(Parse(baked), Spec, "top", policy: Pulse(3))!.Inputs!.Values.Single();
        Assert.Null(branch.Imported);
        Assert.Contains("is baked", branch.Why, StringComparison.Ordinal);
    }

    [Fact]
    public void Tempo_song_reads_the_tempo_of_the_song_that_imports_not_of_the_top_song()
    {
        // P1 (review): A (120 bpm) imports B (90 bpm), and B imports C with tempo song: C plays at B's 90, so it is live (C is 90 too); with A's 120 it
        // would not be
        string root = System.IO.Directory.CreateTempSubdirectory("ample-p8t-").FullName;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "songs"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "songs", "c.amplet"), Inner(3).Replace("tempo 120", "tempo 90", StringComparison.Ordinal));
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "songs", "b.amplet"), """
                composition "b" { ample 3  tempo 90  master-seed 3 }

                import-amplet cpart at 1 for 2 {
                  file songs/c
                  tempo song
                }

                master out {
                  from cpart.audio -> audio
                }
                """);
            FusePolicy policy = new(Pulse: true)
            {
                Imports = (BlockNode node, AmpleDocument importing, out string why) =>
                    ImportAmpletRecipes.ForPlay(root, Spec, node, importing.Project?.Tempo, Parse, out why, importing.Project?.Timeline),
            };
            string a = Outer.Replace("file songs/inner", "file songs/b", StringComparison.Ordinal);
            ImportedPlan b = FusePlan.For(Parse(a), Spec, "top", policy: policy)!.Inputs!.Values.Single().Imported!;
            Assert.Equal("cpart", b.Plan.Source);
            Assert.True(b.Plan.Imported is not null, b.Plan.Why);
        }
        finally
        {
            System.IO.Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Each_place_of_a_song_gets_its_own_child_pulse()
    {
        // #2654: two blocks of one song at other bars have other bar lines
        PulseProject parent = new(new NoProject());
        PulseProject first = parent.ChildFor("songs/inner.amplet", 0);
        Assert.Same(first, parent.ChildFor("songs/inner.amplet", 0));
        PulseProject later = parent.ChildFor("songs/inner.amplet", 88_200);
        Assert.NotSame(first, later);
        parent.Playhead = () => 100_000;
        Assert.Equal(100_000, first.Playhead());
        Assert.Equal(100_000 - 88_200, later.Playhead());
    }

    [Fact]
    public void The_bars_of_the_song_end_where_the_block_says()
    {
        string root = System.IO.Directory.CreateTempSubdirectory("ample-p8e-").FullName;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "songs"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "songs", "inner.amplet"), Inner(3));
            string part = Outer.Replace("file songs/inner", "file songs/inner\n  bars 2..3", StringComparison.Ordinal);
            ImportedSong song = ImportAmpletRecipes.ForPlay(root, Spec, Parse(part).Blocks.Single(b => b.Name == "intro"), 120, Parse, out string why)!;
            Assert.True(song is not null, why);
            Assert.Equal(2, song.FirstBar);
            Assert.Equal(3, song.EndBar);
        }
        finally
        {
            System.IO.Directory.Delete(root, true);
        }
    }

    [Fact]
    public void The_song_is_read_for_play_and_a_pair_plays_the_take()
    {
        string root = System.IO.Directory.CreateTempSubdirectory("ample-p8-").FullName;
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "songs"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "songs", "inner.amplet"), Inner(3));
            BlockNode intro = Parse(Outer).Blocks.Single(b => b.Name == "intro");
            ImportedSong song = ImportAmpletRecipes.ForPlay(root, Spec, intro, 120, Parse, out string why)!;
            Assert.Equal(string.Empty, why);
            Assert.Equal("out", song.Output);
            Assert.Equal(1, song.FirstBar);
            Assert.Equal(System.IO.Path.Combine(root, "songs", "inner.amplet"), song.Path, ignoreCase: OperatingSystem.IsWindows());

            string pair = Outer.Replace("file songs/inner", "file songs/inner\n  left out.audio\n  right out.audio", StringComparison.Ordinal);
            BlockNode paired = Parse(pair).Blocks.Single(b => b.Name == "intro");
            Assert.Null(ImportAmpletRecipes.ForPlay(root, Spec, paired, 120, Parse, out string pairWhy));
            Assert.Contains("pair", pairWhy, StringComparison.Ordinal);
        }
        finally
        {
            System.IO.Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("  file songs/inner")]   // the whole song, for the block's 2 bars
    [InlineData("  file songs/inner\n  bars 2..3")]   // P1 (review): one bar of the song, then silence for the rest of the block, as the build
    public async Task In_Pulse_the_imported_song_sounds_cold_as_the_build_and_nothing_of_it_is_built(string body)
    {
        string outer = Outer.Replace("  file songs/inner", body, StringComparison.Ordinal);
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ample-p8-" + Guid.NewGuid().ToString("N"));
        using StudioSession session = await StudioSession.OpenAsync(System.IO.Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
        PulseProject? pulse = null;
        List<Stream> opened = [];
        try
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(session.ProjectRoot, "songs"));
            System.IO.File.WriteAllText(System.IO.Path.Combine(session.ProjectRoot, "songs", "inner.amplet"), Inner(3));
            AmpleDocument parsed = session.ParseForPlay(outer);
            Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
            int rate = FuseChainHost.ChainRate(parsed);
            Counting counting = new(session);
            FuseChainHost.Played how = new(rate, 0, Pulse: true) { Imports = FuseChainHost.ImportsOf(counting) };
            FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "top", how, new FuseSettings())!.Plan;
            Assert.NotNull(plan.Inputs!.Values.Single().Imported);
            int songFrames = FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar;
            pulse = new(counting) { SilentRate = rate, SilentFrames = songFrames };
            FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, session.FirstSong, outer, parsed, plan, rate, 2, opened))!;

            // the cold Pulse voice itself, pulled before anything is built (the test thread may wait for a worker ring: it is no audio thread)
            bool was = FuseWorkers.BeginWait();
            int[] got;
            try
            {
                got = Pull(voice, songFrames);
            }
            finally
            {
                FuseWorkers.EndWait(was);
            }

            Assert.Contains(got, v => v != 0);   // the imported synth sounds at once, from its notes
            string[] built = [.. counting.Built];
            Assert.Empty(built);   // nothing at all: not the import-amplet's take, not its song's master, pan, volume or synth
            Assert.Equal(0, pulse.Late);   // no branch waits for a late take

            // the build afterwards: the same samples over the song
            (short[][] expected, int takeRate) = await TakeOf(session, outer, "top");
            Assert.Equal(rate, takeRate);
            int diff = -1;
            for (int i = 0; i < songFrames && diff < 0; i++)
            {
                short l = i < expected[0].Length ? expected[0][i] : (short)0, r = i < expected[^1].Length ? expected[^1][i] : (short)0;
                if (got[2 * i] != l || got[(2 * i) + 1] != r) diff = i;
            }

            Assert.True(diff < 0, $"cold Pulse differs from the build first at frame {diff} of {songFrames}");
        }
        finally
        {
            pulse?.Cancel();
            foreach (Stream st in opened) st.Dispose();
            session.Dispose();
            if (System.IO.Directory.Exists(folder)) System.IO.Directory.Delete(folder, recursive: true);
        }
    }

    // pulls the tree as the routing twin tests do: 480 frames at a time, each once its takes have read ahead
    private static int[] Pull(FuseChainVoice voice, int frames)
    {
        int[] got = new int[frames * 2];
        for (int at = 0; at < frames; at += 480)
        {
            Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), $"the tree is not ready at frame {at}");
            int n = Math.Min(480, frames - at);
            Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
        }

        return got;
    }

    private static async Task<(short[][] Channels, int Rate)> TakeOf(StudioSession session, string text, string block)
    {
        (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, text, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int read = reader.Read(bytes, 0, bytes.Length);
        return (Ample.Audio.Engine.FloatTake.Channels16(bytes.AsSpan(0, read), channels, reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat), reader.WaveFormat.SampleRate);
    }

    // a project that is never asked for anything (the child test only reads clocks)
    private sealed class NoProject : IFuseProject
    {
        public string ProjectRoot => string.Empty;

        public SpecData Spec => FuseImportAmpletTests.Spec;

        public IReadOnlySet<string> StaleBlocks => new HashSet<string>();

        public AmpleDocument Parse(string text) => FuseImportAmpletTests.Parse(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            throw new InvalidOperationException("not asked");

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("not asked");

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new InvalidOperationException("not asked");
    }

    // the project, with the blocks whose take was asked for (a cold cache: Pulse builds in the background)
    private sealed class Counting(IFuseProject inner) : IFuseProject
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> built = new();

        public IReadOnlyCollection<string> Built => built;

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public Ample.Audio.Streaming.TwinMeasures? Measures => inner.Measures;

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            built.Enqueue(block);
            return inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run);
        }

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
            CancellationToken cancellationToken = default) =>
            inner.PulsePassAsync(songPath, text, notes, ready, cancellationToken);
    }
}
