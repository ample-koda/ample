using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The streaming twin of the measured reverb (room { model nectar }) keeps its state: a saved state continues bit for bit, a jump in the take starts new rooms as a
/// render from there would, and a playing twin allocates nothing. (That the twin equals the build is in SectionTwinTests.)
/// </summary>
public sealed class PulseNectarTwinTests
{
    private const int Rate = 44100, Frames = 30000;

    internal const string Lines = "  room { model nectar }\n  nectar { size 0.6  decay 0.04  damping 0.3  colour 0.3  wet 0.5  predelay 0.05  modulation-rate 0.7 Hz  modulation-depth 1.2 ms }\n";
    internal const string Tank = "  room { model nectar }\n  nectar { shape tank  size 0.5  decay 0.05  wet 0.5  modulation-rate 1.1 Hz  modulation-depth 0.9 ms }\n";

    internal static IStreamingEffect Twin(string body, int firstBar = 1, int rate = Rate)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string song = $"composition \"x\" {{ ample 1  tempo 120  master-seed 7 }}\n\nreverb e {{\n{body}}}\n\nmaster out {{\n  from e.audio -> audio\n}}\n";
        BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "e");
        string Reader(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? EngineRig.Spec.Templates["reverb"].Parameters.GetValueOrDefault(name) ?? string.Empty;
        return StreamingEffects.Create("reverb", Reader, rate, 2,
            timing: Ample.Testing.TwinTimings.Sixteen(firstBar, Frames, rate, rate),
            sections: new EffectSections(block.Sections, EngineRig.Spec.Templates["reverb"].Sections))
            ?? throw new InvalidOperationException("no twin");
    }

    private static int[] Sound(int frames)
    {
        int[] x = new int[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            x[2 * i] = (int)(9000 * Math.Sin(i * 0.031)) + (i * 7919 % 2000);
            x[(2 * i) + 1] = (int)(7000 * Math.Sin(i * 0.017)) + (i * 104729 % 1500);
        }

        return x;
    }

    [Theory]
    [InlineData(Lines)]
    [InlineData(Tank)]
    public void A_saved_state_continues_exactly_and_a_jump_in_the_take_starts_new_rooms(string body)
    {
        int[] input = Sound(Frames);
        IStreamingEffect a = Twin(body);
        int[] first = input[..(2 * 12000)];
        a.Process(first, 12000, 0);
        long[] state = ((IStatefulEffect)a).SaveState();
        int[] want = input[(2 * 12000)..];
        a.Process(want, Frames - 12000, 12000);
        IStreamingEffect b = Twin(body);
        ((IStatefulEffect)b).RestoreState(state);
        int[] got = input[(2 * 12000)..];
        b.Process(got, Frames - 12000, 12000);
        Assert.True(want.AsSpan().SequenceEqual(got));
        Assert.False(want.AsSpan().SequenceEqual(input.AsSpan(2 * 12000)));

        // a jump: the twin that played from the start and is then asked for frame 20000 gives what a new twin gives there
        IStreamingEffect c = Twin(body);
        int[] head = input[..(2 * 5000)];
        c.Process(head, 5000, 0);
        int[] after = input[(2 * 20000)..];
        c.Process(after, Frames - 20000, 20000);
        IStreamingEffect fresh = Twin(body);
        int[] expect = input[(2 * 20000)..];
        fresh.Process(expect, Frames - 20000, 20000);
        Assert.True(after.AsSpan().SequenceEqual(expect));

        // a reset plays from the start again
        IStreamingEffect d = Twin(body);
        int[] junk = input[..(2 * 7000)];
        d.Process(junk, 7000, 0);
        d.Reset();
        int[] again = input[..(2 * 9000)];
        d.Process(again, 9000, 0);
        int[] plain = input[..(2 * 9000)];
        Twin(body).Process(plain, 9000, 0);
        Assert.True(again.AsSpan().SequenceEqual(plain));
    }

    [Theory]
    [InlineData(Lines)]
    [InlineData(Tank)]
    public void The_twin_allocates_nothing_while_it_plays(string body)
    {
        IStreamingEffect twin = Twin(body);
        int[] block = Sound(480);
        for (int i = 0; i < 100; i++) twin.Process(block, 480, i * 480);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 100; i < 500; i++) twin.Process(block, 480, i * 480);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.True(twin.Exact);
    }
}
