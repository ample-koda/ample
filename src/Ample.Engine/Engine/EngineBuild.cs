using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The build of the engine code that makes a take: the module version ids of the engine, the audio library, the language and the renderer's
/// own assembly. It is part of every block plan, so a rebuilt engine whose code changed renders again instead of playing takes of the old code.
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

    /// <summary>Gets the id for a renderer: a short hash of the module version ids.</summary>
    /// <param name="renderer">The renderer of the block.</param>
    /// <returns>The id.</returns>
    public static string For(IBlockRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (Forced.Value is { } forced) return forced;
        Assembly own = renderer.GetType().Assembly;
        lock (Cache)
        {
            if (Cache.TryGetValue(own, out string? id)) return id;
            Assembly[] parts = [typeof(EngineBuild).Assembly, typeof(IBlockRenderer).Assembly, typeof(Parser).Assembly, own];
            string text = string.Join(",", parts.Distinct().Select(a => a.ManifestModule.ModuleVersionId.ToString("N")));
            id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..20];
            Cache[own] = id;
            return id;
        }
    }
}
