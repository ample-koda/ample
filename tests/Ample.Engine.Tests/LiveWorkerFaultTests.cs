using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The threads of the live sound of Ample.Audio that nobody stands above: a fault of any kind ends one job, is told once and the thread goes on. Who is told of a fault is one for the whole
/// process, so they run alone.
/// </summary>
[Collection("Live faults (process-wide)")]
public sealed class LiveWorkerFaultTests
{
    // a fault of a kind nobody listed, on the thread that saves the states, ended the program (without the last catch this test ends the test host)
    [Fact]
    public void A_job_of_the_saved_states_that_throws_is_told_once_and_the_next_one_is_made()
    {
        Miauw cat = new(44100, 120, 7);
        cat.Freeze();
        MiauwStream.Box bad = new(), good = new();
        List<string> told = [];
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (what, fault) => { lock (told) told.Add(what + ": " + fault.GetType().Name); };
        try
        {
            MiauwCheckpointWorker.Enqueue(new MiauwCheckpointWorker.Job(new WeakReference<MiauwStream.Box>(bad), cat, null!, [], [], [], 44100));
            Assert.True(SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 20_000), "the fault was not told");
            MiauwCheckpointWorker.Enqueue(new MiauwCheckpointWorker.Job(new WeakReference<MiauwStream.Box>(good), cat, [], [], [], [], 44100));
            Assert.True(SpinWait.SpinUntil(() => good.Made is not null, 20_000), "the thread did not go on");
            Assert.Null(bad.Made);
            lock (told) Assert.EndsWith(": NullReferenceException", Assert.Single(told), StringComparison.Ordinal);
        }
        finally
        {
            LiveFault.Told = before;
        }
    }

    // voices of a synth 2.0 that cannot be made ahead are made while it plays; the thread makes those of the other synths
    [Fact]
    public async Task A_synth_whose_voices_cannot_be_made_ahead_is_told_once_and_sounds_the_same_and_the_others_are_made_ahead()
    {
        BlockNode block = SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch);
        (float[] left, _) = await SynthTwoTwinTests.FloatTakeOf(block);
        List<string> told = [];
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (what, fault) => { lock (told) told.Add(what + ": " + fault.GetType().Name); };
        try
        {
            var bad = (Ample.Audio.Voice.SynthEngine.TakeStream)SynthTwoTwinTests.FloatTwin(block);
            var good = (Ample.Audio.Voice.SynthEngine.TakeStream)SynthTwoTwinTests.FloatTwin(block);
            int tries = 0;
            using ManualResetEventSlim made = new(false);
            bad.MadeAhead = (_, done) =>
            {
                if (done) return;
                Interlocked.Increment(ref tries);
                throw new NotSupportedException();
            };
            bad.Restart();
            Assert.True(SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 20_000), "the fault was not told");
            good.MadeAhead = (_, done) => { if (done) made.Set(); };
            good.Restart();
            Assert.True(made.Wait(20_000), "the thread did not go on");
            Assert.True(left.AsSpan().SequenceEqual(SynthTwoTwinTests.PlayFloat(bad, left.Length, () => 256).Left), "it sounds different");
            Assert.InRange(Volatile.Read(ref tries), 1, 4);   // four notes: none is tried a second time
            lock (told) Assert.Equal("A synth makes its voices while it plays: NotSupportedException", Assert.Single(told));
        }
        finally
        {
            LiveFault.Told = before;
        }
    }

    // the file of a long hit that cannot be read any more: the hit is silent from there, every hit that sounds is still read, and it is told once
    [Fact]
    public void A_long_hit_whose_file_cannot_be_read_is_silent_and_told_once()
    {
        const int head = 100, frames = 200_000;
        List<string> told = [];
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (what, fault) => { lock (told) told.Add(what + ": " + fault.GetType().Name); };
        try
        {
            LiveKitTail Made() => LiveKitTail.Write(head, frames, mono: true, (into, count) => Array.Fill(into, (short)1000, 0, count * 2)).Tail!;
            LiveKitTail gone = Made(), good = Made();
            LiveKitStream bad = new(), other = new();
            Assert.True(bad.Take(gone) && other.Take(good));
            gone.LetGo();
            gone.LetGo();   // the file is closed while the hit sounds
            foreach (int at in new[] { head, 70_000, 140_000 })
            {
                foreach (LiveKitStream stream in new[] { bad, other })
                {
                    stream.Passed(at);
                    stream.Fill();
                }

                Assert.Equal((0.0, 0.0), bad.At(at, 32767, 32767));
                Assert.NotEqual(0.0, other.At(at, 32767, 32767).Left);
            }

            lock (told) Assert.StartsWith("A long hit is silent where its file cannot be read: ", Assert.Single(told), StringComparison.Ordinal);
            other.Close();
            good.LetGo();
            Assert.True(good.IsGone);
        }
        finally
        {
            LiveFault.Told = before;
        }
    }
}
