using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Instruments;
using Ample.Audio.IO;

namespace Ample.Core.Tests.Instruments;

/// <summary>The limits of the Ogg Vorbis reader of SF3 samples (finding 162): a header may not ask for more than its bytes hold, and every bad stream is a refusal.</summary>
public sealed class OggVorbisLimitTests
{
    private const int MaxFrames = 64 * 1024 * 1024;

    private static byte[] Tone => Convert.FromBase64String(Sf2FeatureTests.Tone);

    [Fact]
    public void A_real_stream_gives_the_samples_it_gave_before_the_check()
    {
        short[] frames = OggVorbis.Decode(Tone, MaxFrames)!;
        byte[] bytes = new byte[frames.Length * 2];
        for (int i = 0; i < frames.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), frames[i]);
        Assert.Equal("5513 d2959ecbcd52949c01e18f365309b511c0a89be8c5077fe87482a4e368bf6456", frames.Length + " " + Convert.ToHexStringLower(SHA256.HashData(bytes)));
    }

    public static TheoryData<string> Hostile => new(Setups.Keys);

    private static readonly Dictionary<string, Action<BitWriter>> Setups = new()
    {
        // 16 million entries in one run, each with 64 values
        ["one huge book"] = w => Books(w, 1, b => Book(b, 0xFFFFFF, 64, values: true)),
        // each book is modest, together they are not
        ["many books"] = w => Books(w, 200, b => Book(b, 60000, 1, values: false)),
        ["values that overflow"] = w => Books(w, 1, b => Book(b, 40000, 65535, values: true)),
        // the lengths stop after the first one: the decoder kept reading runs of nothing
        ["runs of nothing"] = w => Books(w, 1, b => { Head(b, 1000, 1); b.Put(1, 1); b.Put(0, 5); }),
        // the table of a residue is made from its class book: 2 to the 19th rows of 19 numbers, for each of 64 residues
        ["many decode maps"] = w =>
        {
            Books(w, 1, b => Book(b, 1 << 19, 19, values: false));
            w.Put(0, 6 + 16);   // one time domain transform
            w.Put(0, 6 + 16);   // one floor, of kind 0
            w.Put(0, 8 + 16 + 16 + 6 + 8 + 4 + 8);
            w.Put(63, 6);
            for (int i = 0; i < 64; i++)
            {
                w.Put(0, 16);
                w.Put(0, 24 + 24 + 24);
                w.Put(1, 6);
                w.Put(0, 8 + 4 + 4);
            }
        },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void A_header_that_asks_for_too_much_is_refused_before_anything_is_reserved(string name)
    {
        BitWriter setup = Header(5);
        Setups[name](setup);
        AssertRefusedCheaply(Stream(Identification(1), Comments(0), setup.ToArray()));
    }

    [Theory]
    [InlineData(0x7FFFFFF0)]
    [InlineData(-1)]
    public void A_comment_that_says_it_is_huge_is_refused(int length) => AssertRefusedCheaply(Stream(Identification(1), Comments(length), Header(5).ToArray()));

    [Fact]
    public void A_stream_of_255_channels_is_refused() => AssertRefusedCheaply(Stream(Identification(255), Comments(0), Header(5).ToArray()));

    [Theory]
    [InlineData(1)]
    [InlineData(4000)]
    [InlineData(5000)]
    public void A_last_position_before_the_last_block_ends_the_sound_there(long end)
    {
        // NVorbis never came back from this; three samples of a well known General MIDI font have it
        byte[] ogg = Tone;
        int last = ogg.AsSpan().LastIndexOf("OggS"u8);
        BinaryPrimitives.WriteInt64LittleEndian(ogg.AsSpan(last + 6), end);
        SealPage(ogg.AsSpan(last));
        short[] whole = OggVorbis.Decode(Tone, MaxFrames)!;
        short[]? frames = Limited(() => OggVorbis.Decode(ogg, MaxFrames));
        Assert.NotNull(frames);
        Assert.InRange(frames.Length, 0, whole.Length - 1);
        Assert.Equal(whole[..frames.Length], frames);
    }

    [Fact]
    public void The_compressed_samples_of_a_font_share_one_limit()
    {
        Sf2Bank bank = Font();
        int length = bank.ReadSampleData(0).Length;
        Assert.Equal(length, bank.ReadSampleData(1).Length);   // room for both by default

        bank = Font();
        bank.MaxDecodedFrames = length + 10;
        Assert.Equal(length, bank.ReadSampleData(0).Length);
        Assert.Contains("AMP5311", Assert.Throws<Sf2FormatException>(() => bank.ReadSampleData(1)).Message, StringComparison.Ordinal);
        Assert.Equal(length, bank.ReadSampleData(0).Length);   // what was decoded stays
    }

    private static Sf2Bank Font()
    {
        byte[] font = Sf2Fixture.Build([("tone", 0, (100u, 5000u), 60)], [("i", [new Sf2Fixture.Zone((Sf2Fixture.SampleId, 0))])],
            [("Lead", 5, 0, [new Sf2Fixture.Zone((Sf2Fixture.Instrument, 0))])], ogg: Tone);
        Sf2Bank bank = Sf2Reader.Read(font);
        Sf2Sample first = bank.Samples[0];
        bank.Samples.Add(new Sf2Sample { Type = first.Type, ByteStart = first.ByteStart, ByteEnd = first.ByteEnd, Rate = first.Rate, LaidOut = false });
        return bank;
    }

    private static void AssertRefusedCheaply(byte[] ogg)
    {
        long before = 0, after = 0;
        short[]? frames = Limited(() =>
        {
            before = GC.GetAllocatedBytesForCurrentThread();
            short[]? made = OggVorbis.Decode(ogg, MaxFrames);
            after = GC.GetAllocatedBytesForCurrentThread();
            return made;
        });
        Assert.Null(frames);
        Assert.InRange(after - before, 0, 4 * 1024 * 1024);
    }

    // on a thread of its own, so a decoder that never comes back fails the test instead of holding the run
    private static short[]? Limited(Func<short[]?> decode)
    {
        short[]? frames = null;
        Exception? raised = null;
        Thread thread = new(() =>
        {
            try { frames = decode(); }
            catch (Exception ex) { raised = ex; }
        })
        { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "the decoder did not come back");
        Assert.Null(raised);
        return frames;
    }

    private static void Books(BitWriter w, int count, Action<BitWriter> book)
    {
        w.Put(count - 1, 8);
        for (int i = 0; i < count; i++) book(w);
    }

    private static void Head(BitWriter w, int entries, int dimensions)
    {
        w.Put(0x564342, 24);
        w.Put(dimensions, 16);
        w.Put(entries, 24);
    }

    // a book whose code words all have the same length, written as one run
    private static void Book(BitWriter w, int entries, int dimensions, bool values)
    {
        Head(w, entries, dimensions);
        int bits = 32 - int.LeadingZeroCount(entries);
        w.Put(1, 1);
        w.Put(bits - 1, 5);
        w.Put(entries, bits);
        w.Put(values ? 1 : 0, 4);
        if (values) w.Put(0, 32 + 32 + 4 + 1 + 64);
    }

    private static BitWriter Header(int kind)
    {
        BitWriter w = new();
        w.Put(kind, 8);
        foreach (byte c in "vorbis"u8) w.Put(c, 8);
        return w;
    }

    private static byte[] Identification(int channels)
    {
        BitWriter w = Header(1);
        w.Put(0, 32);
        w.Put(channels, 8);
        w.Put(44100, 32);
        w.Put(0, 96);
        w.Put(8, 4);
        w.Put(11, 4);
        w.Put(1, 8);
        return w.ToArray();
    }

    private static byte[] Comments(int length)
    {
        BitWriter w = Header(3);
        w.Put(length, 32);
        w.Put(0, 32);
        w.Put(1, 8);
        return w.ToArray();
    }

    // one packet a page; a packet of these tests fits in one
    private static byte[] Stream(params byte[][] packets)
    {
        using MemoryStream file = new();
        for (int i = 0; i < packets.Length; i++)
        {
            byte[] packet = packets[i];
            int segments = (packet.Length / 255) + 1;
            byte[] page = new byte[27 + segments + packet.Length];
            Encoding.ASCII.GetBytes("OggS").CopyTo(page, 0);
            page[5] = (byte)(i == 0 ? 2 : 0);
            page[14] = 7;
            page[18] = (byte)i;
            page[26] = (byte)segments;
            page.AsSpan(27, segments - 1).Fill(255);
            page[26 + segments] = (byte)(packet.Length % 255);
            packet.CopyTo(page, 27 + segments);
            SealPage(page);
            file.Write(page);
        }

        return file.ToArray();
    }

    private static void SealPage(Span<byte> page)
    {
        page.Slice(22, 4).Clear();
        uint crc = 0;
        foreach (byte b in page)
        {
            crc ^= (uint)b << 24;
            for (int i = 0; i < 8; i++) crc = (crc & 0x80000000) != 0 ? (crc << 1) ^ 0x04c11db7 : crc << 1;
        }

        BinaryPrimitives.WriteUInt32LittleEndian(page[22..], crc);
    }

    private sealed class BitWriter
    {
        private readonly List<byte> bytes = [];
        private int used;

        public void Put(int value, int count)
        {
            for (int i = 0; i < count; i++, used++)
            {
                if (used % 8 == 0) bytes.Add(0);
                if (i < 32 && ((value >> i) & 1) != 0) bytes[^1] |= (byte)(1 << (used % 8));
            }
        }

        public byte[] ToArray() => [.. bytes];
    }
}
