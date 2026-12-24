namespace Ample.Serendipity.MidiLive;

/// <summary>
/// Sends the lights, texts and modes of a device on a thread of its own, in order, so that a driver that is slow or hangs never holds up the window. Of a light, an encoder
/// position or a line of text that waits only the newest is sent. What waits is limited; more than that means that the device does not take them.
/// </summary>
public sealed class DeviceSender : IDisposable
{
    /// <summary>The most messages that wait.</summary>
    public const int Most = 512;

    /// <summary>How long the end waits for what was sent last, in milliseconds. After it the thread is left alone: it ends when the driver returns, or with the program.</summary>
    public const int GoodbyeMs = 250;

    private readonly Func<byte[], bool> send;
    private readonly Thread? thread;
    private readonly object gate = new();
    private readonly LinkedList<(int Key, byte[] Message)> waiting = [];
    private readonly Dictionary<int, LinkedListNode<(int Key, byte[] Message)>> newest = [];
    private volatile bool failed;
    private bool ending;

    /// <summary>Initializes a new instance of the <see cref="DeviceSender"/> class.</summary>
    /// <param name="send">Sends a message; false when the device does not take it.</param>
    /// <param name="threaded">On a thread of its own; else at once (a test).</param>
    public DeviceSender(Func<byte[], bool> send, bool threaded)
    {
        this.send = send ?? throw new ArgumentNullException(nameof(send));
        if (!threaded) return;
        thread = new Thread(Run) { IsBackground = true, Name = "Device lights" };
        thread.Start();
    }

    /// <summary>Gets a value indicating whether the device refused a message or took none for too long. Nothing is sent after that.</summary>
    public bool Failed => failed;

    /// <summary>Gets how many messages wait.</summary>
    public int Waiting
    {
        get
        {
            lock (gate) return waiting.Count;
        }
    }

    /// <summary>Leaves a message. Returns at once.</summary>
    /// <param name="message">The message; not changed after this.</param>
    public void Post(byte[] message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (failed) return;
        if (thread is null)
        {
            Give(message);
            return;
        }

        lock (gate)
        {
            if (ending) return;
            int key = KeyOf(message);
            if (key >= 0 && newest.Remove(key, out LinkedListNode<(int Key, byte[] Message)>? before)) waiting.Remove(before);   // the newest goes last
            if (waiting.Count >= Most)
            {
                failed = true;
                return;
            }

            LinkedListNode<(int Key, byte[] Message)> node = waiting.AddLast((key, message));
            if (key >= 0) newest[key] = node;
            Monitor.Pulse(gate);
        }
    }

    /// <summary>Ends after what waits, or after <see cref="GoodbyeMs"/>.</summary>
    public void Dispose() => End(GoodbyeMs);

    /// <summary>Ends without what waits: the device is gone.</summary>
    public void Drop()
    {
        failed = true;
        End(0);
    }

    /// <summary>Which light, encoder or line of text a message is for.</summary>
    /// <param name="message">The message.</param>
    /// <returns>A number for each of them; -1 for a message that always goes.</returns>
    internal static int KeyOf(byte[] message)
    {
        if (message.Length == 3 && message[0] is (>= 0x90 and <= 0x92) or (>= 0x99 and <= 0x9B) or 0xB3 or 0xBF) return (message[0] << 8) | message[1];
        return message.Length > 9 && message[0] == 0xF0 && message[6] == 0x06 ? 0x10000 | (message[7] << 8) | message[8] : -1;
    }

    private void End(int wait)
    {
        if (thread is null) return;
        lock (gate)
        {
            ending = true;
            Monitor.Pulse(gate);
        }

        if (wait > 0) thread.Join(wait);
    }

    private void Run()
    {
        while (true)
        {
            byte[] message;
            lock (gate)
            {
                while (waiting.Count == 0 && !ending) Monitor.Wait(gate);
                if (waiting.Count == 0 || failed) return;
                (int key, message) = waiting.First!.Value;
                waiting.RemoveFirst();
                if (key >= 0) newest.Remove(key);
            }

            Give(message);
        }
    }

    private void Give(byte[] message)
    {
        try
        {
            if (!send(message)) failed = true;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            failed = true;   // whatever a listener of the ports did: a light never ends the Studio
        }
    }
}
