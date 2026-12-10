using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// The state walk that saves and restores a twin's state: every integer type and float comes back exactly (a port with a uint seed must not fail
/// on Linux), and the galactic twin continues after a restore.
/// </summary>
public sealed class StateWalkTests
{
    private sealed class Bag
    {
        public uint U = 4000000000u;
        public ulong L = ulong.MaxValue - 5;
        public short S = -1234;
        public ushort Us = 65000;
        public byte B = 250;
        public sbyte Sb = -100;
        public float F = 0.1f;
        public double D = 1.0 / 3;
        public int I = -7;
        public long Lo = long.MinValue + 3;
        public bool Flag = true;
        public uint[] Arr = [1u, uint.MaxValue, 7u];
    }

    [Fact]
    public void Every_integer_type_and_float_round_trips_exactly()
    {
        Bag a = new();
        long[] saved = StreamingEffects.StateWalk.Save(a);
        Bag b = new() { U = 1, L = 2, S = 3, Us = 4, B = 5, Sb = 6, F = 7f, D = 8, I = 9, Lo = 10, Flag = false, Arr = [0u, 0u, 0u] };
        StreamingEffects.StateWalk.Restore(b, saved);
        Assert.Equal(a.U, b.U);
        Assert.Equal(a.L, b.L);
        Assert.Equal(a.S, b.S);
        Assert.Equal(a.Us, b.Us);
        Assert.Equal(a.B, b.B);
        Assert.Equal(a.Sb, b.Sb);
        Assert.Equal(BitConverter.SingleToInt32Bits(a.F), BitConverter.SingleToInt32Bits(b.F));
        Assert.Equal(a.D, b.D);
        Assert.Equal(a.I, b.I);
        Assert.Equal(a.Lo, b.Lo);
        Assert.Equal(a.Flag, b.Flag);
        Assert.Equal(a.Arr, b.Arr);
    }

    [Fact]
    public void The_galactic_twin_saves_and_restores_its_state_and_goes_on_the_same()
    {
        IStreamingEffect Make() => StreamingEffects.Create("galactic", _ => string.Empty, 44100, 2)!;
        int[] block = new int[2 * 4000];
        for (int i = 0; i < block.Length; i++) block[i] = (int)(8000 * Math.Sin(i * 0.013)) + (i % 17 * 50);
        IStreamingEffect a = Make();
        int[] first = [.. block];
        a.Process(first, 4000, 0);
        long[] state = ((IStatefulEffect)a).SaveState();
        int[] want = [.. block];
        a.Process(want, 4000, 4000);
        IStreamingEffect b = Make();
        ((IStatefulEffect)b).RestoreState(state);
        int[] got = [.. block];
        b.Process(got, 4000, 4000);
        Assert.True(want.AsSpan().SequenceEqual(got));
    }
}
