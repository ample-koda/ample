using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Ample.Plugins.Glue;

/// <summary>The frames of the Standard on stdin and stdout: u32 length (little endian), u8 kind (1 JSON, 2 audio), payload.</summary>
internal sealed class Wire(Stream input, Stream output)
{
    private readonly object gate = new();

    /// <summary>Reads one frame, or null at the end of the pipe.</summary>
    public (byte Kind, byte[] Payload)? Read()
    {
        byte[] head = new byte[5];
        if (!Fill(head, 5)) return null;
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (length > 64u * 1024 * 1024) return null;
        byte[] payload = new byte[length];
        return Fill(payload, (int)length) ? (head[4], payload) : null;
    }

    /// <summary>Writes a JSON message.</summary>
    public void Send(JsonObject message) => Write(1, Encoding.UTF8.GetBytes(message.ToJsonString()));

    /// <summary>Writes interleaved stereo audio.</summary>
    public void SendAudio(float[] samples, int frames)
    {
        byte[] bytes = new byte[frames * 8];
        for (int i = 0; i < frames * 2; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), samples[i]);
        Write(2, bytes);
    }

    /// <summary>Writes a frame; the glue writes from its main loop and from a window callback, so one at a time.</summary>
    public void Write(byte kind, byte[] payload)
    {
        byte[] frame = new byte[5 + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
        frame[4] = kind;
        payload.CopyTo(frame, 5);
        lock (gate)
        {
            output.Write(frame);
            output.Flush();
        }
    }

    /// <summary>Reads audio of a frame into interleaved floats.</summary>
    public static float[] Floats(byte[] payload)
    {
        float[] samples = new float[payload.Length / 4];
        for (int i = 0; i < samples.Length; i++) samples[i] = BinaryPrimitives.ReadSingleLittleEndian(payload.AsSpan(i * 4));
        return samples;
    }

    private bool Fill(byte[] buffer, int count)
    {
        int done = 0;
        while (done < count)
        {
            int n;
            try
            {
                n = input.Read(buffer, done, count - done);
            }
            catch (IOException e) when (e.InnerException is SocketException { SocketErrorCode: SocketError.Interrupted })
            {
                continue;   // Linux: a signal broke the read off before anything was read
            }

            if (n <= 0) return false;
            done += n;
        }

        return true;
    }
}
