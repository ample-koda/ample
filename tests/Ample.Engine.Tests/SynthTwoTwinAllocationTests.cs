using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>The audio thread of the synth 2.0 twin makes no garbage. These tests run with no other test beside them: a region without a collection is
/// lost when another test allocates more than its budget, and a background collection then moves the counter of a thread that allocates nothing.</summary>
[Collection("Shared array pools (emptied for the whole process)")]
public sealed class SynthTwoTwinAllocationTests
{
    // the floats of the twin allocate nothing on the audio thread. A full run failed with 2,608 to 8,176 bytes in one buffer, no late voice and a gen2
    // collection in the loop, and every byte was in the decimation loop of the FM operators, which allocates nothing: a background gen2 moved the
    // counter (plan D step 10, piece 3b), so the passes are counted by AudioThreadBytes
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_the_floats_allocate_nothing_on_the_audio_thread()
    {
        BlockNode block = SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch);
        (float[] left, _) = await SynthTwoTwinTests.FloatTakeOf(block);
        Assert.Null(AudioThreadBytes.Measure(() => SynthTwoTwinTests.FloatPass(block, left, trim: false, 256)));
    }

    // the host may ask for any number of frames at once: the twin cuts a buffer into pieces of at most SynthEngine.MaxPiece, the most a voice is made
    // for (ChainVoice's capacity, so its owned and rented buffers), so a buffer of four pieces and three frames allocates nothing either and plays
    // the same bits (plan D step 10, piece 3b: the bound of the buffers is MaxPiece, whatever the host's block)
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_a_buffer_larger_than_a_voice_is_made_for_allocates_nothing_on_the_audio_thread()
    {
        BlockNode block = SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch);
        (float[] left, _) = await SynthTwoTwinTests.FloatTakeOf(block);
        Assert.Null(AudioThreadBytes.Measure(() => SynthTwoTwinTests.FloatPass(block, left, trim: false, (4 * Ample.Audio.Voice.SynthEngine.MaxPiece) + 3)));
    }

    // a knob that turns under held keys: the take-over and the buffers of the glide
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_value_that_a_held_note_takes_allocates_nothing_on_the_audio_thread()
    {
        string[] bodies = [SynthTwoTwinTests.Patch, SynthTwoLiveTurnTests.Turned(SynthTwoTwinTests.Patch)];
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            int[] buffer = new int[2 * 256];
            IStreamingInstrument[] twins = [.. Enumerable.Range(0, 8).Select(i => SynthTwoLiveTurnTests.Silent(bodies[i % 2]))];
            for (int k = 0; k < 4; k++) Assert.True(twins[0].NoteOn(48 + (5 * k), 100));

            // a first round warms up the JIT; the second one is counted
            void Over(int from, int to, List<(long Frame, long Bytes)>? counted)
            {
                for (int i = from; i < to; i++)
                {
                    long was = GC.GetAllocatedBytesForCurrentThread();
                    bool taken = i == 0 || ((IRetunableInstrument)twins[i]).TakeOver(twins[i - 1]);
                    for (int b = 0; b < 8; b++) twins[i].Render(buffer, 256, 2);
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - was;
                    Assert.True(taken);
                    if (bytes != 0) counted?.Add((i, bytes));
                }
            }

            Over(0, 4, null);
            return () =>
            {
                List<(long Frame, long Bytes)> counted = [];
                Over(4, 8, counted);
                return new AudioThreadBytes.Pass(counted, string.Empty);
            };
        }));
    }

    // the voices of the chains are made ahead (ChainPreparer), so the audio thread makes no garbage when a chain starts, and the samples stay the take's
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_chain_that_starts_while_playing_allocates_nothing_on_the_audio_thread()
    {
        BlockNode block = SynthTwoTwinTests.Block(SynthTwoTwinTests.Patch);
        StereoBuffer take = await SynthTwoTwinTests.Take(block);
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            Ample.Audio.Voice.SynthEngine.TakeStream twin = (Ample.Audio.Voice.SynthEngine.TakeStream)SynthTwoTwinTests.Twin(block);
            int[] buffer = new int[2 * 256];
            short[] left = new short[take.Left.Length];
            List<(long Frame, long Bytes)> counted = [];
            SynthTwoTwinTests.Play(twin, take.Left.Length, () => 256);   // a first pass warms up the JIT and the array pool of this thread
            twin.Restart();
            return () =>
            {
                long lateBefore = twin.LateVoices;
                for (int done = 0; done < take.Left.Length; done += 256)
                {
                    int n = Math.Min(256, take.Left.Length - done);
                    twin.PrepareAhead();   // what the thread of the preparer does between two buffers
                    // the twin is also registered with the real preparer thread: a voice that thread is making right now is not "late" here, so wait for it
                    SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    twin.Render(buffer, n, 2);
                    long one = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (one != 0) counted.Add((done, one));
                    for (int i = 0; i < n; i++) left[done + i] = (short)buffer[2 * i];
                }

                Assert.Equal(0, twin.LateVoices - lateBefore);
                Assert.Equal(take.Left, left);
                return new AudioThreadBytes.Pass(counted, "");
            };
        }));
    }
}
