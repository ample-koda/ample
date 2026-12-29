using System.Text;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>Why a plugin stopped is kept however the threads fall (PLA-1): what it wrote before it ended is read, and not on the shared pool.</summary>
public sealed class PluginStopReasonTests
{
    [Fact]
    public async Task What_a_program_wrote_is_read_when_it_ended_before_the_hello()
    {
        using MemoryStream wrote = new(Encoding.ASCII.GetBytes("this is not a frame at all"));
        using StandardSession session = new(new ClosedPipe(), wrote, TimeSpan.FromSeconds(20));
        AmpleException failed = await Assert.ThrowsAsync<AmpleException>(() => session.GreetAsync(CancellationToken.None));
        Assert.Contains("a frame that is too big", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_that_ended_before_the_hello_and_wrote_nothing_stopped()
    {
        using MemoryStream nothing = new();
        using StandardSession session = new(new ClosedPipe(), nothing, TimeSpan.FromSeconds(20));
        AmpleException failed = await Assert.ThrowsAsync<AmpleException>(() => session.GreetAsync(CancellationToken.None));
        Assert.Contains("it stopped", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_that_closed_its_input_and_keeps_its_output_open_stopped_and_is_not_waited_for()
    {
        using SilentPipe open = new();
        using StandardSession session = new(new ClosedPipe(), open, TimeSpan.FromMinutes(5));
        AmpleException failed = await Assert.ThrowsAsync<AmpleException>(() => session.GreetAsync(CancellationToken.None)).WaitAsync(TimeSpan.FromMinutes(1));
        Assert.Contains("it stopped", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_errors_are_read_to_the_end_off_the_pool_and_the_first_ones_are_kept()
    {
        Told told = new("boom\r\nand more\n" + new string('x', 5000));
        PluginErrorText errors = new(told);
        Assert.True(errors.WaitForEnd(TimeSpan.FromSeconds(20)));
        Assert.StartsWith("boom and more xxx", errors.Text, StringComparison.Ordinal);
        Assert.InRange(errors.Text.Length, 1900, 2000);
        Assert.Equal((false, true, true), (told.OnPool, told.AtEnd, told.Closed));
    }

    private sealed class Told(string text) : StringReader(text)
    {
        public bool OnPool { get; private set; }

        public bool AtEnd { get; private set; }

        public bool Closed { get; private set; }

        public override int Read(char[] buffer, int index, int count)
        {
            OnPool |= Thread.CurrentThread.IsThreadPoolThread;
            int got = base.Read(buffer, index, count);
            AtEnd |= got == 0;
            return got;
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }
    }

    private sealed class SilentPipe : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    private sealed class ClosedPipe : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new IOException("the pipe is closed");
    }
}
