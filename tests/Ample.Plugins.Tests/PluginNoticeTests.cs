using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// What the plugin says between two answers (an edit of its window, the size, the close) is delivered once and in order, and does not break the matching of the answers
/// (B1, shared editor). Each test fails on main: <c>StandardSession.Notice</c> does not exist there, and an <c>edited</c> message in front of an audio answer was an error.
/// </summary>
public sealed class PluginNoticeTests
{
    private static byte[] Frame(byte kind, byte[] payload)
    {
        byte[] frame = new byte[5 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
        frame[4] = kind;
        payload.CopyTo(frame, 5);
        return frame;
    }

    private static byte[] Json(string text) => Frame(1, Encoding.UTF8.GetBytes(text));

    private static byte[] Audio(int frames, float value)
    {
        byte[] bytes = new byte[frames * 8];
        for (int i = 0; i < frames * 2; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), value);
        return Frame(2, bytes);
    }

    private static StandardSession Over(params byte[][] frames) =>
        new(Stream.Null, new MemoryStream([.. frames.SelectMany(f => f)]), TimeSpan.FromSeconds(10));

    [Fact]
    public async Task An_edit_between_two_audio_answers_is_delivered_once_in_order_and_the_answers_still_match()
    {
        StandardSession session = Over(
            Json("{\"type\":\"edited\",\"id\":\"mix\",\"value\":0.1,\"gesture\":\"begin\"}"),
            Audio(2, 0.25f),
            Json("{\"type\":\"edited\",\"id\":\"mix\",\"value\":0.2,\"gesture\":\"change\"}"),
            Json("{\"type\":\"gui.size\",\"width\":640,\"height\":480}"),
            Audio(2, 0.5f));
        List<string> heard = [];
        session.Notice += notice => heard.Add((string?)notice["type"] + ":" + (string?)notice["id"] + ":" + ((double?)notice["value"])?.ToString(System.Globalization.CultureInfo.InvariantCulture));

        float[] first = await session.AudioAsync(2, CancellationToken.None);
        float[] second = await session.AudioAsync(2, CancellationToken.None);

        Assert.Equal([0.25f, 0.25f, 0.25f, 0.25f], first);
        Assert.Equal([0.5f, 0.5f, 0.5f, 0.5f], second);
        Assert.Equal(["edited:mix:0.1", "edited:mix:0.2", "gui.size::"], heard);
    }

    [Fact]
    public async Task A_notice_in_front_of_the_answer_to_a_question_is_not_taken_for_the_answer()
    {
        StandardSession session = Over(
            Json("{\"type\":\"edited\",\"id\":\"mix\",\"value\":0.3,\"gesture\":\"end\"}"),
            Json("{\"type\":\"state\",\"data\":\"\"}"));
        int heard = 0;
        session.Notice += _ => heard++;

        JsonObject answer = await session.ExpectAsync("state", CancellationToken.None);

        Assert.Equal("state", (string?)answer["type"]);
        Assert.Equal(1, heard);
    }

    [Fact]
    public async Task A_message_that_is_not_a_notice_in_front_of_an_audio_answer_is_still_an_error()
    {
        StandardSession session = Over(Json("{\"type\":\"error\",\"message\":\"boom\"}"));

        Ample.Core.Abstractions.AmpleException failed = await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(
            () => session.AudioAsync(2, CancellationToken.None));

        Assert.Contains("boom", failed.Message);
    }

    // Fails on main: the wait for an answer restarted at every notice, so a plugin that only sends notices was waited for as long as it kept sending.
    [Fact]
    public async Task A_plugin_that_sends_nothing_but_notices_gets_the_call_refused()
    {
        byte[] notice = Json("{\"type\":\"edited\",\"id\":\"a\",\"value\":1,\"gesture\":\"change\"}");
        byte[][] flood = [.. Enumerable.Repeat(notice, 10_001), Audio(2, 0.5f)];
        StandardSession audioCall = Over(flood);
        StandardSession stateCall = Over(flood);

        Ample.Core.Abstractions.AmpleException first = await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(
            () => audioCall.AudioAsync(2, CancellationToken.None));
        Ample.Core.Abstractions.AmpleException second = await Assert.ThrowsAsync<Ample.Core.Abstractions.AmpleException>(
            () => stateCall.ExpectAsync("state", CancellationToken.None));

        Assert.Contains("too many messages", first.Message, StringComparison.Ordinal);
        Assert.Contains("too many messages", second.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_few_thousand_notices_in_front_of_an_answer_are_still_delivered()
    {
        byte[] notice = Json("{\"type\":\"edited\",\"id\":\"a\",\"value\":1,\"gesture\":\"change\"}");
        StandardSession session = Over([.. Enumerable.Repeat(notice, 5_000), Audio(2, 0.5f)]);
        int heard = 0;
        session.Notice += _ => heard++;

        float[] audio = await session.AudioAsync(2, CancellationToken.None);

        Assert.Equal(5_000, heard);
        Assert.Equal(4, audio.Length);
    }

    private static void Put(Stream pipe, byte[] frame)
    {
        pipe.Write(frame);
        pipe.Flush();
    }

    // Fails on main: nothing read the pipe while no call waited, so a notice stayed in it.
    [Fact]
    public async Task A_notice_that_comes_while_no_call_waits_is_delivered_once_and_the_next_answer_is_still_its_own()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        List<string> heard = [];
        session.Notice += notice => heard.Add((string?)notice["id"] ?? string.Empty);
        Assert.True(await session.StartListeningAsync(CancellationToken.None));
        Assert.False(await session.StartListeningAsync(CancellationToken.None));   // one reader at a time

        Put(server, Json("{\"type\":\"edited\",\"id\":\"a\",\"value\":1,\"gesture\":\"change\"}"));
        Assert.True(SpinWait.SpinUntil(() => heard.Count == 1, TimeSpan.FromSeconds(20)), "the idle reader did not read the notice");
        Put(server, Audio(2, 0.5f));
        float[] audio = await session.AudioAsync(2, CancellationToken.None);

        Assert.Equal([0.5f, 0.5f, 0.5f, 0.5f], audio);
        Assert.Equal(["a"], heard);
    }

    [Fact]
    public async Task A_call_that_starts_while_the_idle_reader_is_busy_gets_its_own_answer_and_no_message_is_doubled()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        List<string> heard = [];
        session.Notice += notice => heard.Add((string?)notice["id"] ?? string.Empty);
        await session.StartListeningAsync(CancellationToken.None);

        Task<float[]> call = session.AudioAsync(2, CancellationToken.None);   // waits for its answer while the reader owns the pipe
        Put(server, Json("{\"type\":\"edited\",\"id\":\"a\",\"value\":1,\"gesture\":\"change\"}"));
        Put(server, Audio(2, 0.25f));
        Put(server, Json("{\"type\":\"edited\",\"id\":\"b\",\"value\":2,\"gesture\":\"end\"}"));
        float[] audio = await call;

        Assert.Equal([0.25f, 0.25f, 0.25f, 0.25f], audio);
        Assert.True(SpinWait.SpinUntil(() => heard.Count == 2, TimeSpan.FromSeconds(20)), "the second notice was not read");
        Assert.Equal(["a", "b"], heard);
    }

    // Fails on main: the idle reader refused every frame over 262144 bytes, so the state of a plugin read while its editor was open was "too big".
    [Fact]
    public async Task A_state_answer_larger_than_an_audio_block_is_read_while_the_idle_reader_runs()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        await session.StartListeningAsync(CancellationToken.None);
        string data = new('A', 300_000);

        Task writing = Task.Run(() => Put(server, Json("{\"type\":\"state\",\"data\":\"" + data + "\"}")));
        JsonObject answer = await session.ExpectAsync("state", CancellationToken.None);
        await writing;

        Assert.Equal(300_000, ((string?)answer["data"])!.Length);
    }

    [Fact]
    public async Task The_close_of_the_editor_ends_the_idle_reader_and_the_pipe_belongs_to_the_calls_again()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        int closed = 0;
        session.Notice += notice =>
        {
            if ((string?)notice["type"] == "gui.closed") Interlocked.Increment(ref closed);
        };
        await session.StartListeningAsync(CancellationToken.None);

        Put(server, Json("{\"type\":\"gui.closed\"}"));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref closed) == 1, TimeSpan.FromSeconds(20)), "the close was not read");
        Put(server, Audio(2, 0.75f));
        float[] audio = await session.AudioAsync(2, CancellationToken.None);

        Assert.Equal([0.75f, 0.75f, 0.75f, 0.75f], audio);
        Assert.True(await session.StartListeningAsync(CancellationToken.None));   // a new editor can start a reader again
    }

    // Pins: the word that the window is there is read at once, also when nothing is asked of the plugin (the song stands still)
    [Fact]
    public async Task The_word_that_the_window_is_there_is_read_while_nothing_is_asked()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        PluginWindowAnswer answer = new();
        session.Notice += notice => answer.Hear((string?)notice["type"] ?? string.Empty);
        await session.StartListeningAsync(CancellationToken.None);
        Put(server, Json("{\"type\":\"gui.opened\"}"));
        Assert.Equal(PluginWindowOutcome.Opened, await answer.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    // Failed before: the queue of the first window was still there, so nobody read the pipe and the frame of the second window never heard its size.
    [Fact]
    public async Task A_window_that_opens_again_with_no_call_in_between_is_listened_to()
    {
        using AnonymousPipeServerStream server = new(PipeDirection.Out);
        using AnonymousPipeClientStream client = new(PipeDirection.In, server.ClientSafePipeHandle);
        StandardSession session = new(Stream.Null, client, TimeSpan.FromSeconds(10));
        int sizes = 0;
        Task<bool>? again = null;
        session.Notice += notice =>
        {
            if ((string?)notice["type"] == "gui.size") Interlocked.Increment(ref sizes);
            else Volatile.Write(ref again, session.StartListeningAsync(CancellationToken.None));   // at once, in the word that it closed
        };
        await session.StartListeningAsync(CancellationToken.None);
        Put(server, Audio(2, 0.5f));   // an answer that is taken only after the window came back
        Put(server, Json("{\"type\":\"gui.closed\"}"));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref again) is { IsCompleted: true }, TimeSpan.FromSeconds(20)), "the close was not read");
        Assert.True(await again!);

        Put(server, Json("{\"type\":\"gui.size\",\"width\":880,\"height\":600}"));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref sizes) == 1, TimeSpan.FromSeconds(20)), "nobody read the size of the second window");
        float[] audio = await session.AudioAsync(2, CancellationToken.None);
        Assert.Equal([0.5f, 0.5f, 0.5f, 0.5f], audio);
    }
}
