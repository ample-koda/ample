using System.Buffers.Binary;
using System.Text;

namespace Ample.Playback.Host.Protocol;

/// <summary>The message types (plan/vlc/PROTOCOL.md).</summary>
public enum MessageType : ushort
{
    /// <summary>Plugin greeting.</summary>
    Hello = 1,

    /// <summary>Host answer.</summary>
    HelloOk = 2,

    /// <summary>Open a file.</summary>
    Open = 3,

    /// <summary>What the host opened.</summary>
    Info = 4,

    /// <summary>Start or resume.</summary>
    Play = 5,

    /// <summary>Pause.</summary>
    Pause = 6,

    /// <summary>Move to a frame.</summary>
    Seek = 7,

    /// <summary>Grant frames.</summary>
    PullRequest = 8,

    /// <summary>Frames.</summary>
    Pcm = 9,

    /// <summary>State.</summary>
    Status = 10,

    /// <summary>End of the place.</summary>
    End = 11,

    /// <summary>Failure.</summary>
    Error = 12,

    /// <summary>Stop a pending open or all rendering.</summary>
    Cancel = 13,

    /// <summary>Close.</summary>
    Bye = 14,

    /// <summary>How far the start of a song is (host to a plugin that announced version 2 in its HELLO).</summary>
    Progress = 15,

    /// <summary>What a player may show about the song, before INFO (host to a plugin that announced level 3).</summary>
    Meta = 16,
}

/// <summary>The error codes of an ERROR message.</summary>
public enum WireError : uint
{
    /// <summary>No error.</summary>
    None = 0,

    /// <summary>A message the host cannot take here.</summary>
    Protocol = 1,

    /// <summary>Another protocol version.</summary>
    Version = 2,

    /// <summary>The file could not be opened.</summary>
    OpenFailed = 3,

    /// <summary>A mode or option this host does not play.</summary>
    UnsupportedMode = 4,

    /// <summary>The package is not valid.</summary>
    InvalidPackage = 5,

    /// <summary>Took too long.</summary>
    Timeout = 6,

    /// <summary>A failure inside the host.</summary>
    Internal = 7,

    /// <summary>A plugin program that is not trusted.</summary>
    UntrustedPlugin = 8,

    /// <summary>Cancelled by the plugin.</summary>
    Cancelled = 9,
}

/// <summary>A malformed or refused message.</summary>
public sealed class WireException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="WireException"/> class.</summary>
    /// <param name="code">The code to report.</param>
    /// <param name="message">What is wrong.</param>
    public WireException(WireError code, string message)
        : base(message) => Code = code;

    /// <summary>Gets the code.</summary>
    public WireError Code { get; }
}

/// <summary>One message.</summary>
/// <param name="Type">The type.</param>
/// <param name="Generation">The place it belongs to.</param>
/// <param name="Payload">The payload.</param>
public sealed record Frame(MessageType Type, ulong Generation, byte[] Payload);

/// <summary>Encoding and decoding of frames.</summary>
public static class WireFormat
{
    /// <summary>The protocol version.</summary>
    public const ushort Version = 1;

    /// <summary>The newest feature level: the one in HELLO and HELLO_OK that adds PROGRESS. The frame header keeps <see cref="Version"/>.</summary>
    public const ushort ProgressLevel = 2;

    /// <summary>The feature level that adds META, the describe-only OPEN, the host's mode for a player that names none, and the host's prebuffer in HELLO_OK.</summary>
    public const ushort MetaLevel = 3;

    /// <summary>The newest feature level this side speaks.</summary>
    public const ushort NewestLevel = MetaLevel;

    /// <summary>The header size in bytes.</summary>
    public const int HeaderSize = 20;

    /// <summary>The largest payload.</summary>
    public const int MaxPayload = 1 << 20;

    /// <summary>The longest path in an OPEN message, in bytes.</summary>
    public const int MaxPathBytes = 32768;

    private static ReadOnlySpan<byte> Magic => "AMPV"u8;

    /// <summary>Makes the bytes of a frame.</summary>
    /// <param name="type">The type.</param>
    /// <param name="generation">The place.</param>
    /// <param name="payload">The payload.</param>
    /// <returns>Header and payload.</returns>
    public static byte[] Encode(MessageType type, ulong generation, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > MaxPayload) throw new WireException(WireError.Protocol, "payload too long");
        byte[] buffer = new byte[HeaderSize + payload.Length];
        Magic.CopyTo(buffer);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(4), Version);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(6), (ushort)type);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8), (uint)payload.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(12), generation);
        payload.CopyTo(buffer.AsSpan(HeaderSize));
        return buffer;
    }

    /// <summary>Reads a header, refusing a bad magic, another version, an unknown type or a payload over the cap.</summary>
    /// <param name="header">The 20 bytes.</param>
    /// <param name="maxPayload">The cap.</param>
    /// <returns>The type, the generation and the payload length.</returns>
    public static (MessageType Type, ulong Generation, int Length) DecodeHeader(ReadOnlySpan<byte> header, int maxPayload = MaxPayload)
    {
        if (header.Length < HeaderSize) throw new WireException(WireError.Protocol, "short header");
        if (!header[..4].SequenceEqual(Magic)) throw new WireException(WireError.Protocol, "bad magic");
        ushort version = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
        if (version != Version) throw new WireException(WireError.Version, $"protocol version {version}, this side speaks {Version}");
        ushort type = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
        if (type is < (ushort)MessageType.Hello or > (ushort)MessageType.Meta) throw new WireException(WireError.Protocol, $"unknown message type {type}");
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        if (length > (uint)maxPayload) throw new WireException(WireError.Protocol, $"payload of {length} bytes is over the limit");
        return ((MessageType)type, BinaryPrimitives.ReadUInt64LittleEndian(header[12..]), (int)length);
    }

    /// <summary>Reads one frame.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="token">Stops the wait.</param>
    /// <param name="maxPayload">The cap.</param>
    /// <returns>The frame, or null when the stream ended before the first byte of a header.</returns>
    public static async Task<Frame?> ReadAsync(Stream stream, CancellationToken token, int maxPayload = MaxPayload)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] header = new byte[HeaderSize];
        if (!await ReadExactAsync(stream, header, allowEofAtStart: true, token).ConfigureAwait(false)) return null;
        (MessageType type, ulong generation, int length) = DecodeHeader(header, maxPayload);
        byte[] payload = new byte[length];
        if (length > 0 && !await ReadExactAsync(stream, payload, allowEofAtStart: false, token).ConfigureAwait(false)) return null;
        return new Frame(type, generation, payload);
    }

    /// <summary>Writes one frame in one call.</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="type">The type.</param>
    /// <param name="generation">The place.</param>
    /// <param name="payload">The payload.</param>
    /// <param name="token">Stops the write.</param>
    /// <returns>A task.</returns>
    public static async Task WriteAsync(Stream stream, MessageType type, ulong generation, byte[] payload, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(stream);
        byte[] bytes = Encode(type, generation, payload);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
        await stream.FlushAsync(token).ConfigureAwait(false);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, bool allowEofAtStart, CancellationToken token)
    {
        int done = 0;
        while (done < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(done), token).ConfigureAwait(false);
            if (n == 0)
            {
                if (done == 0 && allowEofAtStart) return false;
                throw new WireException(WireError.Protocol, "the stream ended inside a message");
            }

            done += n;
        }

        return true;
    }

    internal static string Utf8(ReadOnlySpan<byte> bytes) => Encoding.UTF8.GetString(bytes);
}
