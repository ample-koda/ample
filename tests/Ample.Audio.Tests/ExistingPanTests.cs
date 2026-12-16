using System.Security.Cryptography;
using Ample.Audio.Streaming;
using Xunit.Abstractions;

namespace Ample.Audio.Tests;

/// <summary>
/// The AMPLE pan (no model, or model ample) is unchanged by the mda RoundPan model: the stream output of a plain pan and of an automated pan equals the
/// output on feat/mda-epiano (67781a29c) before the model was added: the sha256 of the 16-bit samples, the constants below.
/// </summary>
public sealed class ExistingPanTests(ITestOutputHelper output)
{
    private const int Rate = 44100;
    private const int Length = 60000;

    private static string Hash(int[] samples)
    {
        byte[] bytes = new byte[samples.Length * 4];
        for (int i = 0; i < samples.Length; i++) BitConverter.GetBytes(samples[i]).CopyTo(bytes, 4 * i);
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    }

    private static string Run(Func<string, string> text, bool monoInput, StreamTiming? timing)
    {
        int[] samples = new int[Length * 2];
        for (int i = 0; i < Length; i++)
        {
            samples[2 * i] = (int)(12000 * Math.Sin(i * 0.031));
            samples[2 * i + 1] = (int)(9000 * Math.Sin(i * 0.047 + 1));
        }

        IStreamingEffect stream = StreamingEffects.Create("pan", text, Rate, 2, monoInput, timing)!;
        stream.Process(samples, Length, 0);
        return Hash(samples);
    }

    [Fact]
    public void Plain_pan_and_automated_pan_are_unchanged()
    {
        StreamTiming timing = Ample.Testing.TwinTimings.Sixteen(1, Rate * 2, Rate, Rate);
        string plain = Run(name => name == "pan" ? "-18" : string.Empty, false, null);
        string plainMono = Run(name => name == "pan" ? "12.5" : string.Empty, true, null);
        string automated = Run(name => name == "pan" ? "auto(1:-32, 2:32)" : string.Empty, false, timing);
        output.WriteLine($"plain {plain}");
        output.WriteLine($"plain mono {plainMono}");
        output.WriteLine($"automated {automated}");
        Assert.Equal(ExpectedPlain, plain);
        Assert.Equal(ExpectedPlainMono, plainMono);
        Assert.Equal(ExpectedAutomated, automated);
    }

    private const string ExpectedPlain = "19eeb71c9730d8ec9b5c41ed22503e15ff77acd1b9c971fa14b0a824717bfebd";
    private const string ExpectedPlainMono = "39aaa0ae17354ddbb9f381e4c3ee9d35284384e31cf01bb7aedf83501c74affa";
    private const string ExpectedAutomated = "a8ab4d46cbcf47e6f321340871067217bf9426b027181f6e0804e1f85d931d53";
}
