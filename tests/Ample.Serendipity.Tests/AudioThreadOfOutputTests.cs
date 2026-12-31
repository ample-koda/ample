using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The thread that fills the real device is raised, and what it took from Windows is given back when the output closes.</summary>
public sealed class AudioThreadOfOutputTests
{
    [AudioDeviceTheory]
    [InlineData(LiveLatencyChoices.Safe)]    // NAudio's thread: raised at its first buffer, given back when the output is closed
    [InlineData(LiveLatencyChoices.Small)]   // our own thread, or NAudio's where the device refuses small buffers
    public void Twenty_times_open_and_close_leave_as_often_as_they_joined(string mode)
    {
        Assert.True(StudioAudioOutput.RaiseSongThread);
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.SilentDevice = true;
        output.LiveLatency = mode;
        (long joined, long left) = (AudioThreadRaise.Joins, AudioThreadRaise.Leaves);
        bool windowsItself = OperatingSystem.IsWindows() && !AudioThreadRaise.UnderWine;
        int refused = 0;
        for (int i = 0; i < 20; i++)
        {
            // the device of the close before is let go off this thread: an open right behind it can be refused once
            int tries = 0;
            Assert.True(SpinWait.SpinUntil(() => { tries++; return output.BeginLive() is not null; }, 30_000), "the device did not open");
            refused += tries - 1;
            Quiet voice = new();
            Assert.True(output.Add(voice));   // the output of NAudio plays from its first voice
            Assert.True(SpinWait.SpinUntil(() => output.AudioThread != AudioThreadState.None, 30_000), "the thread of the device was not raised");
            // under Wine never "Pro Audio": the class does nothing there
            Assert.Equal(windowsItself ? AudioThreadState.ProAudio : AudioThreadState.HighPriorityAsked, output.AudioThread);
            output.Remove(voice);   // no voice left: the output closes
            output.EndLive();
            Assert.Equal(AudioThreadState.None, output.AudioThread);
        }

        // our own thread gives its handle back when it ends, a moment after the close
        Assert.True(
            SpinWait.SpinUntil(() => AudioThreadRaise.Joins - joined == AudioThreadRaise.Leaves - left, 30_000),
            $"joined {AudioThreadRaise.Joins - joined}, left {AudioThreadRaise.Leaves - left}");
        Assert.True(!windowsItself || AudioThreadRaise.Joins - joined >= 20, $"joined {AudioThreadRaise.Joins - joined}");
        Console.WriteLine($"AudioThreadOfOutput {mode}: joined {AudioThreadRaise.Joins - joined}, left {AudioThreadRaise.Leaves - left}, opens refused {refused}");
    }

    private sealed class Quiet : IAudioVoice
    {
        public string Name => "quiet";

        public bool Render(Span<float> interleaved, int frames) => true;
    }
}
