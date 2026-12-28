using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The instruments write their sum straight into the bytes of the take (MEM-3): the same bytes as the arrays in between gave, held against that old form and
/// by hashes of whole takes recorded before the change (<c>AMPLE_PIN_RECORD=&lt;file&gt;</c>), and no array of the song beside the sum and the take.
/// </summary>
public sealed class InstrumentBytesTests
{
    private const int Rate = 44100;

    private static readonly (string Name, string Type, bool Pan, (string Name, string Value)[] Set)[] Cases =
    [
        ("synth", "synth", false, [("wave", "saw"), ("cutoff", "20000")]),
        ("synth low pass", "synth", false, [("wave", "square"), ("cutoff", "900"), ("gain", "-3")]),
        ("synth pan", "synth", true, [("wave", "saw"), ("detune", "12"), ("cutoff", "3000")]),
        ("synth pan curves", "synth", true, [("wave", "saw"), ("cutoff", "auto(1:300, 2:9000)"), ("gain", "auto(1:-12, 2:9)")]),
        ("bass", "bass", false, []),
        ("piano", "piano", false, []),
        ("drums", "drums", false, [("pattern", "beat-A")]),
    ];

    // recorded on the commit before the change with AMPLE_PIN_RECORD
    private static readonly Dictionary<string, string> Pinned = new(StringComparer.Ordinal)
    {
        ["bass"] = "1 16-bit mono E0D8C4F1AAF0B4C4, 4 float mono E4421647A89860BB",
        ["drums"] = "1 16-bit mono BFAF39B953333F94, 4 float mono E319F722B3A589FC",
        ["piano"] = "1 16-bit mono A9AF4CB205EE9C71, 4 float mono A24AE7C18C71DAF7",
        ["synth low pass"] = "1 16-bit mono 1D7BB76C4A7CA0CA, 4 float mono 52061D80BECBFDE9",
        ["synth pan curves"] = "1 16-bit stereo F59DDD7F7BF6A7B5, 4 float stereo ECBC42CC95C615D1",
        ["synth pan"] = "1 16-bit stereo 9678663CE5BC7048, 4 float stereo FC0993E5D23F9A20",
        ["synth"] = "1 16-bit mono 97B9AEDE2EBBAA98, 4 float mono DBBD0046EDA0CD7D",
    };

    public static TheoryData<string> Names()
    {
        TheoryData<string> data = [];
        foreach ((string name, _, _, _) in Cases) data.Add(name);
        return data;
    }

    private static async Task<string> HashAsync(string type, bool pan, (string Name, string Value)[] set, int ample)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        foreach ((string name, string value) in set) block.Parameters.Add(new Parameter(name, value, 0));
        object[] notes =
        [
            new { bar = 1, beat = 0, beats = 0.5, pitch = 48, velocity = 127, pan = pan ? -40 : 0 }, new { bar = 1, beat = 0, beats = 2, pitch = 52, velocity = 127 },
            new { bar = 1, beat = 0, beats = 2, pitch = 55, velocity = 127 }, new { bar = 1, beat = 2.5, beats = 0.5, pitch = 60, velocity = 70, pan = pan ? 60 : 0 },
            new { bar = 2, beat = 3, beats = 3, pitch = 36, velocity = 110 },
        ];
        Dictionary<string, byte[]> inputs = type == "drums" ? [] : new() { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate * 2, 1, 2, new HashSet<int> { 1, 2 }, inputs, 0, FloatEveryEffectTests.ProjectFolder.Value)
        {
            AmpleVersion = ample,
            FloatTakes = ample > 1,
            FloatAll = ample > 2,
        };
        byte[] take = (await BuiltInRenderers.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None)).First(o => o.Role == "audio").Data;
        Assert.Contains(take.AsSpan(44).ToArray(), b => b != 0);
        return $"{ample} {(FloatTake.Is(take) ? "float" : "16-bit")} {(ChannelAudio.IsStereo(take) ? "stereo" : "mono")} {Convert.ToHexString(SHA256.HashData(take))[..16]}";
    }

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Speed", "Slow")]
    public async Task An_instrument_gives_the_bytes_it_gave_with_arrays_in_between(string name)
    {
        (_, string type, bool pan, (string Name, string Value)[] set) = Cases.Single(c => c.Name == name);
        string got = await HashAsync(type, pan, set, 1) + ", " + await HashAsync(type, pan, set, 4);
        if (Environment.GetEnvironmentVariable("AMPLE_PIN_RECORD") is { Length: > 0 } record)
        {
            lock (Cases) File.AppendAllText(record, $"        [\"{name}\"] = \"{got}\",\n");
            return;
        }

        Assert.True(Pinned.ContainsKey(name), name + " is not pinned: " + got);
        Assert.Equal(Pinned[name], got);
    }

    [Fact]
    public void A_sum_is_written_as_it_was_encoded_from_arrays()
    {
        Random random = new(5);
        foreach (int length in new[] { 0, 1, 7, 5000 })
        {
            // the array of the sum may be longer than the take; loud enough for the soft knee and the clip
            long[] left = [.. Enumerable.Range(0, length + 3).Select(_ => random.NextInt64(-90_000, 90_000))], right = [.. left.Select(v => v / -3)];
            double[] dl = [.. left.Select(v => v * 1.00000123)], dr = [.. right.Select((v, i) => i % 5 == 0 ? -0.0 : v / 7.0)];
            foreach (bool stereo in new[] { false, true })
            {
                foreach (string limiter in new[] { "soft", "hard" })
                {
                    short[] Whole(long[] x) => [.. x.Take(length).Select(v => FixedAudio.Limit(v, limiter == "soft"))];
                    byte[] expected = stereo ? StereoWav.Encode(new StereoBuffer(Whole(left), Whole(right)), Rate) : Wav.Encode(Whole(left), Rate);
                    Assert.Equal(expected, InstrumentOut.Encode(left, stereo ? right : null, length, Rate, limiter, false));
                }

                static float[] Floats(IEnumerable<double> x) => [.. x.Select(v => (float)(v / 32768.0))];
                float[] LongFloats(long[] x) => [.. x.Take(length).Select(v => v / 32768f)];
                Assert.Equal(FloatTake.Encode(LongFloats(left), stereo ? LongFloats(right) : null, Rate), InstrumentOut.Encode(left, stereo ? right : null, length, Rate, "soft", true));
                Assert.Equal(FloatTake.Encode(Floats(dl.Take(length)), stereo ? Floats(dr.Take(length)) : null, Rate), InstrumentOut.Float(dl, stereo ? dr : null, length, Rate));
            }

            Assert.Equal(FloatTake.Encode(new float[length], null, Rate), InstrumentOut.Silence(length, Rate, true));
            Assert.Equal(Wav.Encode(new short[length], Rate), InstrumentOut.Silence(length, Rate, false));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_float_take_of_a_sum_allocates_only_itself(bool stereo)
    {
        double[] sum = new double[1_000_000];
        InstrumentOut.Float(sum, stereo ? sum : null, sum.Length, Rate);
        long before = GC.GetAllocatedBytesForCurrentThread();
        byte[] take = InstrumentOut.Float(sum, stereo ? sum : null, sum.Length, Rate);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // .NET counts what a thread allocates in pieces of 8 KB, so a few of those are no copy of the song
        Assert.True(allocated < take.Length + 65_536, $"{allocated} bytes allocated for a take of {take.Length}");   // before MEM-3: twice the take
    }
}
