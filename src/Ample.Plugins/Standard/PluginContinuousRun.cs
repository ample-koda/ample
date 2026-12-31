using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;

namespace Ample.Plugins.Standard;

/// <summary>
/// The plugin of one block that plays on, a piece at a time (Pulse quick). It is told what a render tells it (<see cref="PluginRecipe"/>, <see cref="PluginRender.EventsAt"/>), in
/// pieces of the same length at the same places, and every piece waits for the answer, as a render does and as the plugins of a tracker do. What is turned in the window of the
/// plugin goes in with the next piece (<see cref="PluginTurns"/>).
/// </summary>
/// <param name="plugin">The plugin.</param>
/// <param name="blocks">The running plugin.</param>
/// <param name="hang">How long a piece may take before the plugin counts as stopped.</param>
internal sealed class PluginContinuousRun(InstalledPlugin plugin, IPluginEffectBlocks blocks, TimeSpan hang) : IContinuousRun
{
    /// <summary>How long a piece may take: longer than live, because the plugin works as it does for a render.</summary>
    internal static readonly TimeSpan Hang = TimeSpan.FromSeconds(5);

    private readonly HashSet<int> moved = [];   // the controllers the plugin was given
    private readonly HashSet<string> told = new(StringComparer.Ordinal);   // the parameters the plugin was given, at its start or later
    private readonly Dictionary<string, double> waiting = new(StringComparer.Ordinal);   // parameters for the next piece
    private PluginTurns? turns;
    private string? kind;   // what it was started with, without its values and its state
    private byte[]? state;   // the state it was started with
    private bool turned;   // it has other values than the ones of its key
    private JsonArray first = [];
    private PluginRecipe? recipe;
    private double gain = 1;
    private long at;
    private int note, controller;
    private bool used;   // it sounded since it was cleared last
    private bool played;   // it made a block at some time, heard or not

    /// <inheritdoc/>
    public int BlockFrames => PluginRender.Block;

    /// <inheritdoc/>
    public int LatencyFrames => blocks.Latency;

    /// <summary>What decides how a plugin starts: its files, its values, its state, the seed, the tempo, the rate and all else that is only said at the start.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="request">The block.</param>
    /// <returns>The key.</returns>
    public static string KeyOf(InstalledPlugin plugin, RenderRequest request)
    {
        PluginSetup setup = PluginRecipe.Of(plugin, request, 0).Setup;
        string values = JsonSerializer.Serialize(setup.Values.OrderBy(v => v.Key, StringComparer.Ordinal));
        string state = setup.State is { } bytes ? Convert.ToHexString(SHA256.HashData(bytes)) : "none";
        return $"{KindOf(plugin, setup)} {state} {values}";
    }

    // the whole set-up as a record writes itself: a word that is added to it later counts without a change here
    private static string KindOf(InstalledPlugin plugin, PluginSetup setup) =>
        $"{PluginRender.Toolprint(plugin)} {setup with { State = null, Values = new Dictionary<string, double>() }}";

    /// <summary>Starts the plugin of a block as a render does.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="request">The block.</param>
    /// <param name="cancellationToken">Stops the start.</param>
    /// <returns>The run.</returns>
    public static Task<IContinuousRun> StartAsync(InstalledPlugin plugin, RenderRequest request, CancellationToken cancellationToken) =>
        StartAsync(
            plugin,
            request,
            async setup => new ProcessBlocks(await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false)));

    /// <summary>As the one above, with what starts the program.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="request">The block.</param>
    /// <param name="start">Starts it.</param>
    /// <returns>The run.</returns>
    internal static async Task<IContinuousRun> StartAsync(InstalledPlugin plugin, RenderRequest request, Func<PluginSetup, Task<IPluginEffectBlocks>> start)
    {
        PluginSetup setup = PluginRecipe.Of(plugin, request, 0).Setup;
        PluginTurns turns = PluginTurns.Start(request.ProjectRoot, request.Block.Name);   // before the start: what is turned while it starts is newer than the song
        try
        {
            PluginContinuousRun run = new(plugin, await start(setup).ConfigureAwait(false), Hang)
            {
                turns = turns,
                kind = KindOf(plugin, setup),
                state = setup.State,
            };
            run.told.UnionWith(setup.Values.Keys);
            return run;
        }
        catch
        {
            turns.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public bool Retune(RenderRequest request, bool same)
    {
        ArgumentNullException.ThrowIfNull(request);
        // both are older than the text of the song that is asked for now, so both go
        turned |= turns?.Take().Count > 0;
        turned |= waiting.Count > 0;
        waiting.Clear();
        if (same && !turned) return true;
        PluginSetup setup = PluginRecipe.Of(plugin, request, 0).Setup;
        if (!Retunes(plugin) || kind != KindOf(plugin, setup)) return false;
        // another state only goes in at a start: a running plugin can load it after the values that go over it, for example while a menu of it is open
        if (!(state ?? []).AsSpan().SequenceEqual(setup.State ?? [])) return false;
        bool asks = SaysItsDelay(plugin);
        if (asks && !played)
        {
            // it still stands at its start: it gets the values it would have been started with, and its first block is that of a fresh one
            if (!Settled(setup.Values)) return false;
            told.Clear();
            told.UnionWith(setup.Values.Keys);
            turned = false;
            return true;
        }

        if (state is null)
        {
            foreach (PluginParam p in plugin.Params.Where(p => told.Contains(p.WireKey))) waiting[p.WireKey] = p.Default;   // the song says it no more
        }
        else if (!told.IsSubsetOf(setup.Values.Keys))
        {
            return false;   // only the state knows the value of a parameter that the song says no more
        }

        foreach ((string key, double value) in setup.Values) waiting[key] = value;
        told.UnionWith(setup.Values.Keys);
        if (asks)
        {
            if (!Settled(waiting)) return false;
            waiting.Clear();
        }

        turned = false;
        used = !asks && played;   // what rings of before is forgotten at the next place; one that was asked is clear already, and one that never played has nothing
        return true;
    }

    /// <summary>Whether a running plugin can get other values: an instrument, or an effect of another maker, whose glue can say whether its delay stays the same.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <returns>False when it starts again for them.</returns>
    internal static bool Retunes(InstalledPlugin plugin) => plugin.Kind == "instrument" || SaysItsDelay(plugin);

    private static bool SaysItsDelay(InstalledPlugin plugin) => plugin.Foreign is not null && !plugin.OldHost;

    // the delay of a plugin can change with its values, and it is only read at the start: with another one it starts again, and so does one that gives no answer. What rings is
    // forgotten before the values go in: a plugin can lose a value when it is cleared after it
    private bool Settled(IReadOnlyDictionary<string, double> values)
    {
        int late = blocks.Latency;
        try
        {
            if (used) Wait(token => Nothing(blocks.ResetAsync(token)));
            if (Wait(token => blocks.SettleAsync(values, !played, token)) != late) return false;
        }
        catch (AmpleException)
        {
            return false;
        }

        return true;
    }

    /// <inheritdoc/>
    public void Begin(RenderRequest request, int length, long frame)
    {
        ArgumentNullException.ThrowIfNull(request);
        PluginRecipe next = PluginRecipe.Of(plugin, request, length);
        // a request of the player starts at bar 1 and says beside it where the block lies in the song
        recipe = next with { Timeline = next.Timeline with { FirstFrame = Math.Max(next.Timeline.FirstFrame, request.SongOrigin) } };
        gain = PluginRender.Gain(request);
        at = frame;
        first = [];
        if (used) Wait(token => Nothing(blocks.ResetAsync(token)));   // a plugin that just started has nothing to forget: it goes on as in a render
        controller = recipe.Controllers.TakeWhile(c => c.At < frame).Count();
        Dictionary<int, int> values = moved.Where(n => n < PluginExpression.PolyBase).ToDictionary(n => n, TrackerPluginSlots.ControllerAtRest);
        foreach ((_, int number, int value) in recipe.Controllers.Take(controller).Where(c => c.Number < PluginExpression.PolyBase)) values[number] = value;
        foreach ((int number, int value) in values.OrderBy(v => v.Key)) first.Add(PluginExpression.Event(0, number, value));
        moved.Clear();
        moved.UnionWith(values.Keys);
        note = recipe.Events.TakeWhile(e => e.At < frame).Count();
        Dictionary<int, int> held = [];
        foreach ((_, bool on, int pitch, int velocity) in recipe.Events.Take(note))
        {
            if (on) held[pitch] = velocity;
            else held.Remove(pitch);
        }

        foreach ((int pitch, int velocity) in held.OrderBy(h => h.Key)) first.Add(PluginRender.NoteEvent(0, true, pitch, velocity));
    }

    /// <inheritdoc/>
    public float[] Play(float[]? input, float[]? key)
    {
        PluginRecipe plays = recipe ?? throw new InvalidOperationException("Begin comes first");
        used = played = true;
        foreach ((string id, double value) in turns?.Take() ?? [])
        {
            waiting[id] = value;
            told.Add(id);
            turned = true;
        }

        int place = 0;
        foreach ((string id, double value) in waiting) first.Insert(place++, new JsonObject { ["at"] = 0, ["type"] = "param", ["id"] = id, ["value"] = value });
        waiting.Clear();
        int before = controller;
        JsonArray events = PluginRender.EventsAt(plays, at, BlockFrames, ref note, ref controller, first);
        first = [];
        moved.UnionWith(plays.Controllers.Skip(before).Take(controller - before).Select(c => c.Number));
        float[] made = Wait(token => blocks.ProcessAsync(BlockFrames, events, input, key, token));
        at += BlockFrames;
        // a value that is not a number would stay in every echo after it: the plugin is broken, as live
        if (!Array.TrueForAll(made, float.IsFinite)) throw new AmpleException("AMP5270", $"{plugin.Name} stopped: it gave a value that is not a number");
        if (gain == 1) return made;
        float[] louder = new float[made.Length];
        for (int i = 0; i < made.Length; i++) louder[i] = (float)(made[i] * gain);
        return louder;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        turns?.Dispose();
        blocks.Dispose();
    }

    private static async Task<bool> Nothing(Task work)
    {
        await work.ConfigureAwait(false);
        return true;
    }

    private T Wait<T>(Func<CancellationToken, Task<T>> ask)
    {
        using CancellationTokenSource limit = new();
        try
        {
            return AskAsync().GetAwaiter().GetResult();
        }
        catch (OperationCanceledException late)
        {
            throw new AmpleException("AMP5270", FormattableString.Invariant($"{plugin.Name} gave no sound for {hang.TotalSeconds:0.#} seconds."), late);
        }
        catch (Exception gone) when (gone is IOException or ObjectDisposedException or InvalidOperationException)
        {
            throw new AmpleException("AMP5270", $"{plugin.Name} stopped: {gone.Message}", gone);
        }

        async Task<T> AskAsync()
        {
            Task<T> work = ask(limit.Token);
            // a thread pool that AMPLE keeps busy makes an answer late, and that is not the plugin's fault: the same patience as live
            if (!await PluginLiveSession.AnsweredAsync(work, hang).ConfigureAwait(false)) await limit.CancelAsync().ConfigureAwait(false);
            return await work.ConfigureAwait(false);
        }
    }
}
