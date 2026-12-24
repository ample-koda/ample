using Ample.Core.Abstractions;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>What a tracker asks of the program that has plugins.</summary>
/// <param name="ProjectRoot">The folder of the project (saved states are files in it).</param>
/// <param name="Module">The module.</param>
/// <param name="Needs">The slots that want a plugin of this machine.</param>
/// <param name="Lines">What the block says about its slots.</param>
/// <param name="SampleRate">The rate.</param>
/// <param name="Live">Whether it plays live; a build waits for a plugin, live play never does.</param>
public sealed record TrackerPluginRequest(
    string ProjectRoot, TrackerModule Module, IReadOnlyList<TrackerPluginNeed> Needs, IReadOnlyList<TrackerPluginLine> Lines, int SampleRate, bool Live)
{
    /// <summary>Gets whether a missing plugin is silent (<c>missing silent</c>): then no take that was made with the plugin stands in for this one.</summary>
    public bool Silent { get; init; }

    /// <summary>Gets the plan that is played, for the tempo and the place a plugin asks its host for; null when only the plugins are looked up.</summary>
    public TrackerPlan? Plan { get; init; }
}

/// <summary>The running plugins of one player.</summary>
/// <param name="Plugins">What the core plays them through.</param>
/// <param name="Release">Stops them.</param>
public sealed record TrackerPluginRack(ITrackerPlugins Plugins, Action Release) : IDisposable
{
    /// <summary>Gets what tells a sentence for every plugin that did not start or that stops while it plays, also for what was said before it is asked; null when nothing is told.</summary>
    public Action<Action<string>>? Watch { get; init; }

    /// <summary>Gets what says where the next block of every slot is: a player that begins in the middle, or another version of the music. Null when a rack keeps to its plan.</summary>
    public Action<TrackerModule, TrackerPlan, long>? Place { get; init; }

    /// <inheritdoc/>
    public void Dispose() => Release();
}

/// <summary>What is known about the plugins of a module without starting one.</summary>
/// <param name="Identity">Which plugins would play, with the hashes of their files and states: part of the key of a take.</param>
/// <param name="Missing">A sentence for every slot whose plugin is not here or may not run.</param>
public sealed record TrackerPluginFacts(string Identity, IReadOnlyList<string> Missing);

/// <summary>
/// The way from the tracker to the plugins of this machine. This library cannot see plugins; the programs that have them (the CLI, the server, the Studio, the playback host) set
/// <see cref="Look"/> and <see cref="Open"/> when they start. Without them a module with VST2 slots says that its plugins are missing.
/// </summary>
public static class TrackerPluginHost
{
    /// <summary>Gets or sets what looks the plugins up. It never starts one.</summary>
    public static Func<TrackerPluginRequest, TrackerPluginFacts>? Look { get; set; }

    /// <summary>Gets or sets what starts the plugins that are here and approved.</summary>
    public static Func<TrackerPluginRequest, CancellationToken, TrackerPluginRack>? Open { get; set; }

    /// <summary>The slots that want a plugin of this machine; the ones the core plays itself (DMO effects, the built-in ones) are not in it.</summary>
    /// <param name="loaded">The music.</param>
    /// <param name="settings">The settings of the block.</param>
    /// <returns>The slots.</returns>
    public static IReadOnlyList<TrackerPluginNeed> Needs(TrackerLoaded loaded, TrackerSettingsResult settings)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.PluginsOn || loaded.Module.Plugins.IsEmpty) return [];
        HashSet<int> off = [.. settings.Plugins.Where(p => !p.Enabled).Select(p => p.Slot)], mapped = [.. settings.Plugins.Where(p => p.Id.Length > 0).Select(p => p.Slot)];
        return [.. TrackerDependencies.Plugins(loaded.Module).Where(p => !off.Contains(p.Slot) && (mapped.Contains(p.Slot) || (p.Uses > 0 && p.Format is not ("dmo" or "builtin"))))];
    }

    /// <summary>What is known about the plugins of a block; null when it wants none.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="loaded">The music.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="live">Whether it is for live play.</param>
    /// <returns>The facts.</returns>
    public static TrackerPluginFacts? Facts(string projectRoot, TrackerLoaded loaded, TrackerSettingsResult settings, bool live)
    {
        IReadOnlyList<TrackerPluginNeed> needs = Needs(loaded, settings);
        if (needs.Count == 0) return null;
        TrackerPluginRequest request = new(projectRoot, loaded.Module, needs, settings.Plugins, settings.Options.SampleRate, live) { Silent = settings.SilentWhenMissing };
        return Look?.Invoke(request) ?? new TrackerPluginFacts(
            "none", [.. needs.Select(n => FormattableString.Invariant($"Slot {n.Slot} wants the plugin \"{n.Name}\" ({n.Library}); this program has no plugins."))]);
    }

    /// <summary>Starts the plugins of a block; null when it wants none, or when they are missing and may be silent.</summary>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="loaded">The music.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="live">Whether it is for live play.</param>
    /// <param name="plan">The plan that is played.</param>
    /// <param name="warnings">Takes a sentence per plugin that stays silent.</param>
    /// <param name="token">Ends the wait for the plugins.</param>
    /// <returns>The plugins; the caller disposes them.</returns>
    /// <exception cref="AmpleException">AMP5812: a plugin is missing and the block does not say <c>missing silent</c>.</exception>
    public static TrackerPluginRack? Start(
        string projectRoot, TrackerLoaded loaded, TrackerSettingsResult settings, bool live, TrackerPlan plan, ICollection<string> warnings, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(warnings);
        if (!settings.PluginsOn)
        {
            string[] off = [.. TrackerDependencies.Plugins(loaded.Module).Where(p => p.Uses > 0).Select(p => FormattableString.Invariant($"{p.Slot} \"{p.Name}\""))];
            if (off.Length > 0) warnings.Add($"The plugins of the module are off (plugins off): slot {string.Join(", ", off)}.");
        }

        if (Facts(projectRoot, loaded, settings, live) is not { } facts) return null;
        if (facts.Missing.Count > 0 && !settings.SilentWhenMissing)
        {
            throw new AmpleException("AMP5812", string.Join(' ', facts.Missing) + " Install or approve it, map the slot to another plugin (plugin N { id ... }), or write missing silent.");
        }

        foreach (string missing in facts.Missing) warnings.Add(missing + " It is silent.");
        IReadOnlyList<TrackerPluginNeed> needs = Needs(loaded, settings);
        TrackerPluginRequest request = new(projectRoot, loaded.Module, needs, settings.Plugins, settings.Options.SampleRate, live)
        {
            Silent = settings.SilentWhenMissing,
            Plan = plan,
        };
        return Open?.Invoke(request, token);
    }
}
