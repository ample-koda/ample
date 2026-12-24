using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ample.Serendipity.MidiLive;

/// <summary>What Windows calls for an input, on the thread of the driver.</summary>
/// <param name="handle">The input.</param>
/// <param name="kind">What it is (MIM_...).</param>
/// <param name="instance">Not used.</param>
/// <param name="first">The short message, or the header of a long one.</param>
/// <param name="second">The time.</param>
internal delegate void MidiInCallback(IntPtr handle, int kind, IntPtr instance, IntPtr first, IntPtr second);

/// <summary>The calls of WinMM for an input; a test gives its own. Each gives the code of Windows, 0 when it worked.</summary>
internal interface IMidiInCalls
{
    /// <summary>Opens an input.</summary>
    /// <param name="handle">The input.</param>
    /// <param name="device">Its place in the list of Windows.</param>
    /// <param name="callback">What is called; it has to stay in memory until the input is closed.</param>
    /// <returns>The code.</returns>
    int Open(out IntPtr handle, int device, MidiInCallback callback);

    /// <summary>Prepares a buffer.</summary>
    /// <param name="handle">The input.</param>
    /// <param name="header">The header.</param>
    /// <returns>The code.</returns>
    int Prepare(IntPtr handle, IntPtr header);

    /// <summary>Takes a buffer back; fails while the driver has it.</summary>
    /// <param name="handle">The input.</param>
    /// <param name="header">The header.</param>
    /// <returns>The code.</returns>
    int Unprepare(IntPtr handle, IntPtr header);

    /// <summary>Hands a buffer to the driver.</summary>
    /// <param name="handle">The input.</param>
    /// <param name="header">The header.</param>
    /// <returns>The code.</returns>
    int AddBuffer(IntPtr handle, IntPtr header);

    /// <summary>Starts.</summary>
    /// <param name="handle">The input.</param>
    /// <returns>The code.</returns>
    int Start(IntPtr handle);

    /// <summary>Stops.</summary>
    /// <param name="handle">The input.</param>
    /// <returns>The code.</returns>
    int Stop(IntPtr handle);

    /// <summary>Gives every buffer back.</summary>
    /// <param name="handle">The input.</param>
    /// <returns>The code.</returns>
    int Reset(IntPtr handle);

    /// <summary>Closes; fails while the driver has a buffer.</summary>
    /// <param name="handle">The input.</param>
    /// <returns>The code.</returns>
    int Close(IntPtr handle);
}

/// <summary>
/// An input of Windows. NAudio drops a system exclusive message that Windows calls incomplete and does not hand its buffer back: after four of them no such message comes
/// in any more. The answer of a Launchkey to a picture is printed without its F7h (p20), so it can be one of these. Here every buffer goes back and the message gets its end.
/// </summary>
internal sealed class WindowsMidiInput : IDisposable
{
    /// <summary>How long closing waits for a message that is being handled, in milliseconds, unless the constructor says otherwise.</summary>
    public const int InsideMs = 500;

    private const int Data = 0x3C3, LongData = 0x3C4, LongError = 0x3C6;   // MIM_DATA, MIM_LONGDATA, MIM_LONGERROR
    private const int Buffers = 4, BufferSize = 1024;

    // inputs that Windows did not close: it can still call them, so they stay in memory
    private static readonly List<WindowsMidiInput> Kept = [];

    [ThreadStatic]
    private static WindowsMidiInput? handling;   // the input whose message this thread handles

    private readonly IMidiInCalls calls;
    private readonly Action<int> message;
    private readonly Action<byte[]> sysEx;
    private readonly MidiInCallback callback;   // held: Windows calls it for as long as the input is open
    private readonly List<(IntPtr Header, IntPtr Bytes)> buffers = [];
    private readonly IntPtr handle;
    private readonly int insideMs;
    private int inside;   // how many messages are being handled
    private int closing;

    /// <summary>Initializes a new instance of the <see cref="WindowsMidiInput"/> class: opens the input and starts it.</summary>
    /// <param name="calls">The calls of Windows.</param>
    /// <param name="index">Its place in the list of Windows.</param>
    /// <param name="message">Gets every short message, on the thread of the driver.</param>
    /// <param name="sysEx">Gets the bytes of system exclusive messages, a long one in pieces.</param>
    /// <param name="insideMs">How long closing waits for a message that is being handled; -1 is without a limit.</param>
    /// <exception cref="MidiPortException">It could not be opened or started; nothing stays open.</exception>
    public WindowsMidiInput(IMidiInCalls calls, int index, Action<int> message, Action<byte[]> sysEx, int insideMs = InsideMs)
    {
        (this.calls, this.message, this.sysEx, this.insideMs) = (calls, message, sysEx, insideMs);
        callback = Heard;
        int code = calls.Open(out handle, index, callback);
        if (code != 0) throw new MidiPortException(WindowsMidiBackend.Why(code));
        for (int i = 0; i < Buffers && code == 0; i++) code = MakeBuffer();
        if (code == 0) code = calls.Start(handle);   // after the buffers: nothing comes in before there is room for it
        if (code == 0) return;
        Dispose();
        throw new MidiPortException(WindowsMidiBackend.Why(code));
    }

    /// <summary>Gets or sets what hears that closing waits for a message (a test).</summary>
    internal Action? Waits { get; set; }

    /// <summary>Gets the size of a MIDIHDR.</summary>
    internal static int HeaderSize { get; } = IntPtr.Size == 8 ? 120 : 64;

    /// <summary>Gets how many inputs Windows did not close.</summary>
    internal static int KeptOpen
    {
        get
        {
            lock (Kept) return Kept.Count;
        }
    }

    /// <summary>A system exclusive message that Windows gave as incomplete, with its end.</summary>
    /// <param name="bytes">What came in.</param>
    /// <returns>The same with F7h at its end, once.</returns>
    internal static byte[] Ended(byte[] bytes) => bytes.Length > 0 && bytes[^1] == 0xF7 ? bytes : [.. bytes, 0xF7];

    /// <summary>
    /// Closes. Waits for a message that is being handled (for a limited time): it can be handing its buffer back, and a buffer that comes after the reset keeps
    /// the input open. Called by a listener on the thread of the driver it returns at once and closes on another thread.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref closing, 1) != 0) return;   // from here no buffer goes back to the driver
        if (ReferenceEquals(handling, this)) ThreadPool.QueueUserWorkItem(_ => Close());   // it cannot wait for itself, and WinMM is not closed from its own callback
        else Close();
    }

    private void Close()
    {
        if (Volatile.Read(ref inside) != 0)
        {
            Waits?.Invoke();
            SpinWait.SpinUntil(() => Volatile.Read(ref inside) == 0, insideMs);
        }

        _ = calls.Stop(handle);
        if (!TryClose() && !TryClose())
        {
            lock (Kept) Kept.Add(this);
            Trace.TraceError("MIDI in: Windows did not close an input.");
        }

        GC.KeepAlive(callback);
    }

    private bool TryClose()
    {
        _ = calls.Reset(handle);
        for (int i = buffers.Count - 1; i >= 0; i--)
        {
            (IntPtr header, IntPtr bytes) = buffers[i];
            if (calls.Unprepare(handle, header) != 0) continue;   // the driver still has it: it stays in memory
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(bytes);
            buffers.RemoveAt(i);
        }

        return calls.Close(handle) == 0;
    }

    private int MakeBuffer()
    {
        IntPtr bytes = Marshal.AllocHGlobal(BufferSize), header = Marshal.AllocHGlobal(HeaderSize);
        Marshal.Copy(new byte[HeaderSize], 0, header, HeaderSize);
        Marshal.WriteIntPtr(header, bytes);
        Marshal.WriteInt32(header, IntPtr.Size, BufferSize);
        int code = calls.Prepare(handle, header);
        if (code != 0)
        {
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(bytes);
            return code;
        }

        buffers.Add((header, bytes));
        return calls.AddBuffer(handle, header);
    }

    // on the thread of the driver
    private void Heard(IntPtr from, int kind, IntPtr instance, IntPtr first, IntPtr second)
    {
        Interlocked.Increment(ref inside);   // first, and then the look at closing: closing waits for every message that did not see it
        WindowsMidiInput? before = handling;
        handling = this;
        try
        {
            if (Volatile.Read(ref closing) != 0) return;
            if (kind == Data) message(unchecked((int)first.ToInt64()));
            else if (kind is LongData or LongError) Long(first, kind == LongError);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Trace.TraceError("MIDI in, a listener failed: " + e.Message);   // nothing goes back into the driver
        }
        finally
        {
            handling = before;
            Interlocked.Decrement(ref inside);
        }
    }

    private void Long(IntPtr header, bool incomplete)
    {
        byte[] bytes = new byte[Math.Clamp(Marshal.ReadInt32(header, IntPtr.Size + 4), 0, BufferSize)];
        Marshal.Copy(Marshal.ReadIntPtr(header), bytes, 0, bytes.Length);
        if (Volatile.Read(ref closing) == 0) _ = calls.AddBuffer(handle, header);
        if (bytes.Length > 0) sysEx(incomplete ? Ended(bytes) : bytes);
    }

    /// <summary>The calls of Windows itself.</summary>
    internal sealed class WinMm : IMidiInCalls
    {
        private const int CallFunction = 0x30000;   // CALLBACK_FUNCTION

        /// <inheritdoc/>
        public int Open(out IntPtr handle, int device, MidiInCallback callback) => midiInOpen(out handle, device, callback, IntPtr.Zero, CallFunction);

        /// <inheritdoc/>
        public int Prepare(IntPtr handle, IntPtr header) => midiInPrepareHeader(handle, header, HeaderSize);

        /// <inheritdoc/>
        public int Unprepare(IntPtr handle, IntPtr header) => midiInUnprepareHeader(handle, header, HeaderSize);

        /// <inheritdoc/>
        public int AddBuffer(IntPtr handle, IntPtr header) => midiInAddBuffer(handle, header, HeaderSize);

        /// <inheritdoc/>
        public int Start(IntPtr handle) => midiInStart(handle);

        /// <inheritdoc/>
        public int Stop(IntPtr handle) => midiInStop(handle);

        /// <inheritdoc/>
        public int Reset(IntPtr handle) => midiInReset(handle);

        /// <inheritdoc/>
        public int Close(IntPtr handle) => midiInClose(handle);

        [DllImport("winmm.dll")]
        private static extern int midiInOpen(out IntPtr handle, int device, MidiInCallback callback, IntPtr instance, int flags);

        [DllImport("winmm.dll")]
        private static extern int midiInPrepareHeader(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiInUnprepareHeader(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiInAddBuffer(IntPtr handle, IntPtr header, int size);

        [DllImport("winmm.dll")]
        private static extern int midiInStart(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern int midiInStop(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern int midiInReset(IntPtr handle);

        [DllImport("winmm.dll")]
        private static extern int midiInClose(IntPtr handle);
    }
}
