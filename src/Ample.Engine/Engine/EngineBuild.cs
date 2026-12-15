using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The build of the engine code that makes a take: the module version ids of the engine, the audio library, the language, the deterministic maths
/// (Ample.Math, #2717) and the renderer's own assembly. It is part of every block plan, so a rebuilt engine whose code changed renders again instead of playing takes of the old code.
/// The builds are deterministic, so the same code gives the same id; any change in those assemblies gives a new one (all their takes render again).
/// </summary>
internal static class EngineBuild
{
    private static readonly AsyncLocal<string?> Forced = new();
    private static readonly Dictionary<Assembly, string> Cache = [];

    /// <summary>Gets or sets an id that replaces the real one in the current flow (tests only).</summary>
    internal static string? Override
    {
        get => Forced.Value;
        set => Forced.Value = value;
    }

    /// <summary>Gets every Ample assembly the engine reaches through its references (walked once): the code that can make a Pulse segment.</summary>
    internal static IReadOnlyList<Assembly> SegmentAssemblies { get; } = Closure(typeof(EngineBuild).Assembly);

    private static readonly Lazy<string> SegmentsId = new(() =>
    {
        string text = string.Join(",", SegmentAssemblies.Select(a => a.ManifestModule.ModuleVersionId.ToString("N")));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
    });

    /// <summary>Gets the id of the code that makes Pulse segments: a short hash of the module version ids of every Ample assembly the engine reaches, so a change in any of them
    /// (the twins, Ample.Math's DeterministicMath and EngineMath, the storage that decodes) gives other keys.</summary>
    /// <returns>The id.</returns>
    public static string ForSegments() => Forced.Value ?? SegmentsId.Value;

    private static List<Assembly> Closure(Assembly root)
    {
        Dictionary<string, Assembly> seen = new(StringComparer.Ordinal) { [root.GetName().Name!] = root };
        Queue<Assembly> todo = new([root]);
        while (todo.Count > 0)
        {
            foreach (AssemblyName name in todo.Dequeue().GetReferencedAssemblies())
            {
                if (name.Name is not { } n || !n.StartsWith("Ample.", StringComparison.Ordinal) || seen.ContainsKey(n)) continue;
                Assembly loaded = Assembly.Load(name);
                seen[n] = loaded;
                todo.Enqueue(loaded);
            }
        }

        return [.. seen.Values.OrderBy(a => a.GetName().Name, StringComparer.Ordinal)];
    }

    /// <summary>Gets the assemblies whose module version ids make the plan id of a renderer from <paramref name="own"/>.</summary>
    /// <param name="own">The renderer's assembly.</param>
    /// <returns>The engine, the audio library, the language, the deterministic maths (#2717: EngineMath and DeterministicMath left Ample.Audio and
    /// Ample.Speech, so a change in them changes no MVID of the audio library) and the renderer's own, each once.</returns>
    internal static IReadOnlyList<Assembly> PlanAssemblies(Assembly own) =>
        [.. new[] { typeof(EngineBuild).Assembly, typeof(IBlockRenderer).Assembly, typeof(Parser).Assembly, typeof(Ample.Speech.DeterministicMath).Assembly, own }
            .Distinct()];

    /// <summary>Gets the id for a renderer: a short hash of the module version ids.</summary>
    /// <param name="renderer">The renderer of the block.</param>
    /// <returns>The id.</returns>
    public static string For(IBlockRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (Forced.Value is { } forced) return forced;
        return Of(renderer.GetType().Assembly);
    }

    private static string Of(Assembly own)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(own, out string? id)) return id;
            string text = string.Join(",", PlanAssemblies(own).Select(a => a.ManifestModule.ModuleVersionId.ToString("N")));
            id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
            Cache[own] = id;
            return id;
        }
    }
}
