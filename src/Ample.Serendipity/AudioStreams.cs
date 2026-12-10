using System.IO;
using NAudio.Wave;

namespace Ample.Serendipity;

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

/// <summary>
/// The stream the audio callback of <see cref="AudioPlayer"/> reads (perf review: the audio thread must never wait for the UI). Only the audio thread touches
/// the reader while it plays: a seek is a request it applies before its next read, and the place it reached is published after each read, so the UI reads
/// the position and asks for a seek without a lock. The lock is only taken by <see cref="Read"/> and by the close after the device stopped.
/// </summary>
/// <param name="inner">The reader.</param>
/// <param name="gate">The lock of the reader against its close.</param>
internal sealed class PlaybackStream(WaveStream inner, object gate) : WaveStream
{
    private const long NoSeek = -1;
    private readonly TimeSpan total = inner.TotalTime;
    private long seekTicks = NoSeek;
    private long playedTicks = inner.CurrentTime.Ticks;

    public override WaveFormat WaveFormat => inner.WaveFormat;

    /// <summary>Gets the length of the sound, read once when the stream was made.</summary>
    public TimeSpan Total => total;

    /// <summary>Gets where the playback is: a seek that is asked and not applied yet, else the place the last read reached (no lock).</summary>
    public TimeSpan Played
    {
        get
        {
            long asked = Interlocked.Read(ref seekTicks);
            return TimeSpan.FromTicks(asked != NoSeek ? asked : Interlocked.Read(ref playedTicks));
        }
    }

    /// <summary>Asks for a seek; the audio thread applies it before its next read (no lock).</summary>
    /// <param name="to">The place, clamped to the sound.</param>
    public void SeekTo(TimeSpan to) => Interlocked.Exchange(ref seekTicks, (to < TimeSpan.Zero ? TimeSpan.Zero : to > total ? total : to).Ticks);

    public override long Length => inner.Length;

    public override long Position
    {
        get => (long)(Played.TotalSeconds * inner.WaveFormat.AverageBytesPerSecond);
        set => SeekTo(TimeSpan.FromSeconds((double)value / Math.Max(1, inner.WaveFormat.AverageBytesPerSecond)));
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (gate)
        {
            long asked = Interlocked.Read(ref seekTicks);
            if (asked != NoSeek)
            {
                inner.CurrentTime = TimeSpan.FromTicks(asked);
                Interlocked.Exchange(ref playedTicks, inner.CurrentTime.Ticks);
                Interlocked.CompareExchange(ref seekTicks, NoSeek, asked);   // a newer seek asked meanwhile stays for the next read
            }

            int read = inner.Read(buffer, offset, count);
            Interlocked.Exchange(ref playedTicks, inner.CurrentTime.Ticks);
            return read;
        }
    }
}
