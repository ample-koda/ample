using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ample.Engine.Segments;

/// <summary>The processor of this machine, as <c>pulse.threads</c> counts it.</summary>
/// <remarks>
/// Windows in a 64-bit process says which logical processors share a core; that is read. What it does not see: a performance and an efficiency core count the same; on a machine
/// with more than one processor group (over 64 logical processors) every core counts, whatever the affinity says. A 32-bit process has another layout of the records, and Linux
/// and macOS are not asked: there it is half the logical processors, which is too few on a processor without two threads per core. It never throws: a count that cannot be
/// made is that half.
/// </remarks>
public static class PulseCores
{
    /// <summary>Gets the logical processors (the virtual cores).</summary>
    public static int Logical => Math.Max(1, Environment.ProcessorCount);

    /// <summary>Gets the physical cores this process may use (its affinity counts); where the system does not say, half the logical processors.</summary>
    public static int Physical { get; } = Count();

    /// <summary>Counts the cores in what Windows says about them, as far as the process may use one of their logical processors.</summary>
    /// <param name="records">One SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX per core, of a 64-bit process.</param>
    /// <param name="allowed">The affinity mask of the process; 0, or a machine with more than one processor group, counts every core.</param>
    /// <returns>The cores; 0 when nothing could be read.</returns>
    internal static int CoresIn(ReadOnlySpan<byte> records, ulong allowed)
    {
        const int sizeAt = 4, maskAt = 32, groupAt = 40, needed = 42;   // the first GROUP_AFFINITY of a core: a core lies in one group
        int all = 0, mine = 0;
        bool groups = false;
        for (int at = 0; at + needed <= records.Length; all++)
        {
            ReadOnlySpan<byte> core = records[at..];
            int size = BitConverter.ToInt32(core[sizeAt..]);
            if (size < needed) break;
            groups |= BitConverter.ToUInt16(core[groupAt..]) != 0;
            if ((BitConverter.ToUInt64(core[maskAt..]) & allowed) != 0) mine++;
            at += size;
        }

        return allowed == 0 || groups ? all : mine;
    }

    private static int Count() =>
        CountFrom(OperatingSystem.IsWindows() && Environment.Is64BitProcess ? Records : null, Affinity, Environment.ProcessorCount);

    /// <summary>Counts the cores with what the system says, and falls back when it says nothing or fails: this runs when the type is loaded, where an error would end every Pulse.</summary>
    /// <param name="records">Gives the records of Windows, or null where there are none to ask for.</param>
    /// <param name="affinity">Gives the affinity mask of the process.</param>
    /// <param name="logical">The logical processors the process may use.</param>
    /// <returns>The cores, 1 or more.</returns>
    internal static int CountFrom(Func<byte[]>? records, Func<ulong> affinity, int logical)
    {
        int guess = Math.Max(1, logical / 2);
        if (records is null) return guess;
        try
        {
            byte[] said = records();
            ulong allowed = 0;
            try
            {
                allowed = affinity();
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or PlatformNotSupportedException)
            {
                // every core counts then; the logical processors below already leave out what the process may not use
            }

            int cores = CoresIn(said, allowed);
            return cores > 0 ? Math.Min(cores, Math.Max(1, logical)) : guess;
        }
        catch (Exception ex) when (ex is Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return guess;
        }
    }

    private static ulong Affinity()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return 0;   // the others have none
        using Process self = Process.GetCurrentProcess();
        return unchecked((ulong)(long)self.ProcessorAffinity);
    }

    private static byte[] Records()
    {
        const int processorCore = 0;
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(processorCore, IntPtr.Zero, ref length);
        if (length == 0) return [];
        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(processorCore, buffer, ref length)) return [];
            byte[] records = new byte[length];
            Marshal.Copy(buffer, records, 0, records.Length);
            return records;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);
}
