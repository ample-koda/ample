using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>
/// An effect that goes on with other values (the message <c>settle</c>), compared from its very first sample with one that was started with them. The plugin is one of our own with
/// everything that can differ: an echo, a gain that glides to its value, a swing that runs by itself and one that follows the place in the song.
/// </summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueSettleTests
{
    private const int Frames = 256;

    // Pins: a spare effect was given a block of silence for every turn of a knob, so its swing and its glide were further on than those of a fresh one: its first sound was another
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void One_that_never_played_sounds_as_a_fresh_one_from_the_first_sample(int turns)
    {
        float[] heard;
        using (GlueOnPipes spare = Start(new() { ["gain"] = 0.2, ["mix"] = 0.9 }))
        {
            for (int i = 1; i < turns; i++) Settle(spare, new() { ["gain"] = 0.3 * i, ["mix"] = 0.1 }, unplayed: true);
            Assert.Equal(Swinging.Latency, Settle(spare, new() { ["gain"] = 0.8 }, unplayed: true));
            heard = Play(spare, 0, 20);
        }

        using GlueOnPipes fresh = Start(new() { ["gain"] = 0.8 });
        Assert.Equal(Play(fresh, 0, 20), heard);
    }

    // Pins: what went before is not heard, the value is there from the first sample, and the swing of the song stands where the song is. Only a swing that runs by itself stands
    // elsewhere, as after every jump: it is switched off here
    [Fact]
    public void One_that_played_sounds_as_one_that_always_had_the_value_from_the_first_sample()
    {
        float[] heard;
        using (GlueOnPipes played = Start(new() { ["gain"] = 0.2, ["free"] = 0 }))
        {
            Play(played, 7000, 20);
            played.Send(new JsonObject { ["type"] = "reset" });
            Settle(played, new() { ["gain"] = 0.8, ["free"] = 0 }, unplayed: false);
            heard = Play(played, 0, 20);
        }

        Assert.DoesNotContain(Swinging.Silent, at => at.Playing);   // no silence is played as a part of the song

        using GlueOnPipes always = Start(new() { ["gain"] = 0.8, ["free"] = 0 });
        Play(always, 7000, 20);
        always.Send(new JsonObject { ["type"] = "reset" });
        Assert.Equal(Play(always, 0, 20), heard);
    }

    [Fact]
    public void One_that_played_is_not_taken_for_a_fresh_one()
    {
        using GlueOnPipes glue = Start(new() { ["gain"] = 0.2 });
        Play(glue, 0, 1);
        Assert.Equal(-1, Settle(glue, new() { ["gain"] = 0.8 }, unplayed: true));
    }

    private static GlueOnPipes Start(JsonObject values)
    {
        Swinging.Silent.Clear();
        return new("clap", () => new Swinging(), new JsonObject { ["params"] = values });
    }

    private static int? Settle(GlueOnPipes glue, JsonObject values, bool unplayed)
    {
        glue.Send(new JsonObject { ["type"] = "settle", ["params"] = values, ["unplayed"] = unplayed });
        return (int?)glue.Wait("settled")["latency"];
    }

    private static float[] Play(GlueOnPipes glue, long from, int blocks)
    {
        Random random = new((int)from + 3);
        List<float> sound = [];
        for (int b = 0; b < blocks; b++)
        {
            float[] noise = [.. Enumerable.Range(0, 2 * Frames).Select(_ => (float)(random.NextDouble() - 0.5))];
            sound.AddRange(glue.Effect(noise, new JsonObject { ["type"] = "transport", ["frame"] = from + (b * Frames), ["tempo"] = 120, ["playing"] = 1 }));
        }

        return [.. sound];
    }

    // an effect with a memory: what it gives depends on every block it ever made
    private sealed class Swinging : IBackend
    {
        public const int Latency = 16;
        private readonly Dictionary<string, double> values = new() { ["gain"] = 0.5, ["mix"] = 0, ["free"] = 1 };
        private readonly Dictionary<string, double> waiting = [];
        private readonly float[] line = new float[2 * 700];
        private double gain = 0.5, phase;
        private long at;
        private Transport place;

        public static List<Transport> Silent { get; } = [];

        int IBackend.Latency => Latency;

        public int Tail => 0;

        public ScanInfo Info { get; } = new() { Kind = "effect" };

        public float[][] Aux => [];

        public (int Width, int Height) WindowSize => default;

        public bool WantsRestart => false;

        public void Setup(int sampleRate, int maxFrames, double tempo)
        {
        }

        public void SetParam(string key, double value) => waiting[key] = value;

        public bool ForgetParams()
        {
            waiting.Clear();
            return true;
        }

        public byte[]? GetState() => null;

        public bool SetState(byte[] state) => false;

        public void SetTransport(Transport transport) => place = transport;

        public void Process(int frames, IReadOnlyList<Ev> events, float[]? input, float[]? key, float[] output)
        {
            foreach ((string id, double value) in waiting) values[id] = value;
            waiting.Clear();
            if (input is null || Array.TrueForAll(input, v => v == 0)) Silent.Add(place);
            for (int f = 0; f < frames; f++)
            {
                gain += Math.Clamp(values["gain"] - gain, -0.005, 0.005);
                phase += 0.001 * values["free"];
                double song = place.Playing ? (place.Frame + f) * 0.0003 : 0, swing = 1 + (0.3 * Math.Sin(phase)) + (0.3 * Math.Sin(song));
                for (int c = 0; c < 2; c++)
                {
                    long slot = ((2 * at) + c) % line.Length;
                    float echo = line[slot];
                    line[slot] = (input?[(2 * f) + c] ?? 0) + (echo * 0.4f);
                    output[(2 * f) + c] = (float)(((input?[(2 * f) + c] ?? 0) + (echo * (0.5 + values["mix"]))) * gain * swing);
                }

                at++;
            }
        }

        public bool Reset()
        {
            Array.Clear(line);
            at = 0;
            return true;
        }

        public bool OpenWindow(string title, IntPtr owner, bool embedded, Action<string, double?, string> edited, Action closed) => false;

        public void Idle()
        {
        }

        public void CloseWindow()
        {
        }

        public void Dispose()
        {
        }
    }
}
