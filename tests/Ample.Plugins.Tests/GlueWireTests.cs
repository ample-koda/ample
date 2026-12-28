using System.Net.Sockets;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>The end of the pipe that the plugin program reads.</summary>
public sealed class GlueWireTests
{
    // On Linux a read of a pipe can end early because the system sent the thread a signal: nothing was read and nothing is wrong.
    [Fact]
    public void A_read_that_a_signal_broke_off_is_done_again()
    {
        using Pipe pipe = new([3, 0, 0, 0, 2, 7, 8, 9], new IOException("Interrupted system call", new SocketException((int)SocketError.Interrupted)), faults: 8);
        (byte Kind, byte[] Payload)? frame = new Wire(pipe, Stream.Null).Read();
        Assert.NotNull(frame);
        Assert.Equal(2, frame.Value.Kind);
        Assert.Equal([7, 8, 9], frame.Value.Payload);
        Assert.Equal(0, pipe.Faults);
    }

    [Fact]
    public void Another_fault_of_the_pipe_is_not_hidden()
    {
        IOException broken = new("The pipe is broken", new SocketException((int)SocketError.ConnectionReset));
        using Pipe pipe = new([3, 0, 0, 0, 2, 7, 8, 9], broken, faults: 1);
        Assert.Same(broken, Assert.Throws<IOException>(() => new Wire(pipe, Stream.Null).Read()));
    }

    // one byte at a time, and before each byte a fault as long as there are any
    private sealed class Pipe(byte[] data, IOException fault, int faults) : MemoryStream(data)
    {
        private bool due = true;

        public int Faults { get; private set; } = faults;

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (due && Faults > 0)
            {
                due = false;
                Faults--;
                throw fault;
            }

            due = true;
            return base.Read(buffer, offset, Math.Min(1, count));
        }
    }
}
