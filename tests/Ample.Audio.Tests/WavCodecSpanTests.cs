using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// The WAV codec copies spans instead of writing one sample at a time, and the length of a take is read from its header: both give the bytes and
/// numbers of the per-sample code they replace (written out here as the reference).
/// </summary>
public sealed class WavCodecSpanTests
{
    private static short[] Noise(int n, int seed)
    {
        Random random = new(seed);
        return [.. Enumerable.Range(0, n).Select(_ => (short)random.Next(short.MinValue, short.MaxValue + 1))];
    }

    // the per-sample code of the codec before the span copies
    private static byte[] MonoBody(short[] samples)
    {
        byte[] body = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(i * 2), samples[i]);
        return body;
    }

    private static byte[] StereoBody(short[] left, short[] right)
    {
        byte[] body = new byte[left.Length * 4];
        for (int i = 0; i < left.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan(i * 4), left[i]);
            BinaryPrimitives.WriteInt16LittleEndian(body.AsSpan((i * 4) + 2), right[i]);
        }

        return body;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4097)]
    public void Mono_and_stereo_encode_and_decode_give_the_bytes_of_the_per_sample_code(int n)
    {
        short[] left = Noise(n, 1), right = Noise(n, 2);
        byte[] mono = Wav.Encode(left, 44100);
        Assert.Equal(MonoBody(left), mono[44..]);
        Assert.Equal(left, Wav.Decode(mono).Samples);
        byte[] stereo = StereoWav.Encode(new StereoBuffer(left, right), 48000);
        Assert.Equal(StereoBody(left, right), stereo[44..]);
        (StereoBuffer back, int rate) = StereoWav.Decode(stereo);
        Assert.Equal(48000, rate);
        Assert.Equal(left, back.Left);
        Assert.Equal(right, back.Right);
    }

    // WAV files of every shape the decoders take or refuse
    public static TheoryData<string, byte[]> Shapes()
    {
        byte[] mono = Wav.Encode(Noise(1000, 3), 44100), stereo = StereoWav.Encode(new StereoBuffer(Noise(500, 4), Noise(500, 5)), 44100);
        byte[] Claim(byte[] b, int claim)
        {
            byte[] c = (byte[])b.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(c.AsSpan(40), claim);
            return c;
        }

        // a LIST chunk in front of the data, as ffmpeg writes it
        byte[] list = [.. stereo[..36], .. Encoding.ASCII.GetBytes("LIST"), 4, 0, 0, 0, .. Encoding.ASCII.GetBytes("INFO"), .. stereo[36..]];
        return new TheoryData<string, byte[]>
        {
            { "mono", mono },
            { "mono, one byte short", mono[..^1] },
            { "mono, header claims 2 GB", Claim(mono, int.MaxValue) },
            { "mono, negative claim", Claim(mono, -8) },
            { "mono, header only", mono[..44] },
            { "stereo", stereo },
            { "stereo, three bytes short", stereo[..^3] },
            { "stereo, header claims 2 GB", Claim(stereo, int.MaxValue) },
            { "stereo, LIST chunk first", list },
            { "too short", mono[..43] },
            { "not RIFF", [.. Encoding.ASCII.GetBytes("RIFX"), .. mono[4..]] },
            { "stereo flag, not RIFF", [.. Encoding.ASCII.GetBytes("RIFX"), .. stereo[4..]] },
        };
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Frames_from_the_header_is_the_length_a_decode_gives(string shape, byte[] bytes)
    {
        int? decoded = null, frames = null;
        string? decodeError = null, framesError = null;
        try { decoded = Wav.Decode(bytes).Samples.Length; } catch (InvalidDataException ex) { decodeError = ex.Message; }
        try { frames = Wav.Frames(bytes); } catch (InvalidDataException ex) { framesError = ex.Message; }
        Assert.True(decoded == frames && decodeError == framesError, $"{shape}: decode {decoded} ({decodeError}), frames {frames} ({framesError})");
        if (decoded is not null && bytes.Length >= 44 && BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(22)) == 2)
        {
            Assert.Equal(StereoWav.Decode(bytes).Buffer.Left.Length, StereoWav.Frames(bytes));
        }
    }
}
