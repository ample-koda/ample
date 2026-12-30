using System.Runtime.ExceptionServices;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Engine.Segments;

/// <summary>The plugin blocks that play live in quick and dynamic: which can, and the start of their plugins.</summary>
public sealed partial class PulseSession
{
    private (ContinuousRuns Owner, PluginPlay.Start[] Started) lent = (null!, []);

    /// <summary>
    /// Starts a second program for the plugins that play, once the song sounds, so the first edit is heard as soon as the later ones. One after the other, the instruments first:
    /// an effect with other values starts again anyhow.
    /// </summary>
    /// <param name="most">The most programs that wait for an edit; 0 starts none.</param>
    /// <param name="log">Told what did not start; any thread.</param>
    /// <returns>Ends when all have started; the caller need not wait.</returns>
    public async Task StartSparesAsync(int most, Action<string>? log = null)
    {
        if (most <= 0 || lent.Started.Length == 0) return;
        CancellationToken closed;
        try
        {
            closed = closing.Token;
            await Input.FirstPrimed.WaitAsync(closed).ConfigureAwait(false);   // not while the start needs the processor
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            return;   // stopped before it played
        }

        foreach (PluginPlay.Start plugin in lent.Started.OrderBy(p => p.Block.Type == PluginSchema.EffectType))
        {
            if (closed.IsCancellationRequested) return;
            try
            {
                await lent.Owner.SpareAsync(plugin.Renderer, plugin.Request, most).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;   // Stop
            }
            catch (Exception e)
            {
                // whatever it is: the song plays on with the plugin it has, and nobody waits for this work, so it is said here and the next one gets its turn
                log?.Invoke($"Pulse: {plugin.Block.Name}: no second program of its plugin for edits: {e.Message}");
            }
        }
    }

    /// <summary>The plugin blocks that can play live in quick and dynamic, with what starts each plugin; the others play their take.</summary>
    /// <param name="spec">The language.</param>
    /// <param name="doc">The song.</param>
    /// <param name="heard">The blocks the master hears.</param>
    /// <param name="fromTake">The blocks that play their take already.</param>
    /// <param name="made">The blocks whose take is made: it is the exact sound, and it plays.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="racks">The running plugins of the song, or null when none may run.</param>
    /// <param name="takes">Told of a block that plays its take, and why.</param>
    /// <returns>What to start.</returns>
    private static PluginPlay.Start[] PluginsToStart(
        SpecData spec, AmpleDocument doc, HashSet<string> heard, Dictionary<string, string> fromTake, HashSet<string> made, int bars, string projectRoot, TrackerLiveRacks? racks,
        Action<string, string> takes)
    {
        BlockNode[] blocks = [.. doc.Blocks.Where(b => SegmentPlanner.IsPluginBlock(b.Type) && !b.Skipped && heard.Contains(b.Name) && !fromTake.ContainsKey(b.Name))];
        if (blocks.Length == 0) return [];
        List<PluginPlay.Start> can = [];
        SegmentPlanner planner = new(spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), bars, long.MaxValue / 4)
        {
            ProjectRoot = projectRoot,
            PluginNames = new HashSet<string>(blocks.Select(b => b.Name), StringComparer.Ordinal),
        };
        foreach (BlockNode block in blocks)
        {
            string? why = made.Contains(block.Name) ? "its take is made already" : racks is null ? "no plugin runs in this play" : WhyPluginTake(doc, block, heard, racks);
            try
            {
                // the renderer of Build: the same plugin, version, approval and pin; one that stands in for a take cannot play
                if (why is null && PluginInstrumentRenderer.Host?.RendererFor(block, projectRoot) is IContinuousRenderer renderer)
                {
                    RenderRequest request = planner.RunRequest(planner.Block(block.Name), null);
                    string key = renderer.RunKey(request);
                    why = racks!.Blocks.WhyTake(block.Name, key);
                    if (why is null) can.Add(new PluginPlay.Start(block, key, renderer, request));
                }
                else
                {
                    why ??= "its plugin does not run here";
                }
            }
            catch (Exception e) when (e is AmpleException or NotSupportedException or InvalidOperationException)
            {
                why = e.Message;
            }

            if (why is not null) takes(block.Name, why);
        }

        return [.. can];
    }

    /// <summary>Starts the plugins, all at the same time; a block whose plugin does not start plays its take.</summary>
    /// <param name="can">What to start.</param>
    /// <param name="racks">The running plugins of the song.</param>
    /// <param name="plays">Gets the blocks that play live.</param>
    /// <param name="takes">Told of a block that plays its take, and why.</param>
    /// <param name="log">Told what plays live.</param>
    /// <param name="token">Stops the start.</param>
    private static async Task StartPluginsAsync(
        PluginPlay.Start[] can, TrackerLiveRacks? racks, Dictionary<string, PluginPlay> plays, Action<string, string> takes, Action<string>? log, CancellationToken token)
    {
        if (racks is null) return;
        Task<IContinuousRun>[] starting = [.. can.Select(p => Task.Run(() => racks.Blocks.BorrowAsync(p.Renderer, p.Request, token), CancellationToken.None))];
        // every start is looked at, also when one of them ends the opening: a plugin that runs is always given to somebody, and the open lets go of what it was given
        ExceptionDispatchInfo? ended = null;
        for (int i = 0; i < can.Length; i++)
        {
            (string name, string key) = (can[i].Block.Name, can[i].Key);
            try
            {
                plays[name] = new PluginPlay(name, key, await starting[i].ConfigureAwait(false), racks.Blocks) { Trouble = log };
                log?.Invoke($"Pulse: {name} plays live with its plugin");
            }
            catch (Exception e) when (e is AmpleException or IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                racks.Blocks.Stopped(name, key, e.Message);
                takes(name, e.Message);
            }
            catch (Exception e)
            {
                ended ??= ExceptionDispatchInfo.Capture(e);   // a stop, or a fault nobody thought of: the others are looked at first
            }
        }

        ended?.Throw();
    }

    // what the song says that a plugin cannot do while it plays, or null
    private static string? WhyPluginTake(AmpleDocument doc, BlockNode block, HashSet<string> heard, TrackerLiveRacks racks)
    {
        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;
        if (racks.Allows?.Invoke(block.Name) == false) return "approximations are off for it";
        if (Text("enabled") == "off") return "it is switched off";
        if (block.ControlRefs.Count > 0) return "it is moved by a control";
        if (ChannelMode.Of(block, doc) != ChannelMode.Auto) return "its channels are changed after the plugin";
        if (SegmentPlanner.OutputsRead(doc, block).FirstOrDefault(o => o is not ("audio" or "mix" or "out")) is { } other) return $"its output {other} is read";
        if (block.Type == PluginSchema.EffectType && block.Froms.Count(f => !f.Disabled && f.Input == "in") != 1) return "it has no sound input, or more than one";
        return doc.Blocks.FirstOrDefault(b => ReadsAll.Contains(b.Type) && !b.Skipped && heard.Contains(b.Name) && HeardFrom(doc, b.Name).Contains(block.Name)) is { } reader
            ? $"{reader.Name} ({reader.Type}) needs all of its sound first" : null;
    }
}
