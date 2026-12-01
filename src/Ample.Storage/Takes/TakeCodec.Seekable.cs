using System.Buffers.Binary;
using System.IO.Compression;

namespace Ample.Storage.Takes;

public static partial class TakeCodec
{
    /// <summary>Decodes a take to a seekable stream using bounded memory and a caller-supplied scratch stream.</summary>
    /// <remarks>The returned stream owns scratch. On failure scratch is disposed; the caller owns the container.</remarks>
    public static Stream DecodeSeekable(Stream container, Stream scratch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(container);
        ArgumentNullException.ThrowIfNull(scratch);
        try
        {
            if (!scratch.CanRead || !scratch.CanWrite || !scratch.CanSeek)
            {
                throw new ArgumentException("Scratch must be readable, writable and seekable.", nameof(scratch));
            }

            cancellationToken.ThrowIfCancellationRequested();
            Span<byte> header = stackalloc byte[HeaderLength];
            container.ReadExactly(header);
            if (!IsContainer(header) || header[4] != Version) throw new InvalidDataException("Unknown take container.");
            long length = BinaryPrimitives.ReadInt64LittleEndian(header[5..]);
            if (length < 0 || length > MaxLength) throw new InvalidDataException("The take names an impossible length.");
            scratch.SetLength(0);
            scratch.Position = 0;
            using (BrotliStream brotli = new(container, CompressionMode.Decompress, leaveOpen: true))
            {
                byte[] buffer = new byte[64 * 1024];
                long left = length;
                while (left > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    int read = brotli.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                    if (read == 0) throw new InvalidDataException("The take ends before its declared length.");
                    scratch.Write(buffer, 0, read);
                    left -= read;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            return new PlaneStream(scratch, length);
        }
        catch
        {
            scratch.Dispose();
            throw;
        }
    }

    /// <summary>Reassembles the two byte planes lazily; only bounded buffers stay in memory.</summary>
    private sealed class PlaneStream(Stream scratch, long length) : Stream
    {
        private readonly byte[] low = new byte[16 * 1024];
        private readonly byte[] high = new byte[16 * 1024];
        private readonly long pairs = length / 2;
        private long position;
        private bool disposed;

        public override bool CanRead => !disposed;
        public override bool CanSeek => !disposed;
        public override bool CanWrite => false;
        public override long Length { get { ObjectDisposedException.ThrowIf(disposed, this); return length; } }
        public override long Position
        {
            get { ObjectDisposedException.ThrowIf(disposed, this); return position; }
            set
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            ArgumentNullException.ThrowIfNull(buffer);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            ArgumentOutOfRangeException.ThrowIfNegative(count);
            if (offset > buffer.Length - count) throw new ArgumentException("The buffer range is invalid.");
            int remaining = (int)Math.Min(count, Math.Max(0, length - position));
            int result = remaining;
            if (remaining > 0 && (position & 1) != 0 && position < pairs * 2)
            {
                scratch.Position = pairs + (position / 2);
                buffer[offset++] = ReadByteRequired();
                position++;
                remaining--;
            }

            while (remaining >= 2 && position < pairs * 2)
            {
                int take = (int)Math.Min(Math.Min(remaining / 2, low.Length), pairs - (position / 2));
                scratch.Position = position / 2;
                scratch.ReadExactly(low.AsSpan(0, take));
                scratch.Position = pairs + (position / 2);
                scratch.ReadExactly(high.AsSpan(0, take));
                for (int i = 0; i < take; i++) { buffer[offset++] = low[i]; buffer[offset++] = high[i]; }
                position += 2L * take;
                remaining -= 2 * take;
            }

            if (remaining > 0)
            {
                scratch.Position = position >= pairs * 2 ? position : position / 2;
                buffer[offset] = ReadByteRequired();
                position++;
            }

            return result;
        }

        private byte ReadByteRequired()
        {
            int value = scratch.ReadByte();
            return value < 0 ? throw new EndOfStreamException("The take scratch file is incomplete.") : (byte)value;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long basis = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => Position,
                SeekOrigin.End => Length,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };
            long next = checked(basis + offset);
            if (next < 0) throw new IOException("Cannot seek before the start of the take.");
            return Position = next;
        }

        public override void Flush() => ObjectDisposedException.ThrowIf(disposed, this);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing && !disposed) { disposed = true; scratch.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
