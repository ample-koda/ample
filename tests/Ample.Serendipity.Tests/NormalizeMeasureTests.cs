using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Neural Eclipse in Pulse: a fade under a normalize plays live and never gets a take of its own; the normalize is never measured on Pulse's silent stand-in
/// (it plays at 0 dB, named as the block that waits), and once the take under the fade lands it is measured through the fade, as the build measures it.
/// </summary>
public sealed class NormalizeMeasureTests : IAsyncLifetime
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-measure-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    private static string Song(string fade) => $$"""
        composition "loud" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        synth lead {
          from melody.notes -> notes
        }

        volume fade {
          gain {{fade}}
          from lead.audio -> audio
        }

        normalize loud {
          mode loudness
          loudness -20
          from fade.audio -> audio
        }

        master final {
          from loud.audio -> audio
        }
        """;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Theory]
    [InlineData("fadeout(3 bars, 1 bars, equal)")]   // (a) Neural Eclipse's shape
    [InlineData("fadein(1 bars, 2 bars, lin)")]   // (c)
    [InlineData("fadeout(2 bars, 2 bars, lin)")]   // (c)
    public async Task A_fade_under_a_normalize_gets_no_take_and_the_normalize_waits_under_its_own_name_then_is_measured_through_it(string fade)
    {
        string text = Song(fade);
        AmpleDocument parsed = session!.Parse(text);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        Assert.Contains("fade", plan.Live);
        Assert.Contains("loud", plan.Live);
        Counting counting = new(session);
        PulseProject pulse = new(counting) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };

        try
        {
            await Measured(pulse, counting, text, parsed, plan, rate);
        }
        finally
        {
            pulse.Cancel();   // a background build must not outlive the project folder
        }
    }

    [Fact]
    public async Task A_measurement_that_fails_in_the_background_is_shown_and_never_faults_its_task()
    {
        PulseProject pulse = new(new Counting(session!));
        Task done = pulse.RunAside(() => throw new InvalidDataException("bad take"), "measure fade");
        await done.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(done.IsCompletedSuccessfully);
        Assert.Equal("measure fade: InvalidDataException: bad take", pulse.LastError);
    }

    private async Task Measured(PulseProject pulse, Counting counting, string text, AmpleDocument parsed, FusePlan plan, int rate)
    {
        Dictionary<string, NormalizeAnalysis>? measured = await FuseChainHost.AnalysesAsync(pulse, songPath, text, parsed, plan);
        NormalizeAnalysis provisional = measured!["loud"];
        Assert.NotNull(provisional.Later);   // (b) the stand-in is not measured: 0 dB until the take lands
        IReadOnlyDictionary<string, PulseTake> states = pulse.States();
        Assert.False(states.ContainsKey("fade"), "the fade plays live and has no state of its own");
        Assert.True(states.GetValueOrDefault("loud") is PulseTake.Rendering or PulseTake.Ready, "the wait is the normalize's");
        Assert.Contains("loud measures its input (the take of lead", FuseChainHost.MeasuresSaid(pulse.Measurers(), new Dictionary<string, PulseTake> { ["loud"] = PulseTake.Rendering }));

        TaskCompletionSource<NormalizeAnalysis> landed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        provisional.Later!.When(a => landed.TrySetResult(a));
        NormalizeAnalysis now = await landed.Task.WaitAsync(TimeSpan.FromMinutes(3));
        Assert.DoesNotContain("fade", counting.Built);   // a fade never gets a take request
        Assert.Equal(PulseTake.Ready, pulse.States().GetValueOrDefault("loud"));

        NormalizeAnalysis build = StreamingEffects.Analyse(await TakeOf(text, "fade"), rate, Ample.Audio.Engine.SampleMath.Legacy);   // what the build's normalize measures: the faded sound
        Assert.Equal(build.Peak, now.Peak);
        Assert.Equal(build.Lufs!.Value, now.Lufs!.Value, 3);
    }

    private async Task<short[][]> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int got = reader.Read(bytes, 0, bytes.Length);
        return Ample.Audio.Engine.FloatTake.Channels16(bytes.AsSpan(0, got), channels, reader.WaveFormat.Encoding == NAudio.Wave.WaveFormatEncoding.IeeeFloat);
    }

    // the project, with the blocks whose take was asked for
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
            Task.FromResult<WaveSource?>(null);   // a cold cache: Pulse builds in the background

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
