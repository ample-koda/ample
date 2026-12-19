using System.Collections.Concurrent;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The data of a control (a follow, a curve) that a live block reads is built once per song and text and shared by every tree that asks (review of #2888):
/// Stop ends that build, one asker that gives up does not end it for the others, and another song with the same text gets its own.
/// </summary>
public sealed class PulseControlDataTests
{
    private const string Text = "composition \"same\" { ample 3  tempo 120  master-seed 1 }\n";
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task Stop_ends_the_build_of_a_control()
    {
        Builds inner = new();
        PulseProject pulse = new(inner);
        Task<byte[]?> asked = pulse.ControlDataAsync("a.amplet", Text, "env", "level");
        CancellationToken build = await inner.Started("a.amplet").WaitAsync(Limit);
        pulse.Cancel();   // Stop
        // before the fix the build ran on with CancellationToken.None: a follow of a whole song kept the machine busy after Stop
        Assert.True(build.IsCancellationRequested, "Stop did not reach the build of the control");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asked.WaitAsync(Limit));
    }

    [Fact]
    public async Task One_asker_that_gives_up_leaves_the_shared_build_for_the_others()
    {
        Builds inner = new();
        PulseProject pulse = new(inner);
        using CancellationTokenSource first = new();
        Task<byte[]?> givesUp = pulse.ControlDataAsync("a.amplet", Text, "env", "level", first.Token);
        Task<byte[]?> stays = pulse.ControlDataAsync("a.amplet", Text, "env", "level");
        CancellationToken build = await inner.Started("a.amplet").WaitAsync(Limit);
        await first.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => givesUp.WaitAsync(Limit));
        Assert.False(build.IsCancellationRequested);   // the other tree still needs it
        inner.Finish("a.amplet", 7);
        Assert.Equal([7], await stays.WaitAsync(Limit));
        Assert.Equal(1, inner.Count("a.amplet"));   // one build for both
    }

    [Fact]
    public async Task Another_song_with_the_same_text_gets_its_own_control()
    {
        Builds inner = new();
        PulseProject pulse = new(inner);
        Task<byte[]?> a = pulse.ControlDataAsync("a.amplet", Text, "env", "level");
        await inner.Started("a.amplet").WaitAsync(Limit);
        Task<byte[]?> b = pulse.ControlDataAsync("b.amplet", Text, "env", "level");
        await inner.Started("b.amplet").WaitAsync(Limit);   // before the fix b was given a's build: the follow of another song's sound
        inner.Finish("a.amplet", 1);
        inner.Finish("b.amplet", 2);
        Assert.Equal([2], await b.WaitAsync(Limit));
    }

    [Fact]
    public async Task A_file_that_changed_on_the_disk_makes_the_control_again()
    {
        Builds inner = new();
        PulseProject pulse = new(inner);
        Task<byte[]?> first = pulse.ControlDataAsync("a.amplet", Text, "env", "level");
        await inner.Started("a.amplet").WaitAsync(Limit);
        inner.Finish("a.amplet", 1);
        Assert.Equal([1], await first.WaitAsync(Limit));
        inner.Forget("a.amplet");
        pulse.FilesChanged();   // the sound the follow listens to changed on the disk
        Task<byte[]?> again = pulse.ControlDataAsync("a.amplet", Text, "env", "level");
        await inner.Started("a.amplet").WaitAsync(Limit);
        inner.Finish("a.amplet", 2);
        Assert.Equal([2], await again.WaitAsync(Limit));
    }

    // a project whose control builds end when the test says so (or when their token is cancelled), one per song
    private sealed class Builds : IFuseProject
    {
        private readonly ConcurrentDictionary<string, TaskCompletionSource<CancellationToken>> starts = new();
        private readonly ConcurrentDictionary<string, TaskCompletionSource<byte[]?>> ends = new();
        private readonly ConcurrentDictionary<string, int> counts = new();

        public string ProjectRoot => Path.GetTempPath();

        public SpecData Spec => throw new NotSupportedException();

        public IReadOnlySet<string> StaleBlocks { get; } = new HashSet<string>();

        public Task<CancellationToken> Started(string song) => Start(song).Task;

        public void Finish(string song, byte value) => End(song).TrySetResult([value]);

        public int Count(string song) => counts.GetValueOrDefault(song);

        public void Forget(string song)
        {
            starts.TryRemove(song, out _);
            ends.TryRemove(song, out _);
        }

        public AmpleDocument Parse(string text) => throw new NotSupportedException();

        public Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null) =>
            Task.FromResult<(WaveSource?, string)>((null, "none"));

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<WaveSource?>(null);

        public async Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default)
        {
            counts.AddOrUpdate(songPath, 1, (_, n) => n + 1);
            Start(songPath).TrySetResult(cancellationToken);
            byte[]? data = await End(songPath).Task.WaitAsync(cancellationToken);
            return (data, 1, string.Empty);
        }

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => throw new NotSupportedException();

        private TaskCompletionSource<CancellationToken> Start(string song) => starts.GetOrAdd(song, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));

        private TaskCompletionSource<byte[]?> End(string song) => ends.GetOrAdd(song, _ => new(TaskCreationOptions.RunContinuationsAsynchronously));
    }
}
