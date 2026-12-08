using System.Runtime.InteropServices;

namespace Ample.Engine.Segments;

/// <summary>The processor of this machine, as <c>pulse.threads</c> counts it.</summary>
public static class PulseCores
{
    /// <summary>Gets the logical processors (the virtual cores).</summary>
    public static int Logical => Math.Max(1, Environment.ProcessorCount);

    /// <summary>Gets the physical cores; where the system does not say, half the logical processors.</summary>
    public static int Physical { get; } = Count();

    private static int Count()
    {
        int guess = Math.Max(1, Environment.ProcessorCount / 2);
        if (!OperatingSystem.IsWindows()) return guess;
        const int processorCore = 0;
        uint length = 0;
        _ = GetLogicalProcessorInformationEx(processorCore, IntPtr.Zero, ref length);
        if (length == 0) return guess;
        IntPtr buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(processorCore, buffer, ref length)) return guess;
            int cores = 0;
            // one record per core: an int that names it, then the record's size
            for (int at = 0; at + 8 <= (int)length; cores++)
            {
                int size = Marshal.ReadInt32(buffer, at + 4);
                if (size <= 0) break;
                at += size;
            }

            return cores > 0 ? Math.Min(cores, Environment.ProcessorCount) : guess;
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
