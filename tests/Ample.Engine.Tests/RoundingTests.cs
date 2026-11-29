namespace Ample.Core.Tests;

public sealed partial class EffectTests
{
    // the digests are what the engine gave before version 1.1: legacy and a pin at 1.0 stay the same bytes
    [Theory]
    [InlineData("eq", "  low 9\n  low_hz 80\n", "3C12B6BD552E9F18CAEAD38E80A37AC9C9467473BCFB112504772FBF04CB04A7")]
    [InlineData("filter", "  cutoff 200\n", "4631A6690D4DFD0850AEFAF8E0616100FECD488E4E9EE8D73D80FA5BC0C53FF0")]
    [InlineData("filter", "  type highpass\n  cutoff 200\n", "EF3D3C494B973B5E177DEA385440E75FB3ECADAAED94FC3E6FF58FD697923AAF")]
    [InlineData("filter", "  cutoff 200\n  lfo_rate 1/8\n  lfo_depth 2\n", "35EF6D547863B17995CFB38A03CD667FC3D936D7776C9F0669AC55142AC4497F")]
    [InlineData("filter", "  type highpass\n  cutoff auto(1:100, 2:900)\n", "8CD82E725F504F10E47A7645CC340E24D56EFED2466856D1A879703CF6CB339B")]
    [InlineData("reverb", "  mix 60%\n", "F59010F9E77089F8B37CADC1FE2A3ADB004ABD8FADDE803E61C1ED655C1CC375")]
    public async Task Rounding_legacy_and_a_pin_at_1_0_keep_the_old_bytes_and_precise_differs(string effect, string body, string before)
    {
        static string Digest(short[] s) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.AsSpan())));
        Assert.Equal(before, Digest((await RunAsync(effect, body + "  rounding legacy\n")).Wet));
        Assert.Equal(before, Digest((await RunAsync(effect, body, pin: "1.0")).Wet));
        short[] precise = (await RunAsync(effect, body)).Wet;
        Assert.NotEqual(before, Digest(precise));
        Assert.Equal(Digest(precise), Digest((await RunAsync(effect, body + "  rounding precise\n", pin: "1.0")).Wet));
    }
}
