using System.IO;
using Ample.Audio.Engine;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A change that comes in while the song plays (issue 14): every order of events that once ended in silence, or in a change that never came. The old
/// take is a sound of 0.25, the new one of 0.5, so what is heard
/// says which one plays.
/// </summary>
public sealed class TakeVoiceSwapTests
{
    private const int Rate = 8000;
    private const int Lead = Rate * 150 / 1000;

    private static TakeStream Take(double seconds, short value)
    {
        short[] side = [.. Enumerable.Repeat(value, (int)(seconds * Rate))];
        return new TakeStream(new WaveFileReader(new MemoryStream(StereoWav.Encode(new StereoBuffer(side, side), Rate))), Rate, 2, "take");
    }

    // plays until the new take is heard alone; gives the frames until then, or fails with what was heard
    private static int UntilNew(TakeVoice voice, TakeStream[] takes, int limitFrames, bool silenceIsWrong = true)
    {
        float[] buffer = new float[64 * 2];
        int silent = 0;
        for (int at = 0; at < limitFrames; at += 64)
        {
            foreach (TakeStream take in takes) if (!take.IsClosed) take.Pump();
            Array.Clear(buffer);
            voice.Render(buffer, 64);
            float heard = Math.Abs(buffer[^2]);
            if (heard > 0.49f && voice.Swaps > 0) return at;
            silent = heard < 0.01f ? silent + 64 : 0;
            if (silenceIsWrong) Assert.True(silent < Rate / 4, $"silent for {silent} frames at {at}, swaps {voice.Swaps}, finished {voice.Finished}");
        }

        throw new Xunit.Sdk.XunitException($"the change never came in within {limitFrames} frames; swaps {voice.Swaps}, place {voice.PositionFrames}, finished {voice.Finished}");
    }

    private static (TakeVoice Voice, TakeStream Old, TakeStream New) Waiting(double oldSeconds, double newSeconds, long from, long boundary)
    {
        TakeStream old = Take(oldSeconds, 8192), fresh = Take(newSeconds, 16384);
        TakeVoice voice = new(old, "test");
        voice.Seek(from);
        voice.Playing = true;
        PlayFor(voice, [old], 64);   // the seek is taken before the change is asked: a seek that is still on its way brings a waiting change in at once
        fresh.Seek(boundary);
        voice.SwapTo(fresh, boundary, Rate / 100);
        return (voice, old, fresh);
    }

    [Fact]
    public void At_a_bar_line_it_comes_in_there()
    {
        (TakeVoice voice, TakeStream old, TakeStream fresh) = Waiting(4, 4, 0, 2 * Rate);
        Assert.InRange(UntilNew(voice, [old, fresh], 3 * Rate), (2 * Rate) - 64, (2 * Rate) + 256);
        voice.Close();
    }

    [Fact]
    public void A_loop_that_is_drawn_while_the_change_waits_does_not_shut_it_out()
    {
        (TakeVoice voice, TakeStream old, TakeStream fresh) = Waiting(8, 8, 0, 6 * Rate);
        PlayFor(voice, [old, fresh], 64);   // off the loop start: a take that stands on it lets the change in there at once
        voice.SetLoop(0, 2 * Rate);   // the boundary at 6 s is never reached any more
        Assert.InRange(UntilNew(voice, [old, fresh], 5 * Rate), Rate, (4 * Rate) + 512);
        voice.Close();
    }

    [Fact]
    public void A_jump_while_the_change_waits_brings_it_in_at_that_place()
    {
        (TakeVoice voice, TakeStream old, TakeStream fresh) = Waiting(8, 8, 0, 6 * Rate);
        PlayFor(voice, [old, fresh], Rate / 2);
        voice.Seek(3 * Rate);
        Assert.InRange(UntilNew(voice, [old, fresh], 2 * Rate, silenceIsWrong: false), 0, Rate);
        voice.Close();
    }

    [Fact]
    public void A_second_change_takes_the_place_of_the_first()
    {
        (TakeVoice voice, TakeStream old, TakeStream first) = Waiting(8, 8, 0, 2 * Rate);
        TakeStream second = Take(8, 16384);
        second.Seek(3 * Rate);
        voice.SwapTo(second, 3 * Rate, Rate / 100);
        int at = UntilNew(voice, [old, first, second], 4 * Rate);
        Assert.InRange(at, (3 * Rate) - 64, (3 * Rate) + 256);
        Assert.Equal(1, voice.Swaps);
        voice.Close();
    }

    [Fact]
    public void An_old_take_that_ends_before_the_boundary_hands_over_and_a_new_one_that_is_shorter_ends_honestly()
    {
        (TakeVoice voice, TakeStream old, TakeStream fresh) = Waiting(1, 4, 0, 2 * Rate);
        UntilNew(voice, [old, fresh], 3 * Rate, silenceIsWrong: false);
        voice.Close();

        (TakeVoice shorter, TakeStream whole, TakeStream part) = Waiting(4, 1, 0, 2 * Rate);   // the new take has no frame at the boundary
        float[] buffer = new float[64 * 2];
        for (int at = 0; at < 6 * Rate && !shorter.Finished; at += 64)
        {
            foreach (TakeStream take in new[] { whole, part }) if (!take.IsClosed) take.Pump();
            shorter.Render(buffer, 64);
        }

        Assert.True(shorter.Finished, "it says that it plays and nothing is heard");
        shorter.Close();
    }

    private static void PlayFor(TakeVoice voice, TakeStream[] takes, int frames)
    {
        float[] buffer = new float[64 * 2];
        for (int at = 0; at < frames; at += 64)
        {
            foreach (TakeStream take in takes) take.Pump();
            voice.Render(buffer, 64);
        }
    }

    [Fact]
    public void The_boundary_leaves_time_to_read() => Assert.Equal(Lead, TakeVoice.NextBoundary(0, 0, Lead));
}
