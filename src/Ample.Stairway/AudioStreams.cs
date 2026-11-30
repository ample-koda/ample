using System.IO;
using NAudio.Wave;

namespace Ample.Stairway;

/// <summary>A read-only view that leaves the take stream alive when the WAV reader closes.</summary>
internal sealed class LeaveOpenStream(Stream inner) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Serializes the audio callback and UI seeks through the same WAV reader lock.</summary>
internal sealed class SynchronizedWaveStream(WaveStream inner, object gate) : WaveStream
{
    public override WaveFormat WaveFormat => inner.WaveFormat;
    public override long Length { get { lock (gate) return inner.Length; } }
    public override long Position
    {
        get { lock (gate) return inner.Position; }
        set { lock (gate) inner.Position = value; }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (gate) return inner.Read(buffer, offset, count);
    }
}