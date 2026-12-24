using Ample.Playback.Host.Protocol;

namespace Ample.Playback.Host.Tests;

/// <summary>The byte fixtures of plan/vlc/PROTOCOL.md; native/vlc/tests/native_test.c holds the same strings.</summary>
public class WireFormatTests
{
    public const string Play = "414D505601000500" + "00000000" + "0100000000000000";
    public const string Hello = "414D505601000100" + "06000000" + "0000000000000000" + "010000001000";
    public const string Open = "414D505601000300" + "0C000000" + "0100000000000000" + "02000800" + "612E616D706C6574";
    public const string Seek = "414D505601000700" + "08000000" + "0300000000000000" + "44AC000000000000";
    public const string Pull = "414D505601000800" + "04000000" + "0300000000000000" + "00100000";
    public const string Pcm = "414D505601000900" + "14000000" + "0300000000000000" + "0400000000000000" + "01000000" + "0000803F000080BF";
    public const string Error = "414D505601000C00" + "08000000" + "0000000000000000" + "030000000200" + "6E6F";
    public const string Status = "414D505601000A00" + "11000000" + "0000000000000000" + "01" + "0200000000000000" + "0300000000000000";
    public const string Info = "414D505601000400" + "15000000" + "0000000000000000" + "44AC0000" + "0200" + "8858010000000000" + "02" + "01" + "0100" + "74" + "0000";

    [Fact]
    public void Play_has_the_documented_bytes()
    {
        Assert.Equal(Play, Convert.ToHexString(WireFormat.Encode(MessageType.Play, 1, [])));
    }

    [Fact]
    public void Every_message_encodes_to_its_fixture()
    {
        Assert.Equal(Hello, Convert.ToHexString(WireFormat.Encode(MessageType.Hello, 0, Payloads.Hello(1, 1 << 20))));
        Assert.Equal(Open, Convert.ToHexString(WireFormat.Encode(MessageType.Open, 1, Payloads.Open(PlaybackMode.Dynamic, false, "a.amplet"))));
        Assert.Equal(Seek, Convert.ToHexString(WireFormat.Encode(MessageType.Seek, 3, Payloads.Seek(44100))));
        Assert.Equal(Pull, Convert.ToHexString(WireFormat.Encode(MessageType.PullRequest, 3, Payloads.PullRequest(4096))));
        Assert.Equal(Pcm, Convert.ToHexString(WireFormat.Encode(MessageType.Pcm, 3, Payloads.Pcm(4, [1f, -1f]))));
        Assert.Equal(Error, Convert.ToHexString(WireFormat.Encode(MessageType.Error, 0, Payloads.Error(WireError.OpenFailed, "no"))));
        Assert.Equal(Status, Convert.ToHexString(WireFormat.Encode(MessageType.Status, 0, Payloads.Status(new StatusPayload(1, 2, 3)))));
        PlaybackInfo info = new(44100, 2, 88200, "t", PlaybackMode.Dynamic, true, []);
        Assert.Equal(Info, Convert.ToHexString(WireFormat.Encode(MessageType.Info, 0, Payloads.Info(info))));
    }

    [Fact]
    public void Every_fixture_parses_back()
    {
        Assert.Equal((ushort)1, Payloads.ParseHello(Payload(Hello)).Version);
        OpenPayload open = Payloads.ParseOpen(Payload(Open));
        Assert.Equal((PlaybackMode.Dynamic, false, "a.amplet"), (open.Mode, open.Preview, open.Path));
        Assert.Equal(44100, Payloads.ParseSeek(Payload(Seek)));
        Assert.Equal(4096u, Payloads.ParsePullRequest(Payload(Pull)));
        Assert.Equal(4, Payloads.ParsePcm(Payload(Pcm), out float[] samples));
        Assert.Equal([1f, -1f], samples);
        Assert.Equal((WireError.OpenFailed, "no"), Payloads.ParseError(Payload(Error)));
        Assert.Equal(new StatusPayload(1, 2, 3), Payloads.ParseStatus(Payload(Status)));
        PlaybackInfo info = Payloads.ParseInfo(Payload(Info));
        Assert.Equal((44100, 2, 88200L, "t", PlaybackMode.Dynamic, true), (info.SampleRate, info.Channels, info.Frames, info.Title, info.Mode, info.FloatSource));
    }

    [Fact]
    public async Task A_frame_round_trips_through_a_stream()
    {
        using MemoryStream stream = new();
        await WireFormat.WriteAsync(stream, MessageType.Pcm, 9, Payloads.Pcm(7, [0.5f, 0.25f]), CancellationToken.None);
        stream.Position = 0;
        Frame? frame = await WireFormat.ReadAsync(stream, CancellationToken.None);
        Assert.Equal((MessageType.Pcm, 9UL), (frame!.Type, frame.Generation));
        Assert.Equal(7, Payloads.ParsePcm(frame.Payload, out float[] samples));
        Assert.Equal([0.5f, 0.25f], samples);
        Assert.Null(await WireFormat.ReadAsync(stream, CancellationToken.None));   // a clean end before a header is null, not an error
    }

    public const string Progress = "414D505601000F00" + "19000000" + "0300000000000000" + "01" + "0010000000000000" + "0020000000000000" + "B80B000000000000";

    [Fact]
    public void Progress_has_the_documented_bytes_and_parses_back()
    {
        ProgressPayload progress = new(1, 4096, 8192, 3000);
        Assert.Equal(Progress, Convert.ToHexString(WireFormat.Encode(MessageType.Progress, 3, Payloads.Progress(progress))));
        Assert.Equal(progress, Payloads.ParseProgress(Payload(Progress)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("01")]
    public void A_short_progress_or_one_with_an_unknown_state_is_refused(string hex)
    {
        Assert.Throws<WireException>(() => Payloads.ParseProgress(Convert.FromHexString(hex)));
        byte[] bad = Payloads.Progress(new ProgressPayload(1, 0, 0, 0));
        bad[0] = 4;
        Assert.Throws<WireException>(() => Payloads.ParseProgress(bad));
    }

    [Fact]
    public void The_progress_header_is_a_version_1_frame_so_a_reader_of_version_1_frames_reads_it()
    {
        (MessageType type, ulong generation, int length) = WireFormat.DecodeHeader(Convert.FromHexString(Progress));
        Assert.Equal((MessageType.Progress, 3UL, 25), (type, generation, length));
    }

    [Fact]
    public void A_bad_magic_is_refused()
    {
        byte[] bytes = Convert.FromHexString(Play);
        bytes[0] = (byte)'X';
        Assert.Equal(WireError.Protocol, Assert.Throws<WireException>(() => WireFormat.DecodeHeader(bytes)).Code);
    }

    [Fact]
    public void Another_version_is_refused_with_the_version_code()
    {
        byte[] bytes = Convert.FromHexString(Play);
        bytes[4] = 2;
        Assert.Equal(WireError.Version, Assert.Throws<WireException>(() => WireFormat.DecodeHeader(bytes)).Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(17)]
    [InlineData(500)]
    public void An_unknown_type_is_refused(int type)
    {
        byte[] bytes = Convert.FromHexString(Play);
        bytes[6] = (byte)(type & 0xFF);
        bytes[7] = (byte)(type >> 8);
        Assert.Equal(WireError.Protocol, Assert.Throws<WireException>(() => WireFormat.DecodeHeader(bytes)).Code);
    }

    [Fact]
    public void A_payload_over_the_cap_is_refused_before_it_is_read()
    {
        byte[] bytes = Convert.FromHexString(Play);
        BitConverter.GetBytes((uint)WireFormat.MaxPayload + 1).CopyTo(bytes, 8);
        Assert.Equal(WireError.Protocol, Assert.Throws<WireException>(() => WireFormat.DecodeHeader(bytes)).Code);
        Assert.Throws<WireException>(() => WireFormat.Encode(MessageType.Pcm, 0, new byte[WireFormat.MaxPayload + 1]));
    }

    [Fact]
    public async Task A_stream_that_ends_inside_a_message_is_an_error()
    {
        byte[] whole = Convert.FromHexString(Pull);
        using MemoryStream inHeader = new(whole[..10]);
        await Assert.ThrowsAsync<WireException>(() => WireFormat.ReadAsync(inHeader, CancellationToken.None));
        using MemoryStream inPayload = new(whole[..^1]);
        await Assert.ThrowsAsync<WireException>(() => WireFormat.ReadAsync(inPayload, CancellationToken.None));
    }

    [Fact]
    public async Task A_message_that_arrives_in_single_bytes_is_read_whole()
    {
        using OneByteStream stream = new(Convert.FromHexString(Seek));
        Frame? frame = await WireFormat.ReadAsync(stream, CancellationToken.None);
        Assert.Equal(44100, Payloads.ParseSeek(frame!.Payload));
    }

    [Theory]
    [InlineData("")]
    [InlineData("00")]
    public void A_short_or_empty_payload_is_refused(string hex)
    {
        byte[] p = Convert.FromHexString(hex);
        Assert.Throws<WireException>(() => Payloads.ParseHello(p));
        Assert.Throws<WireException>(() => Payloads.ParseOpen(p));
        Assert.Throws<WireException>(() => Payloads.ParseInfo(p));
        Assert.Throws<WireException>(() => Payloads.ParseSeek(p));
        Assert.Throws<WireException>(() => Payloads.ParsePullRequest(p));
        Assert.Throws<WireException>(() => Payloads.ParsePcm(p, out _));
        Assert.Throws<WireException>(() => Payloads.ParseStatus(p));
        Assert.Throws<WireException>(() => Payloads.ParseError(p));
    }

    [Fact]
    public void Lengths_that_do_not_match_the_message_are_refused()
    {
        byte[] open = Payload(Open);
        Assert.Throws<WireException>(() => Payloads.ParseOpen(open.AsSpan(0, open.Length - 1)));
        byte[] pcm = Payload(Pcm);
        Assert.Throws<WireException>(() => Payloads.ParsePcm(pcm.AsSpan(0, pcm.Length - 4), out _));
        byte[] hugeCount = (byte[])pcm.Clone();
        BitConverter.GetBytes(uint.MaxValue).CopyTo(hugeCount, 8);
        Assert.Throws<WireException>(() => Payloads.ParsePcm(hugeCount, out _));   // a count that would allocate gigabytes is checked against the bytes
    }

    [Fact]
    public void A_negative_frame_a_bad_mode_and_a_null_path_are_refused()
    {
        Assert.Throws<WireException>(() => Payloads.ParseSeek(BitConverter.GetBytes(-1L)));
        byte[] open = Payload(Open);
        open[0] = 9;
        Assert.Throws<WireException>(() => Payloads.ParseOpen(open));
        Assert.Throws<WireException>(() => Payloads.Open(PlaybackMode.Exact, false, string.Empty));
        Assert.Throws<WireException>(() => Payloads.Open(PlaybackMode.Exact, false, new string('a', WireFormat.MaxPathBytes + 1)));
        byte[] nul = Payloads.Open(PlaybackMode.Exact, false, "a\0b");
        Assert.Throws<WireException>(() => Payloads.ParseOpen(nul));
    }

    [Fact]
    public void A_long_title_is_cut_on_a_character_boundary()
    {
        PlaybackInfo info = new(44100, 2, 1, new string('é', 2000), PlaybackMode.Exact, false, ["one", "two"]);
        PlaybackInfo back = Payloads.ParseInfo(Payloads.Info(info));
        Assert.True(back.Title.Length is > 0 and <= 500);
        Assert.All(back.Title, c => Assert.Equal('é', c));
        Assert.Equal(["one", "two"], back.Warnings);
    }

    private static byte[] Payload(string frameHex) => Convert.FromHexString(frameHex)[WireFormat.HeaderSize..];

    private sealed class OneByteStream(byte[] data) : Stream
    {
        private int at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => at; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (at >= data.Length || count == 0) return 0;
            buffer[offset] = data[at++];
            return 1;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
