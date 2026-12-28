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
    private readonly BlockingCollection<(byte Kind, byte[] Payload)> answers = [];
    private readonly Thread glue, reader;

    /// <summary>Starts the glue and sets the plugin up.</summary>
    /// <param name="format">The format.</param>
    /// <param name="open">Makes the plugin.</param>
    /// <param name="setup">More words of the set-up.</param>
    public GlueOnPipes(string format, Func<IBackend> open, JsonObject? setup = null)
    {
        glueIn = new AnonymousPipeClientStream(PipeDirection.In, toGlue.ClientSafePipeHandle);
        glueOut = new AnonymousPipeClientStream(PipeDirection.Out, fromGlue.ClientSafePipeHandle);
        glue = new Thread(() => Ample.Plugins.Glue.Program.Serve(format, open, glueIn, glueOut)) { IsBackground = true };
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
    public void Block(JsonArray events)
    {
        Send(new JsonObject { ["type"] = "process", ["frames"] = 64, ["events"] = events });
        Next(a => a.Kind == 2);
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
        glueOut.Dispose();
        Assert.True(reader.Join(TimeSpan.FromSeconds(20)), "the pipe did not end");
        glueIn.Dispose();
        fromGlue.Dispose();
        answers.Dispose();
    }
}
