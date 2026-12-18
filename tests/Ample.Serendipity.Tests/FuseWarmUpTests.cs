using System.IO;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The jump warm-up (off the audio thread) must never take the process down, whatever it meets.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class FuseWarmUpTests
{
    [Fact]
    public void A_warm_up_that_throws_on_its_own_thread_ends_quietly_and_the_process_carries_on()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-warm-" + Guid.NewGuid().ToString("N"));
        string? before = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", Path.Combine(folder, "settings.json"));   // the failure note goes to a folder of this test
        try
        {
            Thread thread = FuseWarmUp.StartThread(() => { string? twin = null; _ = twin!.Length; });   // a real null reference, as a twin made with empty parameters would give
            Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "the thread ended");
            Assert.Contains("NullReferenceException", FuseWarmUp.Failure);
            Assert.True(File.Exists(Path.Combine(folder, "errors.log")), "the failure is written once to the errors log");
            Assert.True(FuseWarmUp.Guarded(() => { }), "the next warm-up runs and clears the failure");
            Assert.Null(FuseWarmUp.Failure);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", before);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Every_kind_of_exception_is_caught_not_only_a_few()
    {
        // each failure is written to the errors log: of a folder of this test, never the person's own (it was, three lines a run)
        string folder = Path.Combine(Path.GetTempPath(), "ample-warm-" + Guid.NewGuid().ToString("N"));
        string? before = Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS");
        Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", Path.Combine(folder, "settings.json"));
        try
        {
            Assert.False(FuseWarmUp.Guarded(() => throw new InvalidCastException("x")));
            Assert.False(FuseWarmUp.Guarded(() => throw new DivideByZeroException()));
            Assert.False(FuseWarmUp.Guarded(() => throw new ArgumentOutOfRangeException("frames")));
            Assert.True(FuseWarmUp.Guarded(() => { }));
            Assert.Equal(3, File.ReadAllLines(Path.Combine(folder, "errors.log")).Count(l => l.Contains("warm-up failed", StringComparison.Ordinal)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_STUDIO_SETTINGS", before);
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void The_warm_up_thread_is_not_below_normal_priority()
    {
        // below normal, the thread waited seconds for a busy CPU and the UI thread waited with it (5 to 6 s at the start on one CPU)
        ThreadPriority seen = ThreadPriority.Lowest;
        Thread thread = FuseWarmUp.StartThread(() => seen = Thread.CurrentThread.Priority);
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "the thread ended");
        Assert.True(seen >= ThreadPriority.Normal, $"the warm-up ran at {seen}");
    }
}
