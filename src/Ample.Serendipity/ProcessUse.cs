using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Ample.Serendipity;

/// <summary>What the Studio uses of the computer, its memory and its part of the processors, and how busy the whole computer is, read once a second.</summary>
/// <param name="clock">Gives the time (a test gives its own), or null for the stopwatch.</param>
/// <param name="spent">Gives the processor time the program used, or null for this process.</param>
/// <param name="computer">Gives the time all processors had and the part of it in which they did nothing, or null for this computer.</param>
internal sealed class ProcessUse(Func<TimeSpan>? clock = null, Func<TimeSpan>? spent = null, Func<(long All, long Idle)>? computer = null)
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(1);
    private readonly Func<TimeSpan> clock = clock ?? (() => Stopwatch.GetElapsedTime(0));
    private readonly Func<TimeSpan> spent = spent ?? (() => Environment.CpuUsage.TotalTime);
    private readonly Func<(long All, long Idle)> computer = computer ?? Times;
    private (TimeSpan At, TimeSpan Spent, (long All, long Idle) Computer)? last;

    /// <summary>Reads the use.</summary>
    /// <returns>The memory, and since the reading before the part of all processors that the Studio used and that all programs used together (0 to 1); null less
    /// than a second after it.</returns>
    public (long Bytes, double Cpu, double All)? Read()
    {
        TimeSpan now = clock();
        if (last is { } before && now - before.At < Between) return null;
        TimeSpan used = spent();
        double cpu = last is { } was ? (used - was.Spent) / (now - was.At) / Environment.ProcessorCount : 0;
        (long All, long Idle) times = computer();
        long passed = last is { } old ? times.All - old.Computer.All : 0;
        double all = passed > 0 ? 1 - ((times.Idle - last!.Value.Computer.Idle) / (double)passed) : 0;
        last = (now, used, times);
        cpu = Math.Clamp(cpu, 0, 1);
        return (Environment.WorkingSet, cpu, Math.Clamp(all, cpu, 1));   // the two clocks are not read at the same moment: the whole is never less than the part
    }

    /// <summary>The use as a line of text.</summary>
    /// <param name="bytes">The memory.</param>
    /// <param name="cpu">The part of all processors, from 0 to 1.</param>
    /// <param name="all">The same for all programs together.</param>
    /// <returns>For example "Memory 812 MB · CPU 14 % (PC 42 %)".</returns>
    public static string Text(long bytes, double cpu, double all)
    {
        double mb = bytes / (1024.0 * 1024);
        string memory = mb < 1024 ? mb.ToString("0", CultureInfo.InvariantCulture) + " MB" : (mb / 1024).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        return $"Memory {memory} · CPU {Percent(cpu)} (PC {Percent(all)})";
    }

    // with a decimal below 10: a quiet Studio is not at 0
    private static string Percent(double part) => (part * 100).ToString(part < 0.0995 ? "0.#" : "0", CultureInfo.InvariantCulture) + " %";

    private static (long All, long Idle) Times() => GetSystemTimes(out long idle, out long kernel, out long user) ? (kernel + user, idle) : (0, 0);   // idle is part of kernel

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
}
