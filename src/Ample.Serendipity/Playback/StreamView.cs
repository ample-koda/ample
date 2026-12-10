using System.IO;
using System.Runtime.CompilerServices;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A read-only view with its own position on a seekable stream that others read too (the take of a build is read by the player, the waveform and a swap at the same
/// time). Every read sets the shared stream to the view's position under one lock per shared stream, so two readers never move each other's place. Closing the view
/// leaves the shared stream open.
/// </summary>
public sealed class StreamView : Stream
{
    private static readonly ConditionalWeakTable<Stream, object> Gates = [];
    private readonly Stream inner;
    private readonly object gate;
    private long position;

    /// <summary>Initializes a new instance of the <see cref="StreamView"/> class.</summary>
    /// <param name="shared">The seekable stream.</param>
    public StreamView(Stream shared)
    {
        inner = shared ?? throw new ArgumentNullException(nameof(shared));
        if (!shared.CanSeek) throw new ArgumentException("The stream must be seekable.", nameof(shared));
        gate = Gates.GetValue(shared, _ => new object());
    }

    /// <inheritdoc/>
    public override bool CanRead => inner.CanRead;

    /// <inheritdoc/>
    public override bool CanSeek => true;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length { get { lock (gate) return inner.Length; } }

    /// <inheritdoc/>
    public override long Position { get => position; set => position = Math.Max(0, value); }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        lock (gate)
        {
            inner.Position = position;
            int n = inner.Read(buffer, offset, count);
            position += n;
            return n;
        }
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
    {
        position = Math.Max(0, origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => position + offset, _ => Length + offset });
        return position;
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
