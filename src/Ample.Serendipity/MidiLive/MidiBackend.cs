using System.Runtime.InteropServices;
using NAudio;
using NAudio.Midi;

namespace Ample.Serendipity.MidiLive;

/// <summary>A port could not be opened or did not take a message; the message is a line for the person.</summary>
/// <param name="message">Why.</param>
public sealed class MidiPortException(string message) : Exception(message);

/// <summary>An open output.</summary>
public interface IMidiOutput : IDisposable
{
    /// <summary>Sends a short message.</summary>
    /// <param name="raw">The status in the low byte, then the data bytes.</param>
    void Send(int raw);

    /// <summary>Sends a whole system exclusive message.</summary>
    /// <param name="message">F0 to F7.</param>
    void Send(byte[] message);
}

/// <summary>The MIDI ports of a machine, as small as <see cref="MidiPorts"/> needs them: Windows in the Studio, a fake in the tests.</summary>
public interface IMidiBackend
{
    /// <summary>The names of the inputs, in the order of the machine (two devices can have the same name).</summary>
    /// <returns>The names.</returns>
    IReadOnlyList<string> Inputs();

    /// <summary>The names of the outputs, in the order of the machine.</summary>
    /// <returns>The names.</returns>
    IReadOnlyList<string> Outputs();

    /// <summary>Opens an input and starts it; the callbacks come on the thread of the driver. Throws <see cref="MidiPortException"/> when it cannot.</summary>
    /// <param name="index">Its place in <see cref="Inputs"/>.</param>
    /// <param name="message">Gets every short message.</param>
    /// <param name="sysEx">Gets the bytes of system exclusive messages; a long one comes in pieces.</param>
    /// <returns>What closes it.</returns>
    IDisposable OpenInput(int index, Action<int> message, Action<byte[]> sysEx);

    /// <summary>Opens an output. Throws <see cref="MidiPortException"/> when it cannot.</summary>
    /// <param name="index">Its place in <see cref="Outputs"/>.</param>
    /// <returns>The output.</returns>
    IMidiOutput OpenOutput(int index);
}

/// <summary>The MIDI ports of Windows (WinMM): their names through NAudio, the messages directly.</summary>
public sealed class WindowsMidiBackend : IMidiBackend
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Inputs() => Names(() => MidiIn.NumberOfDevices, i => MidiIn.DeviceInfo(i).ProductName);

    /// <inheritdoc/>
    public IReadOnlyList<string> Outputs() => Names(() => MidiOut.NumberOfDevices, i => MidiOut.DeviceInfo(i).ProductName);

    /// <inheritdoc/>
    public IDisposable OpenInput(int index, Action<int> message, Action<byte[]> sysEx) => OpenInput(new WindowsMidiInput.WinMm(), index, message, sysEx, StudioActivity.Shared);

    /// <summary>Opens an input whose messages are also told to what watches over the pauses of the Studio.</summary>
    /// <param name="calls">The calls of Windows.</param>
    /// <param name="index">Its place in the list of Windows.</param>
    /// <param name="message">Gets every short message.</param>
    /// <param name="sysEx">Gets the system exclusive messages.</param>
    /// <param name="activity">What is told.</param>
    /// <returns>What closes it.</returns>
    internal static IDisposable OpenInput(IMidiInCalls calls, int index, Action<int> message, Action<byte[]> sysEx, StudioActivity activity)
    {
        // each opening its own name: an old one that closes late lets go of no new key
        string input = "in " + Interlocked.Increment(ref opened).ToString(System.Globalization.CultureInfo.InvariantCulture);
        WindowsMidiInput made = new(
            calls,
            index,
            raw =>
            {
                activity.Midi(input, raw);
                message(raw);
            },
            sysEx);
        return new Told(made, activity, input);
    }

    private static int opened;

    private sealed class Told(WindowsMidiInput made, StudioActivity activity, string input) : IDisposable
    {
        public void Dispose()
        {
            made.Dispose();
            activity.MidiClosed(input);
        }
    }

    /// <inheritdoc/>
    public IMidiOutput OpenOutput(int index) => new Output(index);

    /// <summary>What a refusal of Windows means for the person. A USB device that another program uses says "allocated" or "no memory", depending on its driver.</summary>
    /// <param name="code">The code of WinMM.</param>
    /// <returns>One line.</returns>
    public static string Why(int code) => code switch
    {
        4 or 7 => "In use by another program.",
        2 or 6 => "The device is gone.",
        _ => $"Windows could not open it (code {code}).",
    };

    private static List<string> Names(Func<int> count, Func<int, string> name)
    {
        List<string> names = [];
        try
        {
            int n = count();
            for (int i = 0; i < n; i++) names.Add(name(i));
        }
        catch (MmException)
        {
            // a device went away while the list was read: the next look has the new list
        }

        return names;
    }

    // NAudio frees the bytes of a long message at once, while a driver may still read them; this keeps them until the driver is done
    private sealed class Output : IMidiOutput
    {
        private const int Done = 1;   // MHDR_DONE
        private static readonly int FlagsAt = (IntPtr.Size * 2) + 8, HeaderSize = IntPtr.Size == 8 ? 120 : 64;
        private readonly List<(IntPtr Header, IntPtr Bytes)> sent = [];
        private IntPtr handle;

        public Output(int index)
        {
            int code = midiOutOpen(out handle, index, IntPtr.Zero, IntPtr.Zero, 0);
            if (code != 0) throw new MidiPortException(Why(code));
        }

        public void Send(int raw) => Check(midiOutShortMsg(handle, raw));

        public void Send(byte[] message)
        {
            Free(all: false);
            if (sent.Count >= 256) throw new MidiPortException("The device does not take the messages.");
            IntPtr bytes = Marshal.AllocHGlobal(message.Length), header = Marshal.AllocHGlobal(HeaderSize);
            Marshal.Copy(message, 0, bytes, message.Length);
            Marshal.Copy(new byte[HeaderSize], 0, header, HeaderSize);
            Marshal.WriteIntPtr(header, bytes);
            Marshal.WriteInt32(header, IntPtr.Size, message.Length);
            Marshal.WriteInt32(header, IntPtr.Size + 4, message.Length);
            int code = midiOutPrepareHeader(handle, header, HeaderSize);
            if (code == 0)
            {
                code = midiOutLongMsg(handle, header, HeaderSize);
                if (code == 0)
                {
                    sent.Add((header, bytes));
                    return;
                }

                _ = midiOutUnprepareHeader(handle, header, HeaderSize);
            }

            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(bytes);
            Check(code);
        }

        public void Dispose()
        {
            if (handle == IntPtr.Zero) return;
            _ = midiOutReset(handle);   // every note off, every long message handed back
            Free(all: true);
            _ = midiOutClose(handle);
            handle = IntPtr.Zero;
        }

        private static void Check(int code)
        {
            if (code != 0) throw new MidiPortException(Why(code));
        }

        private void Free(bool all)
        {
            for (int i = sent.Count - 1; i >= 0; i--)
            {
                (IntPtr header, IntPtr bytes) = sent[i];
                if (!all && (Marshal.ReadInt32(header, FlagsAt) & Done) == 0) continue;
                if (midiOutUnprepareHeader(handle, header, HeaderSize) == 0)
                {
                    Marshal.FreeHGlobal(header);
                    Marshal.FreeHGlobal(bytes);
                }

                sent.RemoveAt(i);   // a header the driver still holds stays in memory: freeing it would let the driver read what is not there
            }
        }

        [DllImport("winmm.dll")]
        private static extern int midiOutOpen(out IntPtr handle, int device, IntPtr callback, IntPtr instance, int flags);

        [DllImport("winmm.dll")]
        private static extern int midiOutShortMsg(IntPtr handle, int message);

        [DllImport("winmm.dll")]
        private static extern int midiOutPrepareHeader(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiOutUnprepareHeader(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiOutLongMsg(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiOutReset(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern int midiOutClose(IntPtr handle);
    }
}
