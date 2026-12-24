namespace Ample.Core.Tests;

public sealed partial class EffectTests
{
    // the digests are what the engine gave before version 1.1: legacy and a pin at 1.0 stay the same bytes
    [Theory]
    [InlineData("compressor", "  threshold -30\n  release 220\n", "0FFD9FEB68D02752D16ECE8BE8A13AC61B4B1EC23F0888C94A5194342AF6E6BB")]
    [InlineData("gate", "  threshold -40\n", "6A772E7605C04B161B823DB0CBF71A4BD73248336FFA0FAC7B272E8BE8370197")]
    [InlineData("deesser", "  threshold -50\n", "F3417BDF5587D02CCA36B84BFF904022349DC8968EACE481BD47C8111C68F758")]
    [Trait("Speed", "Slow")]
    public async Task Envelope_legacy_and_a_pin_at_1_0_keep_the_old_bytes_and_precise_differs(string effect, string body, string before)
    {
        static string Digest(short[] s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.AsSpan())));
        Assert.Equal(before, Digest((await RunAsync(effect, body + "  envelope legacy\n")).Wet));
        Assert.Equal(before, Digest((await RunAsync(effect, body, pin: "1.0")).Wet));
        short[] precise = (await RunAsync(effect, body)).Wet;
        Assert.NotEqual(before, Digest(precise));
        Assert.Equal(Digest(precise), Digest((await RunAsync(effect, body + "  envelope precise\n", pin: "1.0")).Wet));
    }

    // after the chord has died away a gate closes again; the old one stayed open longer
    [Fact]
    public async Task A_precise_gate_closes_after_a_loud_sound()
    {
        static int Heard(short[] s) => s.Skip(s.Length * 3 / 4).Count(v => v != 0);
        int before = Heard((await RunAsync("gate", "  threshold -20\n  envelope legacy\n")).Wet);
        int after = Heard((await RunAsync("gate", "  threshold -20\n")).Wet);
        Assert.True(after < before, $"precise {after}, legacy {before}");
    }
}
