using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Plugins.Standard;

/// <summary>The renderer of a block with one installed plugin (an instrument): one process per render, the notes as sample accurate events.</summary>
public sealed class StandardRenderer(InstalledPlugin plugin) : IBlockRenderer
{
    /// <inheritdoc/>
    public string BlockType => "plugin-instrument";

    /// <inheritdoc/>
    public string Id => "plugin." + plugin.Id;

    /// <inheritdoc/>
    public string Version => plugin.Version;

    /// <inheritdoc/>
    public string Determinism => "machine-exact";

    /// <inheritdoc/>
    public string ToolprintJson => PluginRender.Toolprint(plugin);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        int length = checked(request.BarCount * request.SamplesPerBar);
        (float[] audio, int latency, List<string> warnings, List<float[]> aux) = await PluginRender.RunAsync(plugin, request, length, null, null, cancellationToken).ConfigureAwait(false);
        PluginRender.Remember(plugin, this, request);
        return PluginRender.Outputs(audio, aux, latency, length, request, warnings);
    }
}

/// <summary>The renderer of a <c>plugin-effect</c> block: the audio of its input (and its key) goes through the plugin.</summary>
public sealed class StandardEffectRenderer(InstalledPlugin plugin) : IBlockRenderer
{
    /// <inheritdoc/>
    public string BlockType => "plugin-effect";

    /// <inheritdoc/>
    public string Id => "plugin." + plugin.Id;

    /// <inheritdoc/>
    public string Version => plugin.Version;

    /// <inheritdoc/>
    public string Determinism => "machine-exact";

    /// <inheritdoc/>
    public string ToolprintJson => PluginRender.Toolprint(plugin);

    /// <inheritdoc/>
    public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        int length = checked(request.BarCount * request.SamplesPerBar);
        float[] input = Read(request, "in", "audio", length) ?? new float[length * 2];
        float[]? key = Read(request, "key", "key", length);
        (float[] audio, int latency, List<string> warnings, List<float[]> aux) = await PluginRender.RunAsync(plugin, request, length, input, key, cancellationToken).ConfigureAwait(false);
        PluginRender.Remember(plugin, this, request);
        return PluginRender.Outputs(audio, aux, latency, length, request, warnings);
    }

    // the audio of an input as interleaved stereo, as long as the block, or null when nothing is connected
    private static float[]? Read(RenderRequest request, string internalName, string name, int length)
    {
        if (!request.Inputs.TryGetValue(internalName, out byte[]? wav) && !request.Inputs.TryGetValue(name, out wav)) return null;
        (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
        float[] stereo = new float[length * 2];
        // a mono take has no right channel: the left one is used for both
        float[] second = right.Length >= left.Length ? right : left;
        for (int i = 0; i < Math.Min(length, left.Length); i++)
        {
            stereo[i * 2] = left[i];
            stereo[(i * 2) + 1] = second[i];
        }

        return stereo;
    }
}

/// <summary>What the instrument and the effect renderer have in common.</summary>
internal static class PluginRender
{
    private const int Block = 2048;

    /// <summary>The identity of the instrument the take was made with: the Standard, the plugin, its files, and for a foreign file the file and the glue.</summary>
    public static string Toolprint(InstalledPlugin plugin)
    {
        string files = StandardPlugins.Hash(plugin.Folder);
        return plugin.Foreign is { } f
            ? JsonSerializer.Serialize(new
            {
                standard = StandardPlugins.Standard,
                plugin = plugin.Id,
                version = plugin.Version,
                glue = files,
                format = f.Format,
                file = f.FileHash,
                uid = f.UniqueId,
                bits = f.Bits,
                host = f.Format == "vst3" && !plugin.OldHost ? Vst3HostRevision : ForeignHostRevision,
            })
            : JsonSerializer.Serialize(new { standard = StandardPlugins.Standard, plugin = plugin.Id, version = plugin.Version, files, host = NativeHostRevision });
    }

    /// <summary>
    /// The revision of what the host gives a plugin that is a VST or CLAP file. "3": since the transport event and the clip's controllers and note pressure
    /// are sent, a plugin that syncs to the host or reads a controller plays another sound than an older take of it, so the older takes are made again.
    /// "2" was the first glue; "1" is not used for a foreign file.
    /// </summary>
    internal const string ForeignHostRevision = "3";

    /// <summary>The revision for a VST3 plugin with the right host (from ample 4); with the old host it keeps <see cref="ForeignHostRevision"/>.</summary>
    internal const string Vst3HostRevision = "4";

    /// <summary>The revision for a plugin of the Standard itself: unchanged, it ignores an event kind it does not know and the files of its own folder are in the print.</summary>
    internal const string NativeHostRevision = "1";

    /// <summary>Keeps what a take was made with, so a computer without the plugin (or with another build of it) can still play the take.</summary>
    public static void Remember(InstalledPlugin plugin, IBlockRenderer renderer, RenderRequest request) =>
        PluginToolprints.Write(request.ProjectRoot, plugin.PrintName, new StoredToolprint(
            plugin.Id, renderer.Id, renderer.Version, renderer.Determinism, renderer.ToolprintJson, plugin.Name, plugin.Foreign?.VersionText is { Length: > 0 } t ? t : plugin.Version));

    /// <summary>Renders the block through the plugin; the audio is the block's length plus the latency of the plugin plus the tail asked for.</summary>
    public static async Task<(float[] Audio, int Latency, List<string> Warnings, List<float[]> Aux)> RunAsync(
        InstalledPlugin plugin, RenderRequest request, int length, float[]? input, float[]? key, CancellationToken cancellationToken)
    {
        List<string> warnings = [.. plugin.Warnings];
        HashSet<string> written = [];
        Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(request.Block, name), warnings, written);
        byte[]? state = PluginState.Read(request.ProjectRoot, request.Block);
        // with a state the plugin starts from it: only what the song writes is sent over it; without one, only what differs from the default
        Dictionary<string, double> sent = PluginValues.Sent(plugin, values, written, state is not null);

        double tailSeconds = double.TryParse(StandardHost.Value(request.Block, "tail"), NumberStyles.Float, CultureInfo.InvariantCulture, out double t) && double.IsFinite(t)
            ? Math.Clamp(t, 0, 60) : 0;
        List<(int At, bool On, int Note, int Velocity)> events = NoteEvents.Of(request, length);
        PluginTimeline timeline = PluginTimeline.Of(request);
        // the tempo the plugin starts with; the transport events say every later one
        double tempo = request.Span is null ? 60.0 * request.SampleRate * request.BeatsPerBar / request.SamplesPerBar : timeline.Tempo;
        List<(int At, int Number, int Value)> controllers = PluginExpression.Of(request, length);
        int nextController = 0;
        PluginSetup setup = new(request.SampleRate, Block, tempo, request.Seed & long.MaxValue, sent, state);
        using PluginProcess running = await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), cancellationToken).ConfigureAwait(false);
        int latency = running.Latency;
        int tail = (int)(tailSeconds * request.SampleRate);
        int total = length + latency + tail;
        float[] audio = new float[total * 2];
        List<float[]> aux = [];
        int next = 0;
        for (int at = 0; at < total; at += Block)
        {
            int count = Math.Min(Block, total - at);
            JsonArray list = [timeline.At(at)];
            for (; nextController < controllers.Count && controllers[nextController].At < at + count; nextController++)
            {
                (int when, int number, int value) = controllers[nextController];
                list.Add(PluginExpression.Event(Math.Max(0, when - at), number, value));
            }

            for (; next < events.Count && events[next].At < at + count; next++)
            {
                (int when, bool on, int note, int velocity) = events[next];
                JsonObject e = new() { ["at"] = Math.Max(0, when - at), ["type"] = on ? "on" : "off", ["note"] = note };
                if (on) e["velocity"] = velocity;
                list.Add(e);
            }

            float[]? blockInput = input is null ? null : Slice(input, at, count);
            float[]? blockKey = key is null ? null : Slice(key, at, count);
            float[] block = await running.ProcessAsync(count, list, blockInput, blockKey, cancellationToken).ConfigureAwait(false);
            block.CopyTo(audio, at * 2);
            for (int bus = 0; bus < running.LastAux.Count; bus++)
            {
                if (aux.Count <= bus) aux.Add(new float[total * 2]);
                running.LastAux[bus].AsSpan(0, count * 2).CopyTo(aux[bus].AsSpan(at * 2));
            }
            request.Report?.Invoke(new ProgressReport((at + count) / (double)total, plugin.Name, null));
        }

        int endOfBlock = (length + latency) * 2;
        double after = 0;
        for (int i = endOfBlock; i < audio.Length; i++) after = Math.Max(after, Math.Abs(audio[i]));
        if (after > 0.001 && tail > 0) warnings.Add($"{plugin.Name}: sound goes on after the end of the block ({20 * Math.Log10(after):0} dB); it is not part of the take.");
        else if (tail == 0 && plugin.Kind == "instrument" && running.Tail > 0)
        {
            warnings.Add($"{plugin.Name} reports a tail of {running.Tail * 1000 / request.SampleRate} ms; the line tail sets how long it is rendered.");
        }
        return (audio, latency, warnings, aux);
    }

    /// <summary>The outputs of a render: the main audio, the extra output buses (out2 and on) and the warnings.</summary>
    public static IReadOnlyList<RenderOutput> Outputs(float[] audio, List<float[]> aux, int latency, int length, RenderRequest request, List<string> warnings)
    {
        List<RenderOutput> outputs = [new RenderOutput("audio", Encode(audio, latency, length, request))];
        for (int bus = 0; bus < aux.Count; bus++) outputs.Add(new RenderOutput("out" + (bus + 2), Encode(aux[bus], latency, length, request)));
        outputs.Add(new RenderOutput("warnings", Encoding.UTF8.GetBytes(string.Join('\n', warnings))));
        return outputs;
    }

    /// <summary>Encodes the audio of a block (latency cut from the start, the line <c>gain</c> in dB applied) as a WAV.</summary>
    public static byte[] Encode(float[] audio, int latency, int length, RenderRequest request)
    {
        double db = double.TryParse(
            StandardHost.Value(request.Block, "gain").Replace("dB", string.Empty, StringComparison.OrdinalIgnoreCase).Trim(),
            NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed) ? Math.Clamp(parsed, -60, 24) : 0;
        double gain = Math.Pow(10, db / 20);
        if (FloatTake.Makes(request.Block.Type, false, request.FloatMode))
        {
            // ample 3: the plugin's floats times the gain at unit scale, no x32767, no round, no clamp
            float[] fl = new float[length], fr = new float[length];
            bool floatStereo = false;
            for (int i = 0; i < length; i++)
            {
                fl[i] = (float)(audio[(i + latency) * 2] * gain);
                fr[i] = (float)(audio[((i + latency) * 2) + 1] * gain);
                floatStereo |= fl[i] != fr[i];
            }

            return FloatTake.Encode(fl, floatStereo ? fr : null, request.SampleRate);
        }

        short[] left = new short[length], right = new short[length];
        bool stereo = false;
        for (int i = 0; i < length; i++)
        {
            left[i] = (short)Math.Clamp(Math.Round(audio[(i + latency) * 2] * gain * 32767), -32768, 32767);
            right[i] = (short)Math.Clamp(Math.Round(audio[((i + latency) * 2) + 1] * gain * 32767), -32768, 32767);
            stereo |= left[i] != right[i];
        }

        return stereo
            ? StereoWav.Encode(new StereoBuffer(left, right), request.SampleRate)
            : Wav.Encode(left, request.SampleRate);
    }

    internal static float[] Slice(float[] source, int at, int count)
    {
        float[] part = new float[count * 2];
        int available = Math.Max(0, Math.Min(count, (source.Length / 2) - at));
        // after the end of the input (latency and tail) the effect gets silence: a start past the end of the array would throw
        if (available > 0) Array.Copy(source, at * 2, part, 0, available * 2);
        return part;
    }
}
