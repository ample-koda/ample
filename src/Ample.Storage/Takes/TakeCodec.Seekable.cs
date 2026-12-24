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
            if (!IsContainer(header) || header[4] is not (Version or WideVersion)) throw new InvalidDataException("Unknown take container.");
            int planes = header[4] == WideVersion ? container.ReadByte() : 2;
            if (planes is not (2 or 3 or 4) || (header[4] == WideVersion && planes == 2))
            {
                throw new InvalidDataException("The take container names an impossible number of planes.");
            }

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
            return new PlaneStream(scratch, length, planes);
        }
        catch
        {
            scratch.Dispose();
            throw;
        }
    }

    /// <summary>Reassembles the byte planes (one per byte of a sample) lazily; only bounded buffers stay in memory.</summary>
    private sealed class PlaneStream(Stream scratch, long length, int planes) : Stream
    {
        private const int Groups = 16 * 1024;   // the samples read per plane at a time
        private readonly byte[][] plane = [.. Enumerable.Range(0, planes).Select(_ => new byte[Groups])];
        private readonly long groups = length / planes;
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
            long whole = groups * planes;
            while (remaining > 0 && position < whole)
            {
                // the samples that hold the bytes asked for, each plane read in one piece, then the bytes in their order
                long first = position / planes;
                int skip = (int)(position % planes);
                int take = (int)Math.Min(Math.Min(Groups, groups - first), (skip + remaining + planes - 1) / planes);
                for (int p = 0; p < planes; p++)
                {
                    scratch.Position = (p * groups) + first;
                    scratch.ReadExactly(plane[p].AsSpan(0, take));
                }

                for (int i = skip, end = take * planes; i < end && remaining > 0; i++, remaining--, position++)
                {
                    buffer[offset++] = plane[i % planes][i / planes];
                }
            }

            if (remaining > 0)
            {
                scratch.Position = position;   // the bytes after the last whole sample lie where they lie in the take
                scratch.ReadExactly(buffer.AsSpan(offset, remaining));
                position += remaining;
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
