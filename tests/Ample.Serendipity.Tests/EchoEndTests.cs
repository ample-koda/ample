using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Serendipity.Playback;
using Ample.Testing;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// An echo is over where its take ends (<see cref="FuseChainVoice.Echoes"/>): also when that is where the song goes round, in the middle of a buffer or a sample before it, and also
/// behind a block that looks ahead. One that is longer than the song rings on into the next lap.
/// </summary>
public sealed class EchoEndTests
{
    private const int Rate = 44100, Lap = 6000, Back = 1000;

    /// <summary>Adds what came in <see cref="Back"/> frames ago at half level.</summary>
    private sealed class Echo : IStreamingEffect
    {
        private readonly int[] line = new int[Back * 2];
        private int at;

        public string BlockType => "delay";

        public bool Exact => true;

        public int LatencyFrames => 0;

        public void Process(Span<int> interleaved, int frames)
        {
            for (int i = 0; i < frames * 2; i++)
            {
                int old = line[at];
                line[at] = interleaved[i];
                interleaved[i] += old / 2;
                at = (at + 1) % line.Length;
            }
        }

        public void Reset() => Array.Clear(line);
    }

    /// <summary>A block that looks ahead: it gives what it hears some frames later.</summary>
    private sealed class Later(int frames) : IStreamingEffect
    {
        private readonly int[] line = new int[frames * 2];
        private int at;

        public string BlockType => "limiter";

        public bool Exact => true;

        public int LatencyFrames => frames;

        public void Process(Span<int> interleaved, int count)
        {
            for (int i = 0; i < count * 2; i++)
            {
                (interleaved[i], line[at]) = (line[at], interleaved[i]);
                at = (at + 1) % line.Length;
            }
        }

        public void Reset() => Array.Clear(line);
    }

    public static TheoryData<int, int, int, int, int> Rows()
    {
        TheoryData<int, int, int, int, int> rows = [];
        (int At, int Length, int Ring)[] sounds =
        [
            (0, Lap, 0),            // the whole song: the echo ends where the song goes round
            (4000, 2000, 0),        // the last part of the song
            (4000, 1999, 0),        // a sample before the end
            (0, 2100, 0),           // in the middle of a buffer
            (1000, 3000, 2000),     // it rings, up to the end of the song
            (1000, 3000, 1999),
            (4500, 1500, 3000),     // longer than the song: it rings on into the next lap
        ];
        foreach ((int at, int length, int ring) in sounds)
        {
            foreach (int buffer in new[] { 441, 1000, 1, 7000 })   // 1000 ends with the song, 7000 is longer than it
            {
                foreach (int ahead in new[] { 0, 300 }) rows.Add(at, length, ring, buffer, ahead);
            }
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public void An_echo_is_over_where_its_take_ends_in_every_lap(int at, int length, int ring, int buffer, int ahead)
    {
        using TakeStream take = Take(length);
        FuseChainVoice voice = Voice(take, at, ring, ahead);
        Holds(Expected(at, length, ring, first: true), Play(voice, take, Lap, buffer), "lap 1");
        for (int lap = 2; lap <= 3; lap++) Holds(Expected(at, length, ring, first: false), Play(voice, take, Lap, buffer), "lap " + lap);
    }

    /// <summary>After a jump by hand into the sound: the laps after it are whole.</summary>
    [Theory]
    [MemberData(nameof(Rows))]
    public void After_a_jump_the_next_laps_are_whole(int at, int length, int ring, int buffer, int ahead)
    {
        using TakeStream take = Take(length);
        FuseChainVoice voice = Voice(take, at, ring, ahead);
        Play(voice, take, 2500, buffer);
        int place = at + (length / 10);   // before the sound that the next lap still echoes
        voice.SeekTo(place);
        for (int tries = 0; !voice.Ready() && tries < 100; tries++) take.Pump();   // as the Studio: it plays on when the take is there
        Assert.True(voice.Ready(), "the take did not come after the jump");
        Play(voice, take, Lap - place, buffer);
        for (int lap = 2; lap <= 3; lap++) Holds(Expected(at, length, ring, first: false), Play(voice, take, Lap, buffer), "lap " + lap);
    }

    private static void Holds(float[] want, float[] got, string lap)
    {
        int first = SoundCompare.FirstDifference(want, got, 0);
        Assert.True(first < 0, first < 0 ? null : $"{lap}, frame {first / 2}: {got[first]} instead of {want[first]}");
    }

    private static int Sample(int i) => 1000 + (i % 97 * 50);

    private static float[] Expected(int at, int length, int ring, bool first)
    {
        float[] all = new float[Lap * 2];
        int Heard(int i) => i >= at && i < at + length ? Sample(i - at) : 0;
        for (int i = 0; i < Lap; i++)
        {
            int v = i < at + length + ring ? Heard(i) + (Heard(i - Back) / 2) : 0;
            if (!first && i + Lap < at + length + ring) v += Heard(i + Lap - Back) / 2;   // of the lap before
            all[i * 2] = all[(i * 2) + 1] = v / 32768f;
        }

        return all;
    }

    private static FuseChainVoice Voice(TakeStream take, int at, int ring, int ahead)
    {
        List<(string, IStreamingEffect, BlockMeter)> stages = [("echo", new Echo(), new BlockMeter())];
        if (ahead > 0) stages.Insert(0, ("ahead", new Later(ahead), new BlockMeter()));
        return new FuseChainVoice(new PlacedInput(new TakeInput(take), at, take.LengthFrames, Lap), stages)
        {
            PlacedAt = at,
            Echoes = new Dictionary<string, long> { ["echo"] = ring },
        };
    }

    private static TakeStream Take(int length)
    {
        short[] samples = [.. Enumerable.Range(0, length).Select(i => (short)Sample(i))];
        TakeStream take = new(new WaveFileReader(new MemoryStream(Wav.Encode(samples, Rate))), Rate, 2, "take");
        take.SetLoop(0, take.LengthFrames);
        return take;
    }

    private static float[] Play(FuseChainVoice voice, TakeStream take, int frames, int size)
    {
        float[] all = new float[frames * 2];
        for (int at = 0; at < frames; at += size)
        {
            int n = Math.Min(size, frames - at);
            while (take.Pump())
            {
            }

            voice.Render(all.AsSpan(at * 2, n * 2), n);
        }

        return all;
    }
}
