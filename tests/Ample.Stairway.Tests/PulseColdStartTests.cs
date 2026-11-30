using System.IO;
using Ample.Language;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Tests;

/// <summary>
/// Pulse on a cold start (PULSE2): a branch used in two places of the tree is made once and still gives the build's samples in both; the notes of each
/// note block are handed on as soon as that block is built (not after the whole pass); a landing tries again only the branches that wait for it.
/// </summary>
public sealed class PulseColdStartTests : IAsyncLifetime
{
    // the lead's chain (lead, tone) feeds two mixers: the plan has it twice
    private const string Twice = """
        composition "twice" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        midi-clip low at 1 for 4 {
          notes 1:0:2:36:110 2:0:2:43:100 3:0:2:41:120 4:0:2:38:100
        }

        synth lead {
          from melody.notes -> notes
        }

        eq tone {
          low 6
          high -9
          from lead.audio -> audio
        }

        synth pad {
          wave saw
          from low.notes -> notes
        }

        chorus wide {
          from tone.audio -> audio
        }

        mixer near {
          inputs 2
          from tone.audio -> audio1
          from pad.audio -> audio2
        }

        mixer far {
          inputs 2
          gains "-6 0"
          from tone.audio -> audio1
          from wide.audio -> audio2
        }

        mixer blend {
          inputs 2
          from near.audio -> audio1
          from far.audio -> audio2
        }

        master final {
          from blend.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pulse2-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task A_branch_used_in_two_places_is_made_once_and_the_tree_is_the_build()
    {
        AmpleDocument parsed = session!.Parse(Twice);
        int rate = FuseChainHost.ChainRate(parsed);
        short[][] expected = await TakeOf(Twice, "final");
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
        await pulse.Prepare(songPath, Twice, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        (FuseChainVoice? made, IReadOnlyList<string> late) = await FuseChainHost.FirstTreeAsync(pulse, songPath, Twice, parsed, plan, rate, opened, 60_000);
        FuseChainVoice voice = made!;
        try
        {
            Assert.Empty(late);
            IReadOnlyList<(string Block, BlockMeter Meter)> meters = voice.AllMeters();
            Assert.Equal(2, meters.Count(m => m.Block == "tone"));   // once for both mixers, once under the chorus (a branch of its own); not three times
            Assert.Equal(2, meters.Count(m => m.Block == "pulse share tone"));   // and is read in two places
            int frames = expected[0].Length;
            int[] got = new int[frames * 2];
            bool waiting = FuseWorkers.BeginWait();
            try
            {
                for (int at = 0; at < frames; at += 441)
                {
                    Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the tree did not read ahead");
                    int n = Math.Min(441, frames - at);
                    Assert.Equal(n, voice.Pull(got.AsSpan(at * 2, n * 2), n));
                }
            }
            finally
            {
                FuseWorkers.EndWait(waiting);
            }

            int diff = FirstDiff(got, expected, 0);
            Assert.True(diff < 0, $"the shared tree differs from the build first at frame {diff}");
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public async Task The_notes_of_a_block_come_in_before_the_pass_ends_and_only_their_branches_are_made_again()
    {
        AmpleDocument parsed = session!.Parse(Twice);
        int rate = FuseChainHost.ChainRate(parsed);
        int spb = FusePlan.TimingOf(parsed, rate).SamplesPerBar;
        PulsePass whole = (await session.PulsePassAsync(songPath, Twice, FuseChainHost.NotesOf(parsed)))!;
        Early early = new(session, whole);
        FusePlan plan = FuseChainHost.PlayedPlan(parsed, session.Spec, "final", new FuseChainHost.Played(rate, 0, Pulse: true), new FuseSettings())!.Plan;
        PulseProject pulse = new(early) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * spb, NextLine = () => spb };
        Task prepared = pulse.Prepare(songPath, Twice, FuseChainHost.NotesOf(parsed));
        List<Stream> opened = [];
        FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(pulse, songPath, Twice, parsed, plan, rate, 2, opened))!;   // no sharing here
        try
        {
            Assert.Equal(4, pulse.Late);   // three branches of the lead (tone twice, wide) and the pad wait for their notes
            List<string> came = [];
            using SemaphoreSlim arrived = new(0);
            pulse.CameIn += b =>
            {
                lock (came) came.Add(b);
                arrived.Release();
            };
            early.Hand("melody.notes");   // the melody's block is built; the pass goes on
            for (int i = 0; i < 3; i++) Assert.True(await arrived.WaitAsync(TimeSpan.FromSeconds(30)), "a branch of the lead did not come in");
            Assert.False(prepared.IsCompleted);
            Assert.All(came, b => Assert.Equal("lead", b));
            Assert.Equal(3, pulse.Retried);   // the pad was not made again for notes it does not play
            Assert.Equal(1, pulse.Late);
            early.Open();
            Assert.True(await arrived.WaitAsync(TimeSpan.FromSeconds(30)), "the pad did not come in when the pass ended");
            Assert.Equal(0, pulse.Late);
            Assert.Equal(4, pulse.Retried);
        }
        finally
        {
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    [Fact]
    public async Task A_branch_whose_notes_came_while_it_was_made_is_tried_at_once()
    {
        // the notes land between the moment the branch asked for them and the moment it waits: no later landing would try it again
        AmpleDocument parsed = session!.Parse(Twice);
        PulsePass whole = (await session.PulsePassAsync(songPath, Twice, FuseChainHost.NotesOf(parsed)))!;
        Early early = new(session, whole);
        PulseProject pulse = new(early) { NextLine = () => 4410 };
        _ = pulse.Prepare(songPath, Twice, FuseChainHost.NotesOf(parsed));
        HashSet<string> waits = PulseProject.BeginWaits();
        (byte[]? none, _, _) = await pulse.BuildBlockDataAsync(songPath, Twice, "melody", "notes");
        Assert.Null(none);
        Assert.Contains("notes:melody.notes", waits);
        early.Hand("melody.notes");   // it lands now, before the branch waits
        using SemaphoreSlim came = new(0);
        pulse.CameIn += _ => came.Release();
        pulse.MarkRendering("lead");
        FuseChainVoice standIn = pulse.Silent(44100, 2);
        _ = pulse.Later(
            "lead",
            standIn,
            () =>
            {
                pulse.Unmark("lead");   // as a branch made again asks again
                return Task.FromResult<FuseChainVoice?>(pulse.Silent(44100, 2));
            },
            waits);
        Assert.True(await came.WaitAsync(TimeSpan.FromSeconds(10)), "the branch waits for notes that are already there");
        Assert.Equal(0, pulse.Late);
        early.Open();
    }

    [Fact]
    public void A_tap_behind_the_history_gets_silence_and_keeps_its_time()
    {
        // a branch that counts its frames: two taps, the second far behind the first
        int rate = 44100;
        Counter counter = new(rate);
        FuseChainVoice branch = new(counter, [("count", new Keep(), new BlockMeter())]);
        SharedBranch shared = new(branch, historyFrames: 1000);
        FuseChainVoice first = shared.Tap("x"), second = shared.Tap("x");
        first.SeekTo(0);
        second.SeekTo(0);
        int[] a = new int[3000 * 2], b = new int[500 * 2];
        for (int at = 0; at < 3000; at += 500) Assert.Equal(500, first.Pull(a.AsSpan(at * 2, 1000), 500));
        Assert.Equal(3000, counter.Made);   // made once
        Assert.Equal(500, second.Pull(b, 500));   // frames 0 to 499 left the history long ago: silence, and the tap moves on
        Assert.All(b, s => Assert.Equal(0, s));
        Assert.Equal(500, shared.Misses);
        int[] c = new int[1000 * 2];
        Assert.Equal(1000, second.Pull(c, 1000));   // 500 to 1499: still gone (the history keeps 2000 to 2999)
        Assert.Equal(3000, counter.Made);
        for (int at = 3000; at < 4000; at += 500) Assert.Equal(500, first.Pull(a.AsSpan(0, 1000), 500));
        int[] d = new int[500 * 2];
        second.SeekTo(3500);   // inside what was made: the branch is not moved
        Assert.Equal(500, second.Pull(d, 500));
        Assert.Equal(3501, d[0]);   // frame 3500 carries 3500 + 1
        Assert.Equal(4000, counter.Made);
    }

    private static int FirstDiff(int[] got, short[][] expected, int offset)
    {
        int frames = got.Length / 2;
        for (int i = 0; i < frames; i++)
        {
            if (got[2 * i] != expected[0][offset + i] || got[(2 * i) + 1] != expected[^1][offset + i]) return i;
        }

        return -1;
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
        int frames = got / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return result;
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    // a project whose pass hands on the notes of one block when the test says so, and ends when the test opens it
    private sealed class Early(IFuseProject inner, PulsePass whole) : IFuseProject
    {
        private readonly TaskCompletionSource open = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Action<string, byte[]>? ready;

        public void Hand(string key)
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref ready) is not null, 10000), "the pass did not start");
            ready!(key, whole.Notes[key]);
        }

        public void Open() => open.TrySetResult();

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public AmpleDocument Parse(string text) => inner.Parse(text);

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
            Volatile.Write(ref this.ready, ready);
            await open.Task;
            return whole;
        }
    }

    // an input whose frame f carries f + 1 in both channels
    private sealed class Counter(int rate) : IFuseInput
    {
        private long frame;

        public long Made { get; private set; }

        public int Channels => 2;

        public TakeStream? FirstTake => null;

        public int SampleRate => rate;

        public int Contiguous() => 4096;

        public long NextFrame() => frame;

        public int Pull(Span<int> into, int frames)
        {
            for (int f = 0; f < frames; f++) into[2 * f] = into[(2 * f) + 1] = (int)(frame + f + 1);
            frame += frames;
            Made += frames;
            return frames;
        }

        public void ReadyNow()
        {
        }

        public void RetireAll()
        {
        }

        public void SeekTo(long to) => frame = to;
    }

    private sealed class Keep : Ample.Audio.Streaming.IStreamingEffect
    {
        public string BlockType => "keep";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
        }

        public void Reset()
        {
        }
    }
}
