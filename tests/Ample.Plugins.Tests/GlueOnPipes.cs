using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>The whole glue in this process with a plugin of our own, on pipes, as the Studio talks to it.</summary>
internal sealed class GlueOnPipes : IDisposable
{
    private readonly AnonymousPipeServerStream toGlue = new(PipeDirection.Out), fromGlue = new(PipeDirection.In);
    private readonly AnonymousPipeClientStream glueIn, glueOut;
    private readonly Watched input;
    private readonly BlockingCollection<(byte Kind, byte[] Payload)> answers = [];
    private readonly Thread glue, reader;

    /// <summary>Starts the glue and sets the plugin up.</summary>
    /// <param name="format">The format.</param>
    /// <param name="open">Makes the plugin.</param>
    /// <param name="setup">More words of the set-up.</param>
    /// <param name="readsLate">What the glue waits before each read of its pipe, in milliseconds: a busy computer.</param>
    public GlueOnPipes(string format, Func<IBackend> open, JsonObject? setup = null, int readsLate = 0)
    {
        glueIn = new AnonymousPipeClientStream(PipeDirection.In, toGlue.ClientSafePipeHandle);
        glueOut = new AnonymousPipeClientStream(PipeDirection.Out, fromGlue.ClientSafePipeHandle);
        input = new Watched(glueIn, readsLate);
        glue = new Thread(() => Ample.Plugins.Glue.Program.Serve(format, open, input, glueOut)) { IsBackground = true };
        reader = new Thread(Read) { IsBackground = true };
        glue.Start();
        reader.Start();
        Send(new JsonObject { ["type"] = "hello" });
        JsonObject message = new() { ["type"] = "setup", ["sampleRate"] = 44100, ["maxFrames"] = 512 };
        foreach ((string name, JsonNode? value) in setup ?? []) message[name] = value?.DeepClone();
        Send(message);
        Ready = Wait("ready");
    }

    /// <summary>Gets the answer to the set-up.</summary>
    public JsonObject Ready { get; }

    /// <summary>Sends a message.</summary>
    /// <param name="message">The message.</param>
    public void Send(JsonObject message)
    {
        byte[] text = JsonSerializer.SerializeToUtf8Bytes(message), frame = new byte[5 + text.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)text.Length);
        frame[4] = 1;
        text.CopyTo(frame, 5);
        toGlue.Write(frame);
        toGlue.Flush();
    }

    /// <summary>Asks for the window. A plugin that needs a frame of the glue gets one inside the window of messages (-3), which is never on the screen.</summary>
    public void OpenWindow() => Send(new JsonObject { ["type"] = "gui.open", ["title"] = "Test", ["owner"] = -3, ["embed"] = 1 });

    /// <summary>Asks for a block and waits for its sound.</summary>
    /// <param name="events">The events.</param>
    /// <returns>The sound, interleaved.</returns>
    public float[] Block(JsonArray events)
    {
        Send(new JsonObject { ["type"] = "process", ["frames"] = 64, ["events"] = events });
        return Wire.Floats(Next(a => a.Kind == 2).Payload);
    }

    /// <summary>Gives an effect a block of sound and waits for its answer.</summary>
    /// <param name="input">The sound, interleaved.</param>
    /// <param name="events">The events.</param>
    /// <returns>The sound, interleaved.</returns>
    public float[] Effect(float[] input, params JsonObject[] events)
    {
        Send(new JsonObject { ["type"] = "process", ["frames"] = input.Length / 2, ["input"] = true, ["events"] = new JsonArray(events) });
        byte[] frame = new byte[5 + (input.Length * 4)];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)(input.Length * 4));
        frame[4] = 2;
        Buffer.BlockCopy(input, 0, frame, 5, input.Length * 4);
        toGlue.Write(frame);
        toGlue.Flush();
        return Wire.Floats(Next(a => a.Kind == 2).Payload);
    }

    /// <summary>Waits for a message; what comes before it is left out.</summary>
    /// <param name="type">Its type.</param>
    /// <returns>The message.</returns>
    public JsonObject Wait(string type) => Json(Next(a => a.Kind == 1 && (string?)Json(a)["type"] == type));

    private static JsonObject Json((byte Kind, byte[] Payload) answer) => (JsonObject)JsonNode.Parse(answer.Payload)!;

    private (byte Kind, byte[] Payload) Next(Func<(byte Kind, byte[] Payload), bool> wanted)
    {
        while (true)
        {
            Assert.True(answers.TryTake(out (byte Kind, byte[] Payload) answer, TimeSpan.FromSeconds(20)), "the glue gave no answer");
            if (answer.Kind == 1 && (string?)Json(answer)["type"] == "error") Assert.Fail((string?)Json(answer)["message"]);
            if (wanted(answer)) return answer;
        }
    }

    private void Read()
    {
        Wire wire = new(fromGlue, System.IO.Stream.Null);
        while (wire.Read() is { } frame) answers.Add(frame);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        Send(new JsonObject { ["type"] = "end" });
        Assert.True(glue.Join(TimeSpan.FromSeconds(20)), "the glue did not end");
        toGlue.Dispose();
        // Serve has ended, but its thread that reads the pipe is still there: closed under it, the read throws on a thread without a catch and the test program ends (PLA-24)
        bool ended = input.Ended.Wait(TimeSpan.FromSeconds(20));
        glueOut.Dispose();
        Assert.True(reader.Join(TimeSpan.FromSeconds(20)), "the pipe did not end");
        glueIn.Dispose();
        fromGlue.Dispose();
        answers.Dispose();
        Assert.True(ended, "the glue did not read the end of its pipe");
        Assert.Null(input.Fault);
    }

    /// <summary>The pipe that the glue reads: says when it was read to its end, and keeps a fault, which would end the test program on the thread of the glue.</summary>
    private sealed class Watched(Stream pipe, int late) : MemoryStream
    {
        public ManualResetEventSlim Ended { get; } = new(false);

        public Exception? Fault { get; private set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            // test-pattern-ok: the glue of a busy computer reads late; nothing waits for this time, and the test is right with any length of it
            if (late > 0) Thread.Sleep(late);
            int n = 0;
            try
            {
                n = pipe.Read(buffer, offset, count);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                Fault = e;
            }

            if (n == 0) Ended.Set();
            return n;
        }
    }
}
