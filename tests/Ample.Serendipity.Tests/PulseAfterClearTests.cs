using System.Diagnostics;
using System.IO;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Storage.Takes;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>After Tools > Clear the takes of this song, Pulse and Build start again and make what they need; no missing-data error (AMP5221).</summary>
public sealed class PulseAfterClearTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const string Song = """
        composition "cleared" { ample 1  tempo 120  master-seed 7 }

        settings { pulse.mode MODE }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:1:64:90 3:2:2:69:115 4:0:1:62:100
        }

        synth lead {
          from melody.notes -> notes
        }

        reverse back {
          from lead.audio -> audio
        }

        eq tone {
          low 3
          from back.audio -> audio
        }

        master final {
          from tone.audio -> audio
        }
        """;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pclear-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);

    public Task DisposeAsync()
    {
        session?.Dispose();
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // a store file still closing
        }

        return Task.CompletedTask;
    }

    private async Task ClearAsync(string text)
    {
        (StorageCleanPlan plan, IReadOnlySet<string> blocks) = await session!.PlanSongClearAsync(text, false, CancellationToken.None);
        output.WriteLine($"clearing {plan.TakeIds.Count} takes, {plan.DataIds.Count} blobs");
        Assert.NotEmpty(plan.TakeIds);
        await session.ClearSongAsync(plan, blocks, null, CancellationToken.None);
    }

    [Theory]
    [InlineData("quick")]
    [InlineData("exact")]
    public async Task A_segment_mode_opens_after_the_takes_of_the_song_were_cleared(string mode)
    {
        string text = Song.Replace("MODE", mode, StringComparison.Ordinal);
        PulseOptions options = await session!.PulseOptionsAsync(text);
        using (PulseSession first = await session.OpenPulseAsync(text, options, output.WriteLine))
        {
            SegmentVoice voice = new(first.Input, first.SampleRate, first.SampleRate, 2);
            voice.Seek(0);
            Assert.True(Play(voice, 2L * first.SampleRate), "the first session gave no sound");
        }

        BuildOutcome built = await session.BuildAsync(session.FirstSong, text);
        Assert.True(built.Audio is not null, built.Message);
        await built.Audio!.DisposeAsync();
        await ClearAsync(text);

        using PulseSession again = await session.OpenPulseAsync(text, options, output.WriteLine);
        SegmentVoice after = new(again.Input, again.SampleRate, again.SampleRate, 2);
        after.Seek(0);
        Assert.True(Play(after, again.SampleRate), "no sound after the clear");
    }

    [Fact]
    public async Task The_live_tree_of_Pulse_and_a_build_start_after_the_takes_of_the_song_were_cleared()
    {
        string text = Song.Replace("MODE", "jam", StringComparison.Ordinal);
        BuildOutcome built = await session!.BuildAsync(session.FirstSong, text);
        Assert.True(built.Audio is not null, built.Message);
        await built.Audio!.DisposeAsync();
        await ClearAsync(text);

        AmpleDocument parsed = session.ParseForPlay(text);
        PulsePass? pass = await session.PulsePassAsync(session.FirstSong, text, FuseChainHost.NotesOf(parsed));
        Assert.NotNull(pass);
        Assert.Null(await session.CachedBlockAsync(session.FirstSong, text, "back"));   // gone from the cache, not an error
        BuildOutcome again = await session.BuildAsync(session.FirstSong, text);
        Assert.True(again.Audio is not null, again.Message);
        await again.Audio!.DisposeAsync();
    }

    [Fact]
    public async Task A_Pulse_project_that_was_used_before_the_clear_does_not_hand_out_a_cleared_take()
    {
        string text = Song.Replace("MODE", "jam", StringComparison.Ordinal);
        BuildOutcome built = await session!.BuildAsync(session.FirstSong, text);
        Assert.True(built.Audio is not null, built.Message);
        await built.Audio!.DisposeAsync();
        AmpleDocument parsed = session.ParseForPlay(text);
        int rate = FuseChainHost.ChainRate(parsed);
        // as the host: one Pulse project for the open project, kept from one start to the next
        PulseProject pulse = new(session) { SilentRate = rate, SilentFrames = (long)FuseChainHost.SongBars(parsed) * FusePlan.TimingOf(parsed, rate).SamplesPerBar };
        pulse.Hold(true);
        (WaveSource? before, _) = await pulse.BuildBlockAsync(session.FirstSong, text, "back");
        Assert.NotNull(before);
        using (Stream first = pulse.OpenBlockSound(before!, CancellationToken.None)) Assert.True(first.Length > 0);

        await ClearAsync(text);   // what Tools > Clear the takes of this song does (the playback stopped first)

        (WaveSource? after, string message) = await pulse.BuildBlockAsync(session.FirstSong, text, "back");
        Assert.NotNull(after);
        using Stream second = pulse.OpenBlockSound(after!, CancellationToken.None);   // no AMP5221: it is the silent stand-in while the take is built again
        Assert.True(second.Length > 0, message);
        pulse.Cancel();
    }

    private static bool Play(SegmentVoice voice, long frames)
    {
        Stopwatch watch = Stopwatch.StartNew();
        float[] buffer = new float[2 * 480];
        long heard = 0;
        while (heard < frames && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            Array.Clear(buffer);
            voice.Render(buffer, 480);
            if (buffer.Max(Math.Abs) > 0) heard += 480;
            else Thread.Sleep(2);   // test-pattern-ok: paces the pulls like a device; SegmentVoice has no event for written frames, and the loop ends on the sound
        }

        return heard >= frames;
    }
}
