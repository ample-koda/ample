using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Tests;

/// <summary>KP-14 the FM chip is to the last bit the one of OpenMPT: spec-tests/tracker/opl.json holds writes and the hash of what that chip made of them
/// (tools/tracker-oracle/run.mjs fm --write). The twin is web/lib/test/tracker-opl.test.mjs.</summary>
public class OplChipTests
{
    [Fact]
    public void It_is_the_chip_of_OpenMPT()
    {
        List<string> wrong = [];
        int count = 0;
        foreach (JsonElement song in Corpus.Json("opl.json").List("songs"))
        {
            count++;
            if (Sound(song.GetProperty("writes").Ints()) != song.Str("sha256")) wrong.Add(song.Str("name"));
        }

        Assert.Equal(24, count);
        Assert.Empty(wrong);
    }

    private static string Sound(int[] writes)
    {
        Opl3Chip chip = new(Opl3Chip.NativeRate);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int i = 0; i < writes.Length; i += 2)
        {
            if (writes[i] >= 0)
            {
                chip.Write(writes[i], (byte)writes[i + 1]);
                continue;
            }

            float[] sound = new float[writes[i + 1] * 2];
            chip.Render(sound, writes[i + 1]);
            byte[] bytes = new byte[sound.Length * 2];
            for (int x = 0; x < sound.Length; x++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(x * 2), (short)(sound[x] * 32768));
            hash.AppendData(bytes);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
