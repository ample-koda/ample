using System.Buffers.Binary;
using System.Text;

namespace Ample.Playback.Host.Protocol;

/// <summary>What the host plays, in the form of an OPEN message.</summary>
/// <param name="Mode">The mode.</param>
/// <param name="Preview">The preview flag.</param>
/// <param name="Path">The file.</param>
/// <param name="Describe">Level 3: the title and the length only (a playlist scan).</param>
/// <param name="HostMode">Level 3: the player names no mode, the host's setting picks it.</param>
public sealed record OpenPayload(PlaybackMode Mode, bool Preview, string Path, bool Describe = false, bool HostMode = false);

/// <summary>A STATUS message.</summary>
/// <param name="State">0 buffering, 1 playing, 2 paused, 3 ended.</param>
/// <param name="Underruns">The frames that were asked for and were not there.</param>
/// <param name="Position">The next frame.</param>
public sealed record StatusPayload(byte State, long Underruns, long Position);

/// <summary>A PROGRESS message.</summary>
/// <param name="State">0 loading, 1 rendering, 2 playing, 3 seeking.</param>
/// <param name="Rendered">The frames from the start that are rendered and kept.</param>
/// <param name="Total">The frames of the song; 0 while it is not known (loading).</param>
/// <param name="ElapsedMs">The milliseconds since the plugin's HELLO.</param>
public sealed record ProgressPayload(byte State, long Rendered, long Total, long ElapsedMs);

/// <summary>Payload encoders and parsers (plan/vlc/PROTOCOL.md); a parser throws <see cref="WireException"/> on a short or inconsistent payload.</summary>
public static class Payloads
{
    /// <summary>HELLO and HELLO_OK.</summary>
    /// <param name="version">The version.</param>
    /// <param name="maxPayload">The largest payload this side takes.</param>
    /// <returns>The payload.</returns>
    public static byte[] Hello(ushort version, uint maxPayload)
    {
        byte[] b = new byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(b, version);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2), maxPayload);
        return b;
    }

    /// <summary>HELLO_OK of level 3: the HELLO fields and the host's prebuffer in milliseconds (<see cref="uint.MaxValue"/>: none).</summary>
    /// <param name="version">The level both sides speak.</param>
    /// <param name="maxPayload">The largest payload this side takes.</param>
    /// <param name="prebufferMs">The host's prebuffer setting, or null; only sent at level 3.</param>
    /// <returns>The payload.</returns>
    public static byte[] HelloOk(ushort version, uint maxPayload, uint? prebufferMs)
    {
        if (version < WireFormat.MetaLevel) return Hello(version, maxPayload);
        byte[] b = new byte[10];
        Hello(version, maxPayload).CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(6), prebufferMs ?? uint.MaxValue);
        return b;
    }

    /// <summary>Parses HELLO_OK: the prebuffer is null below level 3 or when the host has none.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The level, the payload limit and the prebuffer.</returns>
    public static (ushort Version, uint MaxPayload, uint? PrebufferMs) ParseHelloOk(ReadOnlySpan<byte> p)
    {
        (ushort version, uint max) = ParseHello(p);
        uint? prebuffer = version >= WireFormat.MetaLevel && p.Length >= 10 ? BinaryPrimitives.ReadUInt32LittleEndian(p[6..]) : null;
        return (version, max, prebuffer == uint.MaxValue ? null : prebuffer);
    }

    /// <summary>META: "key TAB value" lines; a tab or a line break inside a value becomes a space, a value is cut at 400 bytes.</summary>
    /// <param name="meta">The keys and values.</param>
    /// <returns>The payload.</returns>
    public static byte[] Meta(IReadOnlyList<KeyValuePair<string, string>> meta)
    {
        ArgumentNullException.ThrowIfNull(meta);
        StringBuilder text = new();
        foreach (KeyValuePair<string, string> kv in meta)
        {
            string value = kv.Value.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
            text.Append(kv.Key).Append('\t').Append(Encoding.UTF8.GetString(Clip(value, 400))).Append('\n');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    /// <summary>Parses META.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The keys and values, in order.</returns>
    public static IReadOnlyList<KeyValuePair<string, string>> ParseMeta(ReadOnlySpan<byte> p)
    {
        List<KeyValuePair<string, string>> list = [];
        foreach (string line in WireFormat.Utf8(p).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0) list.Add(new(line[..tab], line[(tab + 1)..]));
        }

        return list;
    }

    /// <summary>Parses HELLO or HELLO_OK.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The version and the payload limit.</returns>
    public static (ushort Version, uint MaxPayload) ParseHello(ReadOnlySpan<byte> p)
    {
        Need(p, 6);
        return (BinaryPrimitives.ReadUInt16LittleEndian(p), BinaryPrimitives.ReadUInt32LittleEndian(p[2..]));
    }

    /// <summary>OPEN.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="preview">The preview flag.</param>
    /// <param name="path">The file.</param>
    /// <returns>The payload.</returns>
    public static byte[] Open(PlaybackMode mode, bool preview, string path) => Open(mode, preview, path, describe: false, hostMode: false);

    /// <summary>OPEN with the level 3 flags.</summary>
    /// <param name="mode">The mode.</param>
    /// <param name="preview">The preview flag.</param>
    /// <param name="path">The file.</param>
    /// <param name="describe">The title and the length only.</param>
    /// <param name="hostMode">The host's setting picks the mode.</param>
    /// <returns>The payload.</returns>
    public static byte[] Open(PlaybackMode mode, bool preview, string path, bool describe, bool hostMode)
    {
        byte[] text = Encoding.UTF8.GetBytes(path);
        if (text.Length == 0 || text.Length > WireFormat.MaxPathBytes) throw new WireException(WireError.Protocol, "the path is empty or too long");
        byte[] b = new byte[4 + text.Length];
        b[0] = (byte)mode;
        b[1] = (byte)((preview ? 1 : 0) | (describe ? 2 : 0) | (hostMode ? 4 : 0));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(2), (ushort)text.Length);
        text.CopyTo(b, 4);
        return b;
    }

    /// <summary>Parses OPEN.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The request.</returns>
    public static OpenPayload ParseOpen(ReadOnlySpan<byte> p)
    {
        Need(p, 4);
        int length = BinaryPrimitives.ReadUInt16LittleEndian(p[2..]);
        if (p.Length != 4 + length) throw new WireException(WireError.Protocol, "the path length does not match the message");
        if (p[0] > (byte)PlaybackMode.Jam) throw new WireException(WireError.Protocol, $"unknown mode {p[0]}");
        string path = WireFormat.Utf8(p.Slice(4, length));
        if (path.Length == 0 || path.Contains('\0', StringComparison.Ordinal)) throw new WireException(WireError.Protocol, "bad path");
        return new OpenPayload((PlaybackMode)p[0], (p[1] & 1) != 0, path, (p[1] & 2) != 0, (p[1] & 4) != 0);
    }

    /// <summary>INFO.</summary>
    /// <param name="info">What was opened.</param>
    /// <returns>The payload.</returns>
    public static byte[] Info(PlaybackInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        byte[] title = Clip(info.Title, 1000), warnings = Clip(string.Join('\n', info.Warnings), 8000);
        byte[] b = new byte[4 + 2 + 8 + 1 + 1 + 2 + title.Length + 2 + warnings.Length];
        int o = 0;
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), (uint)info.SampleRate);
        o += 4;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), (ushort)info.Channels);
        o += 2;
        BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(o), (ulong)info.Frames);
        o += 8;
        b[o++] = (byte)info.Mode;
        b[o++] = (byte)(info.FloatSource ? 1 : 0);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), (ushort)title.Length);
        o += 2;
        title.CopyTo(b, o);
        o += title.Length;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(o), (ushort)warnings.Length);
        o += 2;
        warnings.CopyTo(b, o);
        return b;
    }

    /// <summary>Parses INFO.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>What was opened.</returns>
    public static PlaybackInfo ParseInfo(ReadOnlySpan<byte> p)
    {
        Need(p, 18);
        int rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(p);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(p[4..]);
        long frames = (long)BinaryPrimitives.ReadUInt64LittleEndian(p[6..]);
        PlaybackMode mode = (PlaybackMode)p[14];
        bool isFloat = (p[15] & 1) != 0;
        int titleLength = BinaryPrimitives.ReadUInt16LittleEndian(p[16..]);
        Need(p, 18 + titleLength + 2);
        string title = WireFormat.Utf8(p.Slice(18, titleLength));
        int warnLength = BinaryPrimitives.ReadUInt16LittleEndian(p[(18 + titleLength)..]);
        if (p.Length != 18 + titleLength + 2 + warnLength) throw new WireException(WireError.Protocol, "the info message has the wrong length");
        string warnings = WireFormat.Utf8(p.Slice(18 + titleLength + 2, warnLength));
        string[] list = warnings.Length == 0 ? [] : warnings.Split('\n');
        if (rate <= 0 || channels <= 0 || frames < 0) throw new WireException(WireError.Protocol, "the info message holds an impossible value");
        return new PlaybackInfo(rate, channels, frames, title, mode, isFloat, list);
    }

    /// <summary>SEEK.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The payload.</returns>
    public static byte[] Seek(long frame)
    {
        byte[] b = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(b, frame);
        return b;
    }

    /// <summary>Parses SEEK.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The frame.</returns>
    public static long ParseSeek(ReadOnlySpan<byte> p)
    {
        if (p.Length != 8) throw new WireException(WireError.Protocol, "a seek holds 8 bytes");
        long frame = BinaryPrimitives.ReadInt64LittleEndian(p);
        if (frame < 0) throw new WireException(WireError.Protocol, "a negative frame");
        return frame;
    }

    /// <summary>PULL_REQUEST.</summary>
    /// <param name="frames">The frames granted.</param>
    /// <returns>The payload.</returns>
    public static byte[] PullRequest(uint frames)
    {
        byte[] b = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(b, frames);
        return b;
    }

    /// <summary>Parses PULL_REQUEST.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The frames.</returns>
    public static uint ParsePullRequest(ReadOnlySpan<byte> p)
    {
        if (p.Length != 4) throw new WireException(WireError.Protocol, "a pull request holds 4 bytes");
        return BinaryPrimitives.ReadUInt32LittleEndian(p);
    }

    /// <summary>PCM.</summary>
    /// <param name="startFrame">The first frame.</param>
    /// <param name="interleaved">L, R, L, R...</param>
    /// <returns>The payload.</returns>
    public static byte[] Pcm(long startFrame, ReadOnlySpan<float> interleaved)
    {
        if ((interleaved.Length & 1) != 0) throw new WireException(WireError.Protocol, "an odd number of samples");
        byte[] b = new byte[12 + (interleaved.Length * 4)];
        BinaryPrimitives.WriteInt64LittleEndian(b, startFrame);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8), (uint)(interleaved.Length / 2));
        for (int i = 0; i < interleaved.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(b.AsSpan(12 + (i * 4)), interleaved[i]);
        return b;
    }

    /// <summary>Parses PCM.</summary>
    /// <param name="p">The payload.</param>
    /// <param name="interleaved">Gets the samples.</param>
    /// <returns>The first frame.</returns>
    public static long ParsePcm(ReadOnlySpan<byte> p, out float[] interleaved)
    {
        Need(p, 12);
        long start = BinaryPrimitives.ReadInt64LittleEndian(p);
        uint frames = BinaryPrimitives.ReadUInt32LittleEndian(p[8..]);
        if (start < 0 || (long)p.Length != 12 + (8L * frames)) throw new WireException(WireError.Protocol, "the pcm message has the wrong length");
        interleaved = new float[frames * 2];
        for (int i = 0; i < interleaved.Length; i++) interleaved[i] = BinaryPrimitives.ReadSingleLittleEndian(p[(12 + (i * 4))..]);
        return start;
    }

    /// <summary>STATUS.</summary>
    /// <param name="status">The state.</param>
    /// <returns>The payload.</returns>
    public static byte[] Status(StatusPayload status)
    {
        ArgumentNullException.ThrowIfNull(status);
        byte[] b = new byte[17];
        b[0] = status.State;
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(1), status.Underruns);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(9), status.Position);
        return b;
    }

    /// <summary>Parses STATUS.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The state.</returns>
    public static StatusPayload ParseStatus(ReadOnlySpan<byte> p)
    {
        if (p.Length != 17) throw new WireException(WireError.Protocol, "a status holds 17 bytes");
        return new StatusPayload(p[0], BinaryPrimitives.ReadInt64LittleEndian(p[1..]), BinaryPrimitives.ReadInt64LittleEndian(p[9..]));
    }

    /// <summary>PROGRESS.</summary>
    /// <param name="progress">The state.</param>
    /// <returns>The payload.</returns>
    public static byte[] Progress(ProgressPayload progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        byte[] b = new byte[25];
        b[0] = progress.State;
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(1), progress.Rendered);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(9), progress.Total);
        BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(17), progress.ElapsedMs);
        return b;
    }

    /// <summary>Parses PROGRESS.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The state.</returns>
    public static ProgressPayload ParseProgress(ReadOnlySpan<byte> p)
    {
        if (p.Length != 25) throw new WireException(WireError.Protocol, "a progress message holds 25 bytes");
        if (p[0] > 3) throw new WireException(WireError.Protocol, $"unknown progress state {p[0]}");
        return new ProgressPayload(p[0], BinaryPrimitives.ReadInt64LittleEndian(p[1..]), BinaryPrimitives.ReadInt64LittleEndian(p[9..]), BinaryPrimitives.ReadInt64LittleEndian(p[17..]));
    }

    /// <summary>Works out what PROGRESS says for a session.</summary>
    /// <param name="session">The open session, or null while the song is still opening.</param>
    /// <param name="elapsedMs">The milliseconds since the HELLO.</param>
    /// <returns>The state to send.</returns>
    public static ProgressPayload ProgressOf(PlaybackSession? session, long elapsedMs)
    {
        if (session is null) return new ProgressPayload(0, 0, 0, elapsedMs);
        long total = session.Length > 0 ? session.Length : session.Info.Frames;   // the real end once it is known
        if (session.RenderedFrames is not { } rendered) return new ProgressPayload(2, session.Position, total, elapsedMs);
        long position = session.Position;
        // below what is kept a read is answered from memory; at or past it the player waits for the renderer
        byte state = rendered >= total || position < rendered ? (byte)2 : position > 0 ? (byte)3 : (byte)1;
        return new ProgressPayload(state, rendered, total, elapsedMs);
    }

    /// <summary>ERROR.</summary>
    /// <param name="code">The code.</param>
    /// <param name="text">What happened.</param>
    /// <returns>The payload.</returns>
    public static byte[] Error(WireError code, string text)
    {
        byte[] t = Clip(text, 4000);
        byte[] b = new byte[6 + t.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)code);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(4), (ushort)t.Length);
        t.CopyTo(b, 6);
        return b;
    }

    /// <summary>Parses ERROR.</summary>
    /// <param name="p">The payload.</param>
    /// <returns>The code and the text.</returns>
    public static (WireError Code, string Text) ParseError(ReadOnlySpan<byte> p)
    {
        Need(p, 6);
        int length = BinaryPrimitives.ReadUInt16LittleEndian(p[4..]);
        if (p.Length != 6 + length) throw new WireException(WireError.Protocol, "the error message has the wrong length");
        return ((WireError)BinaryPrimitives.ReadUInt32LittleEndian(p), WireFormat.Utf8(p.Slice(6, length)));
    }

    // cuts at a character boundary, never inside a multi-byte one
    private static byte[] Clip(string text, int maxBytes)
    {
        byte[] all = Encoding.UTF8.GetBytes(text ?? string.Empty);
        if (all.Length <= maxBytes) return all;
        int n = maxBytes;
        while (n > 0 && (all[n] & 0xC0) == 0x80) n--;
        return all[..n];
    }

    private static void Need(ReadOnlySpan<byte> p, int length)
    {
        if (p.Length < length) throw new WireException(WireError.Protocol, "the message is too short");
    }
}
