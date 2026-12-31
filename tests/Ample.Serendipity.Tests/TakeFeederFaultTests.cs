using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A take that throws a fault nobody listed, on the thread that reads ahead for all the takes: that take goes silent and is told once, and the other takes are read on. Without the last
/// catch of the feeder this ends the program (and the test host).
/// </summary>
[Collection(MeasuredAlone.Name)]   // who is told of a fault is one for the whole process
public sealed class TakeFeederFaultTests
{
    private const int Rate = 44100;

    [Theory]
    [InlineData(typeof(OverflowException), false)]
    [InlineData(typeof(FileNotFoundException), false)]
    [InlineData(typeof(OutOfMemoryException), false)]
    [InlineData(typeof(NotSupportedException), true)]
    public void A_take_that_throws_is_told_once_and_the_others_are_read_on(Type fault, bool inClose)
    {
        List<string> told = [];
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (what, _) => { lock (told) told.Add(what); };
        short[] samples = new short[4000];
        Array.Fill(samples, (short)8000);
        try
        {
            Broken sound = new() { Fault = fault, InClose = inClose };
            TakeStream bad = new(sound, Rate, 1, "bad one");
            if (inClose) bad.Retire();
            Assert.True(SpinWait.SpinUntil(() => { lock (told) return told.Count > 0; }, 10_000), "the fault was not told");
            Assert.True(SpinWait.SpinUntil(() => bad.IsClosed, 10_000), "the take was not closed");

            using TakeStream good = new(new WaveFileReader(new MemoryStream(Wav.Encode(samples, Rate))), Rate, 1, "good one");
            Assert.True(SpinWait.SpinUntil(good.ReadyNow, 10_000), "the feeder did not go on");
            long passes = TakeFeeder.Shared.Passes;
            Assert.True(SpinWait.SpinUntil(() => TakeFeeder.Shared.Passes > passes + 5, 10_000), "the feeder stands still");
            Assert.Equal(inClose ? 0 : 1, sound.Reads);   // it is not asked again
            Assert.Equal(1, sound.Closes);
            lock (told) Assert.Contains("bad one", Assert.Single(told), StringComparison.Ordinal);
        }
        finally
        {
            LiveFault.Told = before;
        }
    }

    // the list was made again without every take that was let go of, also one that failed after its turn in that pass: nobody closed its file
    [Fact]
    public void A_take_that_throws_in_the_pass_that_closes_another_is_closed_too()
    {
        Action<string, Exception>? before = LiveFault.Told;
        LiveFault.Told = (_, _) => { };
        using ManualResetEventSlim reading = new(false), go = new(false);
        try
        {
            // the feeder stands in the first take while the two others come into the list: its next pass has both
            using TakeStream holds = new(new Broken { Fault = null, BeforeRead = () => { reading.Set(); go.Wait(10_000); } }, Rate, 1, "holds");
            Assert.True(reading.Wait(10_000), "the feeder did not come to it");
            Broken failing = new(), quiet = new() { Fault = null };
            TakeStream first = new(failing, Rate, 1, "failing"), second = new(quiet, Rate, 1, "let go of");
            second.Retire();
            go.Set();
            Assert.True(SpinWait.SpinUntil(() => second.IsClosed, 10_000), "the one that was let go of was not closed");
            Assert.True(SpinWait.SpinUntil(() => first.IsClosed, 2_000), "the one that failed was not closed");
            Assert.Equal((1, 1), (failing.Closes, quiet.Closes));
        }
        finally
        {
            go.Set();
            LiveFault.Told = before;
        }
    }

    // a sound that throws where it is read, or where it is closed
    private sealed class Broken : WaveStream
    {
        private int reads, closes;

        public Type? Fault { get; init; } = typeof(OverflowException);

        public bool InClose { get; init; }

        public Action? BeforeRead { get; init; }

        public int Reads => Volatile.Read(ref reads);

        public int Closes => Volatile.Read(ref closes);

        public override WaveFormat WaveFormat { get; } = new(Rate, 16, 1);

        public override long Length => 1_000_000;

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            BeforeRead?.Invoke();
            if (Fault is not null && !InClose)
            {
                Interlocked.Increment(ref reads);
                throw (Exception)Activator.CreateInstance(Fault)!;
            }

            Array.Clear(buffer, offset, count);
            return count;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Interlocked.Increment(ref closes);
            if (disposing && InClose && Fault is not null) throw (Exception)Activator.CreateInstance(Fault)!;
            base.Dispose(disposing);
        }
    }
}
