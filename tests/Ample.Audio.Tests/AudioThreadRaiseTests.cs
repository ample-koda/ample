using Ample.Audio.Streaming;

namespace Ample.Audio.Tests;

/// <summary>What is done for the thread that fills a sound card, per system (<see cref="AudioThreadRaise"/>); each test on a thread of its own.</summary>
public sealed class AudioThreadRaiseTests
{
    // system, handle of the join, state, the handle kept, the priority raised, the join asked
    [Theory]
    [InlineData("windows", 7, AudioThreadState.ProAudio, 7, false, true)]
    [InlineData("windows", 0, AudioThreadState.HighPriority, 0, true, true)]
    [InlineData("windows", 0x12345678, AudioThreadState.HighPriorityAsked, 0, true, true)]   // Wine that hides its name
    [InlineData("wine", 7, AudioThreadState.HighPriorityAsked, 0, true, false)]
    [InlineData("linux", 7, AudioThreadState.HighPriorityAsked, 0, true, false)]
    [InlineData("mac", 7, AudioThreadState.NotBuilt, 0, false, false)]
    public void Each_system_has_its_own_way_and_only_windows_itself_is_called_raised(
        string system, int gives, AudioThreadState state, int kept, bool priority, bool asked) => OnThread(() =>
    {
        int joins = 0;
        AudioThreadState got = AudioThreadRaise.Enter(
            out nint handle, () => { joins++; return gives; }, windows: system is "windows" or "wine", wine: system == "wine", mac: system == "mac");
        Assert.Equal(state, got);
        Assert.Equal(kept, handle);
        Assert.Equal(asked ? 1 : 0, joins);
        Assert.Equal(priority ? ThreadPriority.Highest : ThreadPriority.Normal, Thread.CurrentThread.Priority);
    });

    [Fact]
    public void A_windows_without_the_library_is_a_refusal_and_never_an_error() => OnThread(() =>
    {
        Assert.Equal(AudioThreadState.HighPriority, AudioThreadRaise.Enter(() => throw new DllNotFoundException("avrt.dll"), out nint handle));
        Assert.Equal(0, handle);
        Assert.False(AudioThreadRaise.Leave(0));
    });

    [Fact]
    public void Only_the_class_of_windows_and_the_priority_it_really_got_are_named_without_asked()
    {
        Assert.Equal("Pro Audio", AudioThreadRaise.Words(AudioThreadState.ProAudio));
        Assert.Equal("high priority", AudioThreadRaise.Words(AudioThreadState.HighPriority));
        Assert.Equal("high priority asked", AudioThreadRaise.Words(AudioThreadState.HighPriorityAsked));
        Assert.Equal("not raised on this system", AudioThreadRaise.Words(AudioThreadState.NotBuilt));
        Assert.Equal(string.Empty, AudioThreadRaise.Words(AudioThreadState.None));
    }

    // the real calls, 20 threads: Windows takes every handle back from another thread, half of them after the thread has ended
    [Fact]
    public void On_this_system_twenty_threads_leave_as_often_as_they_joined()
    {
        (long joined, long left) = (AudioThreadRaise.Joins, AudioThreadRaise.Leaves);
        int inClass = 0;
        for (int i = 0; i < 20; i++)
        {
            nint handle = 0;
            AudioThreadState state = AudioThreadState.None;
            using ManualResetEventSlim came = new(false), go = new(false);
            Thread t = new(() =>
            {
                state = AudioThreadRaise.Enter(out handle);
                came.Set();
                go.Wait(30_000);
            })
            { IsBackground = true };
            t.Start();
            Assert.True(came.Wait(30_000));
            if (i % 2 == 1)
            {
                go.Set();
                Assert.True(t.Join(30_000));
            }

            bool wasIn = state == AudioThreadState.ProAudio;
            Assert.Equal(wasIn, handle != 0);
            Assert.Equal(wasIn, AudioThreadRaise.Leave(handle));
            long refused = AudioThreadRaise.LeavesRefused;
            Assert.False(wasIn && AudioThreadRaise.Leave(handle), "a handle was taken back twice");
            Assert.True(!wasIn || AudioThreadRaise.LeavesRefused > refused, "what Windows did not take back is not counted");
            go.Set();
            Assert.True(t.Join(30_000));
            if (wasIn) inClass++;
        }

        // other tests of this process may join and leave meanwhile: at least ours, and Windows itself joins every time
        Assert.True(AudioThreadRaise.Joins - joined >= inClass);
        Assert.True(AudioThreadRaise.Leaves - left >= inClass);
        bool windowsItself = OperatingSystem.IsWindows() && !AudioThreadRaise.UnderWine;
        Assert.Equal(windowsItself ? 20 : 0, inClass);
    }

    private static void OnThread(Action run)
    {
        Exception? failed = null;
        Thread t = new(() =>
        {
            try
            {
                run();
            }
#pragma warning disable CA1031 // whatever the test throws is shown on the thread of the test
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed = ex;
            }
        })
        { IsBackground = true };
        t.Start();
        Assert.True(t.Join(60_000));
        Assert.True(failed is null, failed?.ToString());
    }
}
