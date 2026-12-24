#nullable enable annotations
using System.Diagnostics;
using System.IO.Pipes;

namespace Ample.Setup.Tests;

/// <summary>The elevated copy of the wizard tells its progress through a pipe and writes no file for it (security finding 179).</summary>
public sealed class ProgressPipeTests
{
    [Fact]
    public async Task The_lines_arrive_whole_and_in_order_also_when_the_writer_ends_at_once()
    {
        string name = ProgressPipe.NewName();
        List<string> lines = [];
        Task listening = ProgressPipe.Listen(name, lines.Add, CancellationToken.None);
        using (ProgressPipe.Writer writer = new(name))
        {
            for (int i = 0; i < 500; i++) writer.Line("progress " + i + " kopi\u00EBren\r\nerror nothing");
            writer.Line("error " + new string('x', 10_000));
        }

        await listening.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(501, lines.Count);
        Assert.Equal("progress 499 kopi\u00EBren  error nothing", lines[499]);   // a line break in a text makes no line of its own
        Assert.Equal(4096, lines[500].Length);
    }

    [Fact]
    public async Task A_listener_without_a_writer_stops_when_it_is_told()
    {
        using CancellationTokenSource stop = new();
        Task listening = ProgressPipe.Listen(ProgressPipe.NewName(), _ => { }, stop.Token);
        stop.Cancel();
        await listening.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void A_pipe_that_is_not_there_or_that_nobody_reads_does_not_hold_the_step_up()
    {
        Stopwatch watch = Stopwatch.StartNew();
        using (ProgressPipe.Writer nobody = new(ProgressPipe.NewName(), 200)) nobody.Line("progress 1 x");
        string name = ProgressPipe.NewName();
        using NamedPipeServerStream silent = new(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        Task connected = silent.WaitForConnectionAsync();
        using (ProgressPipe.Writer writer = new(name, 200))
        {
            for (int i = 0; i < 2000; i++) writer.Line(new string('x', 4000));   // far more than a pipe holds
        }

        Assert.True(connected.IsCompleted);
        // test-pattern-ok: a liveness bound: without the limit of 200 ms the writer waits for ever; a slow machine stays far below this
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), "it took " + watch.Elapsed);
    }

    [Theory]
    [InlineData("ample-setup-0123456789abcdef0123456789abcdef", true)]
    [InlineData("ample-setup-0123456789ABCDEF0123456789abcdef", false)]
    [InlineData("ample-setup-0123456789abcdef0123456789abcde", false)]
    [InlineData("other-setup-0123456789abcdef0123456789abcdef", false)]
    [InlineData("ample-setup-..\\..\\..\\..\\..\\..\\..\\..\\..\\..\\xx", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_name_that_the_wizard_makes_is_a_name(string? name, bool good) => Assert.Equal(good, ProgressPipe.IsName(name));
}
