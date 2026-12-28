using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Ample.Serendipity.Playback;

/// <summary>
/// A wait for a signal with a timeout that lasts what it says (Z105): on Windows a timed <see cref="WaitHandle.WaitOne(int)"/> lasts at least a tick of the
/// system timer (up to 15.6 ms), so a worker that waits "a millisecond" for a ring can sleep through several buffers. A waitable timer made with
/// CREATE_WAITABLE_TIMER_HIGH_RESOLUTION ends on time without changing the timer of the whole system. Where it cannot be made (an older Windows, another
/// system) the ordinary timed wait is used. Where the high-resolution timer is coarser than a plain timed wait (a VM whose system timer another process raised,
/// #2644), the plain wait is used too: the process measures both once, and a worker never wakes later than it would without this. One per thread; not the
/// audio thread.
/// </summary>
internal sealed class PreciseWait : IDisposable
{
    private const uint HighResolutionFlag = 0x2;   // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
    private const uint TimerAllAccess = 0x1F0003;

    private const int Probes = 5;
    private const int ProbeMicroseconds = 300;

    // measured once per process, on the first wait that has the timer (#2644)
    private static readonly Lazy<bool> TimerIsFaster = new(MeasureTimer, LazyThreadSafetyMode.ExecutionAndPublication);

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
            if (timer is not null && !TimerIsFaster.Value)
            {
                timer.Dispose();
                timer = null;
            }
        }

        both = timer is null ? [signal] : [signal, timer];
    }

    /// <summary>Gets whether the timeout is a high-resolution timer (false: the ordinary timed wait).</summary>
    public bool HighResolution => timer is not null;

    /// <summary>
    /// Gets whether the high-resolution timer should be used: its shortest wait of a few tries is not longer than the shortest plain timed wait of 1 ms.
    /// A tie keeps the timer (it does not change the timer of the whole system).
    /// </summary>
    /// <param name="timerMs">The waits of the timer, in milliseconds.</param>
    /// <param name="plainMs">The waits of a plain timed wait of 1 ms, in milliseconds.</param>
    /// <returns>True for the timer, false for the plain wait.</returns>
    internal static bool PickTimer(IReadOnlyList<double> timerMs, IReadOnlyList<double> plainMs)
    {
        ArgumentNullException.ThrowIfNull(timerMs);
        ArgumentNullException.ThrowIfNull(plainMs);
        if (timerMs.Count == 0 || plainMs.Count == 0) return true;
        return timerMs.Min() <= plainMs.Min();
    }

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

    private static bool MeasureTimer()
    {
        nint handle = CreateWaitableTimerExW(0, 0, HighResolutionFlag, TimerAllAccess);
        if (handle == 0) return false;
        using TimerHandle probe = new(handle);
        // the wait it falls back to (WaitOne in Wait), not one that looks like it: ManualResetEventSlim.Wait(1) can end at once, or take 200 ms on a busy machine (#2570)
        using AutoResetEvent never = new(false);
        double[] timed = new double[Probes];
        double[] plain = new double[Probes];
        for (int i = 0; i < Probes; i++)
        {
            long due = -10L * ProbeMicroseconds;
            long began = Stopwatch.GetTimestamp();
            if (!SetWaitableTimer(probe.SafeWaitHandle, ref due, 0, 0, 0, false)) return false;
            probe.WaitOne();
            timed[i] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            began = Stopwatch.GetTimestamp();
            never.WaitOne(1);
            plain[i] = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }

        return PickTimer(timed, plain);
    }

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
