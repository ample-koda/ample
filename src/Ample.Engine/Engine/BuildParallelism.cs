using System.Text.Json;

namespace Ample.Engine.Engine;

/// <summary>
/// How many blocks a build may render at the same time. The server has one limit, by default and at most the number of cores of the machine (one block per core);
/// <c>ample serve --parallelism N</c> (or the environment variable <c>AMPLE_PARALLELISM</c>) can lower it, never raise it above the cores. A project may ask for fewer
/// (<c>settings.build.parallelism</c> in project.json) and never for more than the server allows. A caller that asks for a number itself (Lite asks for 2, a test for 1) gets
/// that number or less: never more than the project or the server allows. The number changes how fast a build is, never what it makes.
/// </summary>
public static class BuildParallelism
{
    private static int serverLimit;

    /// <summary>Gets the number of cores of this machine (at least 1).</summary>
    public static int Cores => Math.Max(1, Environment.ProcessorCount);

    /// <summary>Gets what the server allows: the configured number, but between 1 and the cores; the cores when nothing is configured.</summary>
    public static int ServerLimit => Limit(serverLimit);

    /// <summary>The limit that a configured number gives: at least 1 and at most the cores; the cores when nothing is configured.</summary>
    /// <param name="configured">The configured number, or null or 0 for none.</param>
    /// <returns>The limit.</returns>
    public static int Limit(int? configured) => configured is > 0 ? Math.Min(configured.Value, Cores) : Cores;

    /// <summary>Sets the limit of this server (null or 0 for the default: the cores).</summary>
    /// <param name="requested">The wanted limit; more than the cores is cut back to the cores.</param>
    public static void ConfigureServer(int? requested) => serverLimit = requested is > 0 ? requested.Value : 0;

    /// <summary>The number of blocks a build may render at the same time.</summary>
    /// <param name="requested">What the caller asks for (0 or less: no wish, take the project's or the server's number).</param>
    /// <param name="project">What the project asks for, or null.</param>
    /// <returns>At least 1 and at most the limit of the server.</returns>
    public static int Effective(int requested, int? project) => Effective(requested, project, ServerLimit);

    /// <summary>The same for a given limit of the server (no global state).</summary>
    /// <param name="requested">What the caller asks for (0 or less: no wish).</param>
    /// <param name="project">What the project asks for, or null.</param>
    /// <param name="limit">The limit of the server.</param>
    /// <returns>At least 1 and at most the limit.</returns>
    public static int Effective(int requested, int? project, int limit)
    {
        int wanted = requested > 0 && project is > 0 ? Math.Min(requested, project.Value) : requested > 0 ? requested : project is > 0 ? project.Value : limit;
        return Math.Clamp(wanted, 1, limit);
    }

    /// <summary>
    /// The bytes one block may hold while it renders, per frame of the song (measured 2026-12-19 on a 7-minute song of 52 blocks: 15.4 GB at 12 blocks at a
    /// time, 5.5 GB at 2, so 1.3 to 2.5 GB per block for 18.7 million frames). A block holds its inputs, the buffers of its renderer and its take, each as long
    /// as the song; 96 bytes a frame is the middle of what was measured.
    /// </summary>
    public const long BytesPerFrame = 96;

    /// <summary>The part of the memory that is free when the build starts that the blocks rendering at the same time may use; the rest stays for the program and the machine.</summary>
    public const double MemoryShare = 0.7;

    /// <summary>The part in the Studio, where other programs work beside it (2026-12-25: a build of a 7-minute song took 5.9 GB).</summary>
    public const double StudioMemoryShare = 0.5;

    private static double memoryShare = MemoryShare;

    /// <summary>Sets the part of the free memory for the builds of this program.</summary>
    /// <param name="share">More than 0 and at most 1.</param>
    public static void ConfigureMemoryShare(double share)
    {
        if (!(share > 0 && share <= 1)) throw new ArgumentOutOfRangeException(nameof(share), share, "More than 0 and at most 1.");
        Volatile.Write(ref memoryShare, share);
    }

    /// <summary>
    /// How many blocks may render at the same time so that their buffers fit in the memory (owner, 2026-12-19: a 7-minute song of 142 blocks took 21 GB):
    /// the budget over the bytes of one block, at least 1. A short song gets the full number; only a long song on a machine with little free memory gets fewer.
    /// </summary>
    /// <param name="frames">The frames every block is made over (the bars times the samples of a bar).</param>
    /// <param name="budgetBytes">The bytes the blocks may use together; 0 or less: no budget.</param>
    /// <returns>The number of blocks, or int.MaxValue when there is no budget.</returns>
    public static int ByMemory(long frames, long budgetBytes)
    {
        if (budgetBytes <= 0 || frames <= 0) return int.MaxValue;
        long perBlock = Math.Max(1, frames) * BytesPerFrame;
        return (int)Math.Clamp(budgetBytes / perBlock, 1, int.MaxValue);
    }

    /// <summary>
    /// The bytes the blocks of a build may use together: <c>AMPLE_BUILD_MEMORY_GB</c> when it is set (a number of GB; 0 switches the budget off), else the
    /// project's <c>settings.build.memoryGb</c>, else the part of this program (<see cref="MemoryShare"/>, or <see cref="ConfigureMemoryShare"/>)
    /// of the memory that is free (what the runtime reports: the machine's memory or
    /// the limit of its container, less what is in use).
    /// </summary>
    /// <param name="projectRoot">The project folder, or null.</param>
    /// <returns>The bytes, or 0 when the free memory is not known or the budget is off.</returns>
    public static long MemoryBudget(string? projectRoot = null)
    {
        const double Gb = 1024.0 * 1024 * 1024;
        if (double.TryParse(Environment.GetEnvironmentVariable("AMPLE_BUILD_MEMORY_GB"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double gb))
        {
            return gb <= 0 ? 0 : (long)(gb * Gb);
        }

        if (projectRoot is not null && MemoryGbOfProject(projectRoot) is { } own) return own <= 0 ? 0 : (long)(own * Gb);

        GCMemoryInfo info = GC.GetGCMemoryInfo();
        if (info.Index == 0)
        {
            // before the first collection the runtime reports no load at all, so a busy machine would look empty: one young collection measures it
            GC.Collect(0, GCCollectionMode.Forced, blocking: true);
            info = GC.GetGCMemoryInfo();
        }

        long hardLimit = GC.GetConfigurationVariables().TryGetValue("GCHeapHardLimit", out object? limit) && limit is long l ? l : 0;
        return FreeBudget(info.TotalAvailableMemoryBytes, info.MemoryLoadBytes, info.TotalCommittedBytes, hardLimit, Volatile.Read(ref memoryShare));
    }

    /// <summary>
    /// The budget from what the runtime reports: a part of the free memory, at least a tenth of the total. Under a heap limit
    /// (<c>DOTNET_GCHeapHardLimit</c>, or its percent) the total is the limit while the load is still the machine's, so the free part is the limit less
    /// what the heap has taken (2026-12-22: under a limit of 8 GB on a machine with 19 GB in use the build made one block at a time, 55 s instead of 12 s).
    /// </summary>
    /// <param name="total">The memory the runtime may use (the machine's, its container's, or the heap limit).</param>
    /// <param name="load">The memory in use on the machine.</param>
    /// <param name="committed">The memory the heap of this process has taken.</param>
    /// <param name="hardLimit">The heap limit, or 0 for none.</param>
    /// <param name="share">The part of the free memory.</param>
    /// <returns>The bytes, or 0 when the total is not known.</returns>
    internal static long FreeBudget(long total, long load, long committed, long hardLimit, double share = MemoryShare)
    {
        if (total <= 0) return 0;
        long free = hardLimit > 0 ? hardLimit - committed : total - load;
        free = Math.Max(free, total / 10);   // a machine that reports nearly everything in use still builds, one block at a time
        return (long)(free * share);
    }

    private static string ProjectFile(string projectRoot) =>
        Path.Combine(projectRoot, Ample.Storage.Projects.ProjectLayout.AmpleFolder, Ample.Storage.Projects.ProjectLayout.ProjectFile);

    /// <summary>Reads the memory a project allows its builds (<c>settings.build.memoryGb</c> of its project.json, in GB; 0 switches the budget off), or null.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The number of GB, or null when it says nothing or the file cannot be read.</returns>
    public static double? MemoryGbOfProject(string projectRoot)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(Ample.Audio.IO.AtomicFile.ReadShared(ProjectFile(projectRoot)));
            return doc.RootElement.TryGetProperty("settings", out JsonElement settings) && settings.TryGetProperty("build", out JsonElement build)
                && build.TryGetProperty("memoryGb", out JsonElement value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Reads what a project asks for (<c>settings.build.parallelism</c> of its project.json), or null when it says nothing or the file cannot be read.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The number, or null.</returns>
    public static int? OfProject(string projectRoot)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(Ample.Audio.IO.AtomicFile.ReadShared(ProjectFile(projectRoot)));
            return doc.RootElement.TryGetProperty("settings", out JsonElement settings) && settings.TryGetProperty("build", out JsonElement build) && build.TryGetProperty("parallelism", out JsonElement number) && number.ValueKind == JsonValueKind.Number && number.TryGetInt32(out int value) && value > 0 ? value : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
