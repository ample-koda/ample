using System.Collections.Concurrent;
using System.Diagnostics;
using Ample.Audio.Streaming;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The one thread that talks to an output: whoever sends leaves the message here and goes on, so a driver that is slow holds up its own device only, and one that never
/// comes back holds up nobody. The messages go out in the order they came. The queue has a limit; closing waits for a moment, then the thread is left behind (it is a
/// background thread, so the Studio ends without it).
/// </summary>
internal sealed class OutputSender
{
    /// <summary>The most messages that wait; more are refused.</summary>
    public const int MostWaiting = 4096;

    private static readonly ConcurrentDictionary<string, bool> Told = new(StringComparer.Ordinal);   // the ports whose fault was told
    private readonly object gate = new();   // the queue and the flags; never held while the driver works
    private readonly LinkedList<Item> queue = new();
    private readonly Func<IMidiOutput> open;
    private readonly Action<byte[]> sent;
    private readonly Thread thread;
    private bool closing;
    private bool refused;
    private long since;   // when the driver got the message it is busy with, 0 when it is free

    /// <summary>Initializes a new instance of the <see cref="OutputSender"/> class; the port is opened for the first message, on its thread.</summary>
    /// <param name="name">The port, for the name of the thread.</param>
    /// <param name="open">Opens the port.</param>
    /// <param name="sent">Hears every message that was sent, on this thread.</param>
    public OutputSender(string name, Func<IMidiOutput> open, Action<byte[]> sent)
    {
        this.open = open;
        this.sent = sent;
        thread = new Thread(Run) { IsBackground = true, Name = "MIDI out: " + name, Priority = ThreadPriority.Highest };
        thread.Start();
    }

    /// <summary>Gets a value indicating whether the port did not open or a message failed.</summary>
    public bool Refused
    {
        get
        {
            lock (gate) return refused;
        }
    }

    /// <summary>Gets how long the driver has not come back from one message, in milliseconds; 0 when it is free.</summary>
    public long StuckMs
    {
        get
        {
            lock (gate) return since == 0 ? 0 : (long)Stopwatch.GetElapsedTime(since).TotalMilliseconds;
        }
    }

    /// <summary>Gets a value indicating whether a message waits or is with the driver.</summary>
    public bool IsBusy
    {
        get
        {
            lock (gate) return since != 0 || queue.Count > 0;
        }
    }

    /// <summary>Leaves a message.</summary>
    /// <param name="message">The bytes; they are not copied.</param>
    /// <param name="slot">Takes the place of a message of the same slot that still waits; null: every message goes out.</param>
    /// <returns>False when the port failed or too much waits.</returns>
    public bool Post(byte[] message, int? slot = null)
    {
        lock (gate)
        {
            if (closing || refused) return false;
            if (slot is not null)
            {
                for (LinkedListNode<Item>? at = queue.First; at is not null; at = at.Next)
                {
                    if (at.Value.Slot != slot) continue;
                    at.Value = new Item(message, slot);
                    return true;
                }
            }

            if (queue.Count >= MostWaiting) return false;
            queue.AddLast(new Item(message, slot));
            Monitor.Pulse(gate);
            return true;
        }
    }

    /// <summary>Whether a message of a slot was not handed to the driver yet, or is with it now.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>True when its bytes are still in use.</returns>
    public bool IsWaiting(int slot)
    {
        lock (gate) return busy == slot || queue.Any(i => i.Slot == slot);
    }

    /// <summary>Asks the thread to end: what waits still goes out, unless the device is gone.</summary>
    /// <param name="gone">Whether the device is gone.</param>
    public void End(bool gone)
    {
        lock (gate)
        {
            closing = true;
            if (gone) queue.Clear();
            Monitor.PulseAll(gate);
        }
    }

    /// <summary>Waits for the end, for a moment.</summary>
    /// <param name="ms">The most milliseconds.</param>
    /// <returns>False when the driver did not come back.</returns>
    public bool Ended(int ms)
    {
        if (thread.Join(Math.Max(0, ms))) return true;
        lock (gate) queue.Clear();   // when the driver does come back it only closes
        return false;
    }

    private int? busy;

    private void Run()
    {
        IMidiOutput? device = null;
        try
        {
            while (Next() is { } item)
            {
                device ??= open();
                byte[] m = item.Message;
                if (m[0] == 0xF0) device.Send(m);
                else device.Send(m[0] | (m.Length > 1 ? m[1] << 8 : 0) | (m.Length > 2 ? m[2] << 16 : 0));
                Free();
                Tell(m);
            }
        }
        catch (MidiPortException)
        {
            Refuse();
        }
#pragma warning disable CA1031 // this is the whole work of a thread: an exception that leaves it ends the program
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Refuse();
            if (Told.TryAdd(thread.Name!, true)) LiveFault.Tell(thread.Name + " failed; the output is tried again", ex);   // once for a port, or every new try would say it
        }
        finally
        {
            Free();
            Close(device);
        }
    }

    // the port is tried again at the next look at the list (MidiPorts.Refresh)
    private void Refuse()
    {
        lock (gate)
        {
            refused = true;
            queue.Clear();
        }
    }

    private Item? Next()
    {
        lock (gate)
        {
            while (queue.Count == 0)
            {
                if (closing) return null;
                Monitor.Wait(gate);
            }

            Item item = queue.First!.Value;
            queue.RemoveFirst();
            (busy, since) = (item.Slot, Stopwatch.GetTimestamp());
            return item;
        }
    }

    private void Free()
    {
        lock (gate) (busy, since) = (null, 0);
    }

    // a listener that fails (the monitor) does not end the output of the device
    private void Tell(byte[] message)
    {
        try
        {
            sent(message);
        }
#pragma warning disable CA1031 // whatever the listener does
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Trace.TraceError("MIDI out, a listener failed: " + ex.Message);
        }
    }

    private static void Close(IMidiOutput? device)
    {
        try
        {
            device?.Dispose();
        }
        catch (MidiPortException)
        {
            // it was pulled out
        }
#pragma warning disable CA1031 // the end of the thread: nobody is above it
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Trace.TraceError("MIDI out, a port did not close: " + ex.Message);
        }
    }

    private sealed record Item(byte[] Message, int? Slot);
}
