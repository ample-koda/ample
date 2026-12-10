using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A wait for a signal with a timeout that lasts what it says (Z105): on Windows a timed <see cref="WaitHandle.WaitOne(int)"/> lasts at least a tick of the
/// system timer (up to 15.6 ms), so a worker that waits "a millisecond" for a ring can sleep through several buffers. A waitable timer made with
/// CREATE_WAITABLE_TIMER_HIGH_RESOLUTION ends on time without changing the timer of the whole system. Where it cannot be made (an older Windows, another
/// system) the ordinary timed wait is used. One per thread; not the audio thread.
/// </summary>
internal sealed class PreciseWait : IDisposable
{
    private const uint HighResolutionFlag = 0x2;   // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
    private const uint TimerAllAccess = 0x1F0003;

    private readonly WaitHandle signal;
    private readonly TimerHandle? timer;
    private readonly WaitHandle[] both;

    /// <summary>Initializes a new instance of the <see cref="PreciseWait"/> class.</summary>
    /// <param name="signal">What ends the wait early.</param>
    public PreciseWait(WaitHandle signal)
    {
        this.signal = signal ?? throw new ArgumentNullException(nameof(signal));
        if (OperatingSystem.IsWindows())
        {
            nint handle = CreateWaitableTimerExW(0, 0, HighResolutionFlag, TimerAllAccess);
            if (handle != 0) timer = new TimerHandle(handle);
        }

        both = timer is null ? [signal] : [signal, timer];
    }

    /// <summary>Gets whether the timeout is a high-resolution timer (false: the ordinary timed wait).</summary>
    public bool HighResolution => timer is not null;

    /// <summary>Waits for the signal or the time, whichever comes first.</summary>
    /// <param name="microseconds">The longest wait.</param>
    /// <returns>True when the signal ended it.</returns>
    public bool Wait(int microseconds)
    {
        if (timer is null) return signal.WaitOne(Math.Max(1, (microseconds + 999) / 1000));
        long due = -10L * Math.Max(1, microseconds);   // relative, in units of 100 ns
        if (!SetWaitableTimer(timer.SafeWaitHandle, ref due, 0, 0, 0, false)) return signal.WaitOne(Math.Max(1, (microseconds + 999) / 1000));
        return WaitHandle.WaitAny(both) == 0;
    }

    /// <inheritdoc/>
    public void Dispose() => timer?.Dispose();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint CreateWaitableTimerExW(nint attributes, nint name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimer(
        SafeWaitHandle timer, ref long dueTime, int period, nint completion, nint argument, [MarshalAs(UnmanagedType.Bool)] bool resume);

    private sealed class TimerHandle : WaitHandle
    {
        public TimerHandle(nint handle) => SafeWaitHandle = new SafeWaitHandle(handle, ownsHandle: true);
    }
}
