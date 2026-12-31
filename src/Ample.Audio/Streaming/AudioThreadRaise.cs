using System.Runtime.InteropServices;

namespace Ample.Audio.Streaming;

/// <summary>What was done for a thread that fills a sound card.</summary>
public enum AudioThreadState
{
    /// <summary>Nothing was asked, or the thread left.</summary>
    None,

    /// <summary>The thread is in the class Windows keeps for audio (MMCSS, "Pro Audio").</summary>
    ProAudio,

    /// <summary>Windows refused the class: the thread has the highest priority of the runtime.</summary>
    HighPriority,

    /// <summary>The highest priority was asked where nothing shows that it does anything (Wine, Linux, Android).</summary>
    HighPriorityAsked,

    /// <summary>A system for which nothing is built (macOS): the thread is as it was.</summary>
    NotBuilt,
}

/// <summary>
/// Raises the thread that fills a sound card, per system; the one place with the calls of Windows for it. Windows: the audio class (MMCSS, "Pro Audio"),
/// and the highest priority of the runtime when Windows refuses. Wine: recognised, never the class (Wine answers "joined" and does nothing), the highest
/// priority of the runtime, never called raised. Linux and Android: the highest priority of the runtime, which the system may ignore (a real-time class is
/// the system's to give to a user: its limits or rtkit). macOS: not built. A system that refuses is never an error and never a message; what was done can
/// be read.
/// </summary>
public static class AudioThreadRaise
{
    // what Wine gives for every thread (seen with Wine 9.0): "joined", and nothing is raised
    private const nint WineHandle = 0x12345678;

    private static readonly Lazy<bool> Wine = new(IsWine);
    private static long joins;
    private static long leaves;
    private static long refusals;

    /// <summary>Gets a value indicating whether this is Windows as Wine gives it.</summary>
    public static bool UnderWine => Wine.Value;

    /// <summary>Gets how many times a thread joined the class of Windows in this process.</summary>
    public static long Joins => Interlocked.Read(ref joins);

    /// <summary>Gets how many times the handle of a join was given back to Windows in this process.</summary>
    public static long Leaves => Interlocked.Read(ref leaves);

    /// <summary>Gets how many times Windows did not take a handle back in this process.</summary>
    public static long LeavesRefused => Interlocked.Read(ref refusals);

    /// <summary>Gets the words for a state, for one line of a settings page.</summary>
    /// <param name="state">The state.</param>
    /// <returns>The words; empty for <see cref="AudioThreadState.None"/>.</returns>
    public static string Words(AudioThreadState state) => state switch
    {
        AudioThreadState.ProAudio => "Pro Audio",
        AudioThreadState.HighPriority => "high priority",
        AudioThreadState.HighPriorityAsked => "high priority asked",
        AudioThreadState.NotBuilt => "not raised on this system",
        _ => string.Empty,
    };

    /// <summary>Raises the calling thread. Never throws.</summary>
    /// <param name="handle">What <see cref="Leave"/> gives back, or 0.</param>
    /// <returns>What was done.</returns>
    public static AudioThreadState Enter(out nint handle) =>
        Enter(out handle, Join, OperatingSystem.IsWindows(), UnderWine, OperatingSystem.IsMacOS() || OperatingSystem.IsIOS());

    /// <summary>Raises the calling thread as Windows does, with the call of Windows in the caller's hands (a test).</summary>
    /// <param name="join">Joins the class and gives its handle, or 0 when refused.</param>
    /// <param name="handle">What was joined with, or 0.</param>
    /// <returns>What was done.</returns>
    public static AudioThreadState Enter(Func<nint> join, out nint handle) => Enter(out handle, join, windows: true, wine: false, mac: false);

    /// <summary>
    /// Gives back what <see cref="Enter(out nint)"/> took, from any thread, also after the thread that joined has ended. Never throws; 0 does nothing.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <returns>True when Windows took it back.</returns>
    public static bool Leave(nint handle)
    {
        if (handle == 0 || !OperatingSystem.IsWindows()) return false;
        try
        {
            if (!NativeMethods.AvRevertMmThreadCharacteristics(handle))
            {
                Interlocked.Increment(ref refusals);
                return false;
            }

            Interlocked.Increment(ref leaves);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // the branch per system, with the system in a test's hands
    internal static AudioThreadState Enter(out nint handle, Func<nint> join, bool windows, bool wine, bool mac)
    {
        handle = 0;
        if (mac) return AudioThreadState.NotBuilt;
        bool asked = !windows || wine;
        if (!asked)
        {
            try
            {
                nint got = join();
                if (got == WineHandle) asked = true;   // Wine that hides its name
                else if (got != 0)
                {
                    handle = got;
                    return AudioThreadState.ProAudio;
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException or BadImageFormatException)
            {
                // no avrt.dll (a stripped Windows)
            }
        }

        try
        {
            Thread.CurrentThread.Priority = ThreadPriority.Highest;
        }
        catch (Exception ex) when (ex is ThreadStateException or PlatformNotSupportedException)
        {
            // it plays on as it was
        }

        return asked ? AudioThreadState.HighPriorityAsked : AudioThreadState.HighPriority;
    }

    private static nint Join()
    {
        uint index = 0;
        nint got = NativeMethods.AvSetMmThreadCharacteristics("Pro Audio", ref index);
        if (got != 0 && got != WineHandle) Interlocked.Increment(ref joins);
        return got;
    }

    private static bool IsWine()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            return NativeLibrary.TryLoad("ntdll.dll", out nint ntdll) && NativeLibrary.TryGetExport(ntdll, "wine_get_version", out _);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or ArgumentException)
        {
            return false;
        }
    }

    private static class NativeMethods
    {
        [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static extern nint AvSetMmThreadCharacteristics(string task, ref uint index);

        [DllImport("avrt.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AvRevertMmThreadCharacteristics(nint handle);
    }
}
