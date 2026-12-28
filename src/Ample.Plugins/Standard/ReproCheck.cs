using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>What the check found for one block at one identity.</summary>
/// <param name="Identity">The hash of what the render depended on (plugin file, settings, state, notes ...).</param>
/// <param name="Equal">True when the two renders gave the same bytes.</param>
/// <param name="Bytes">How many bytes were compared.</param>
/// <param name="Compared">One sentence of what was compared.</param>
public sealed record ReproResult(string Identity, bool Equal, long Bytes, string Compared)
{
    /// <summary>Gets how often the second render failed at this identity (0: the two were compared). <see cref="Compared"/> then has the reason.</summary>
    public int Failed { get; init; }
}

/// <summary>
/// The automatic reproducibility check of a plugin block: after the first render is kept, the block is rendered a second time in a fresh process and the bytes are compared.
/// It runs once per identity, off the caller's thread, and never holds up the take.
/// </summary>
public static class ReproCheck
{
    private static readonly ConcurrentDictionary<string, byte> Running = new(StringComparer.Ordinal);
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    /// <summary>How often a second render that fails is tried at one identity.</summary>
    internal const int Tries = 2;

    /// <summary>Raised with the project folder, the block and one line for the Build Log when a check ended.</summary>
    public static event Action<string, string, string>? Logged;

    /// <summary>Reads the stored result of a block.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <returns>The result, or null when the block was not checked.</returns>
    public static ReproResult? Read(string projectRoot, string block)
    {
        string? text = PluginRuleFiles.ReadCheck(projectRoot, block);
        if (text is null) return null;
        try
        {
            return JsonSerializer.Deserialize<ReproResult>(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Whether the block has to be checked: the rule asks for it and no result is stored for this identity, or the second render failed once.</summary>
    /// <param name="rule">The rule of the plugin.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <param name="identity">The identity of this render.</param>
    /// <returns>True when a second render is due.</returns>
    public static bool Needed(PluginRule rule, string projectRoot, string block, string identity)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.Check != "auto" || projectRoot.Length == 0) return false;
        return (Read(projectRoot, block) is not { } known || known.Identity != identity || known.Failed is > 0 and < Tries) && !Running.ContainsKey(projectRoot + "|" + block + "|" + identity);
    }

    /// <summary>The hash of the parts an identity is made of.</summary>
    /// <param name="parts">What the render depends on, each as bytes.</param>
    /// <returns>A hex string.</returns>
    public static string IdentityOf(IEnumerable<byte[]> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (byte[] part in parts)
        {
            hash.AppendData(BitConverter.GetBytes(part.Length));
            hash.AppendData(part);
        }

        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>Compares two renders output by output.</summary>
    /// <param name="first">The kept render: role and bytes.</param>
    /// <param name="second">The second render.</param>
    /// <returns>Whether they are equal, how many bytes were compared, and a sentence of what was found.</returns>
    public static (bool Equal, long Bytes, string Text) Compare(IReadOnlyList<(string Role, byte[] Data)> first, IReadOnlyList<(string Role, byte[] Data)> second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        long total = 0;
        foreach ((string role, byte[] a) in first)
        {
            total += a.Length;
            byte[]? b = second.FirstOrDefault(x => x.Role == role).Data;
            if (b is null) return (false, total, $"output {role} is missing in the second render");
            if (a.AsSpan().SequenceEqual(b)) continue;
            int at = a.AsSpan().CommonPrefixLength(b);
            return (false, total, $"output {role}: first difference at byte {at.ToString(CultureInfo.InvariantCulture)} of {a.Length.ToString(CultureInfo.InvariantCulture)}");
        }

        return (true, total, $"{first.Count.ToString(CultureInfo.InvariantCulture)} output(s), {total.ToString(CultureInfo.InvariantCulture)} bytes");
    }

    /// <summary>Renders the block a second time, compares it with the kept one, keeps the result and says it in the Build Log. A cancelled run keeps nothing; a render that
    /// fails is kept with its reason, so a plugin that never renders twice is not started again at every build.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <param name="plugin">The plugin name for the line.</param>
    /// <param name="identity">The identity of the first render.</param>
    /// <param name="first">The kept render: role and bytes.</param>
    /// <param name="again">Makes the second render in a fresh process.</param>
    /// <param name="cancellationToken">The build's token.</param>
    /// <returns>The result, or null when the run was cancelled.</returns>
    public static async Task<ReproResult?> RunAsync(
        string projectRoot, string block, string plugin, string identity, IReadOnlyList<(string Role, byte[] Data)> first,
        Func<CancellationToken, Task<IReadOnlyList<(string Role, byte[] Data)>>> again, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(again);
        string key = projectRoot + "|" + block + "|" + identity;
        if (!Running.TryAdd(key, 0)) return null;
        try
        {
            await OneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                IReadOnlyList<(string Role, byte[] Data)> second;
                try
                {
                    second = await again(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is AmpleException or IOException or InvalidOperationException && !cancellationToken.IsCancellationRequested)
                {
                    int failed = (Read(projectRoot, block) is { } before && before.Identity == identity ? before.Failed : 0) + 1;
                    ReproResult none = new(identity, false, 0, ex.Message) { Failed = failed };
                    PluginRuleFiles.WriteCheck(projectRoot, block, JsonSerializer.Serialize(none));
                    string next = failed < Tries ? "It is tried again at the next build." : "It is tried again when the block changes.";
                    Logged?.Invoke(projectRoot, block, $"{block} ({plugin}): not checked, the second render failed: {ex.Message.TrimEnd('.')}. {next}");
                    return none;
                }

                (bool equal, long bytes, string text) = Compare(first, second);
                ReproResult result = new(identity, equal, bytes, text);
                PluginRuleFiles.WriteCheck(projectRoot, block, JsonSerializer.Serialize(result));
                Logged?.Invoke(projectRoot, block, $"{block} ({plugin}): checked with a second render in a fresh process, {text}: " + (equal ? "equal." : "different. " + PluginRules.NotReproducible));
                return result;
            }
            finally
            {
                OneAtATime.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or AmpleException or IOException or InvalidOperationException)
        {
            return null;
        }
        finally
        {
            Running.TryRemove(key, out _);
        }
    }
}
