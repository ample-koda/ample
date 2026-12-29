using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The effect routes (#2544, step 12): an impulse response, the General MIDI SoundFont and the effect preview. Routes.Declare keeps their
/// registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class EffectsApi
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> EffectPreviewCache = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentQueue<string> EffectPreviewCacheOrder = new();
    private static readonly SemaphoreSlim EffectPreviewGate = new(2, 2);
    private static long EffectPreviewCacheBytes;

    // where a preview starts in a song with later tempos or meters: the clock from a bar line before it, and the frames from that line; null when the song has one of each
    private static (SongClock Clock, int Lead)? PlaceOf(AmpleDocument document, string source, int rate, int firstSample)
    {
        SongClock song = SongClock.Of(document.Project, rate);
        if (song.IsConstant || document.Blocks.FirstOrDefault(b => !b.Skipped && b.Name == source) is not { } heard) return null;
        SongClock own = song.From(BuildEngine.FirstBarOf(document, heard));
        // back to a bar line a whole number of whole notes in, so a cycle that runs from the first bar begins there too (a bar of 7/8 ends halfway a quarter note)
        int bar = own.BarAt(firstSample);
        while (bar > 1 && Math.Abs(Math.IEEERemainder(own.QuartersAt(own.BarStart(bar)), 4)) > 1e-3) bar--;
        return (own.From(bar), (int)(firstSample - own.BarStart(bar)));
    }

    // the request of a preview over a tempo map: the bars it touches as the build renders them, and only those (the range itself is cut out of the result)
    private static RenderRequest OnClock(RenderRequest request, SongClock clock, int frames)
    {
        int bars = clock.BarAt(Math.Max(0, frames - 1));
        HashSet<int> active = [.. Enumerable.Range(1, bars)];
        return RenderClock.Prepare(request with
        {
            Block = UnitValues.Normalize(request.Block, request.Template.Sections),
            SamplesPerBar = 0,
            BeatsPerBar = 0,
            ExactSamplesPerBar = 0,
            BarCount = bars,
            ActiveBars = active,
            Span = new SongSpan(clock, bars, active, request.Inputs),
        });
    }

    /// <summary>An impulse response for an effect. (POST /api/effects/impulse)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Impulse(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        AmpleDocument document = s.Parse(await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false));
        BlockNode block = document.Blocks.FirstOrDefault(candidate => candidate.Name == Str(body, "block") && candidate.Type == "convolution")
            ?? throw new AmpleException("AMP5530", "The convolution block is not in the selected song.");
        if (!body.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            throw new AmpleException("AMP5530", "Convolution preview parameters must be an object.");
        }
        foreach (JsonProperty parameter in parameters.EnumerateObject())
        {
            if (parameter.Name is not ("file" or "ir")) continue;
            string value = parameter.Value.ValueKind == JsonValueKind.String ? parameter.Value.GetString()! : parameter.Value.ToString();
            block.Parameters.RemoveAll(existing => existing.Name == parameter.Name);
            block.Parameters.Add(new Parameter(parameter.Name, value, block.Line));
        }

        string file = BlockFiles.ConvolutionImpulse(s.Root, s.AmpleRoot, block) ?? throw new AmpleException("AMP5350", "The selected impulse response is unavailable.");
        if (new FileInfo(file).Length > 32L * 1024 * 1024) throw new AmpleException("AMP5530", "The impulse response exceeds the local preview limit (32 MB).");
        return Results.File(file, "audio/wav");
    }

    /// <summary>The General MIDI SoundFont. (GET /api/soundfont/general-midi)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult GeneralMidiSoundFont(ProjectSession s, HttpContext c)
    {
        string file = Ample.Audio.Instruments.SoundFontAsset.Resolve(s.Root, s.AmpleRoot, Ample.Audio.Instruments.SoundFontAsset.GeneralMidi);
        if (!File.Exists(file)) throw new AmpleException("AMP5311", "The General MIDI SoundFont pack is not installed.");
        return Results.File(file, "application/octet-stream", enableRangeProcessing: true);
    }

    /// <summary>A preview of an effect chain. (POST /api/effects/preview)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Preview(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        string songPath = Str(body, "path");
        string blockName = Str(body, "block");
        string takeId = Str(body, "takeId");
        int fromMs = body.TryGetProperty("fromMs", out JsonElement from) && from.TryGetInt32(out int fromValue) ? fromValue : 0;
        int toMs = body.TryGetProperty("toMs", out JsonElement to) && to.TryGetInt32(out int toValue) ? toValue : 30_000;
        if (fromMs < 0 || toMs <= fromMs || toMs - fromMs > 30_000) throw new AmpleException("AMP5530", "Effect previews must be a valid range of at most 30 seconds.");
        // the panel sends the values as the song writes them, so they go on the written block first; then the block is read as the build reads it:
        // an ample 1 or unversioned song gets the steps of its version (the same sound as its take)
        AmpleDocument song = s.Parse(await s.DocAsync(songPath, c.RequestAborted).ConfigureAwait(false));
        BlockNode written = song.Blocks.FirstOrDefault(candidate => candidate.Name == blockName) ?? throw new AmpleException("AMP5530", "The effect block is not in the selected song.");
        if (!body.TryGetProperty("params", out JsonElement parameters) || parameters.ValueKind != JsonValueKind.Object)
        {
            throw new AmpleException("AMP5530", "Effect preview parameters must be an object.");
        }
        foreach (JsonProperty parameter in parameters.EnumerateObject())
        {
            if (!s.Spec.Templates[written.Type].Parameters.ContainsKey(parameter.Name)) throw new AmpleException("AMP5530", "An effect preview parameter is not supported by this block.");
            string value = parameter.Value.ValueKind == JsonValueKind.String ? parameter.Value.GetString()! : parameter.Value.ToString();
            written.Parameters.RemoveAll(existing => existing.Name == parameter.Name);
            written.Parameters.Add(new Parameter(parameter.Name, value, written.Line));
        }

        AmpleDocument document = AmpleVersions.ForBuild(song);
        BlockNode block = document.Blocks.FirstOrDefault(candidate => candidate.Name == blockName) ?? throw new AmpleException("AMP5530", "The effect block is not in the selected song.");
        IBlockRenderer renderer = AudioEffects.All.Concat(ExtraEffects.All).FirstOrDefault(candidate => candidate.BlockType == block.Type)
            ?? throw new AmpleException("AMP5530", "This block does not have a built-in audio effect preview.");
        // the take the page shows for the input (the last build, a cache hit or the one chosen) is fine; it only has to exist
        if (block.Froms.Count == 0) throw new AmpleException("AMP5530", "This effect block has no input to preview.");
        takeId = s.Bank.ResolveTakeId(takeId);

        Ample.Storage.Takes.TakeRecord takeRecord = s.Bank.GetTake(takeId);
        FromLine selectedInput = block.Froms.FirstOrDefault(input => !input.Disabled && input.Input is "in" or "render_in")
            ?? throw new AmpleException("AMP5530", "This effect block has no active audio or render input.");
        string inputRole = selectedInput.Output;
        if (inputRole == "render")
        {
            BlockNode sourceBlock = document.Blocks.FirstOrDefault(source => source.Name == selectedInput.Block)
                ?? throw new AmpleException("AMP5530", "The selected input source is no longer in the song.");
            inputRole = s.Spec.Templates[sourceBlock.Type].Outputs.FirstOrDefault(port => port.Type == "audio")?.Name
                ?? throw new AmpleException("AMP5530", "The selected render input has no audio output.");
        }
        Ample.Storage.Takes.TakeDataRef audio = takeRecord.Data.FirstOrDefault(data => data.Role == inputRole)
            ?? takeRecord.Data.FirstOrDefault(data => data.Role == "audio" || data.Role == "out")
            ?? throw new AmpleException("AMP5530", "The selected input take has no audio data.");
        await using Stream stream = s.Bank.OpenData(audio.DataId);
        using MemoryStream inputBuffer = new();
        byte[] buffer = new byte[64 * 1024];
        int read;
        while ((read = await stream.ReadAsync(buffer, c.RequestAborted).ConfigureAwait(false)) > 0)
        {
            if (inputBuffer.Length + read > 128L * 1024 * 1024) throw new AmpleException("AMP5530", "The source audio exceeds the preview input limit.");
            await inputBuffer.WriteAsync(buffer.AsMemory(0, read), c.RequestAborted).ConfigureAwait(false);
        }

        short[] inputSamples;
        int sampleRate;
        try { (inputSamples, sampleRate) = Wav.Decode(inputBuffer.ToArray()); }
        catch (Exception error) when (error is InvalidDataException or ArgumentOutOfRangeException) { throw new AmpleException("AMP5530", "The source take is not a supported mono WAV file."); }
        (int firstSample, int lastSample) = EffectPreviewRange.Bounds(inputSamples.Length, sampleRate, fromMs, toMs);
        if (lastSample <= firstSample) throw new AmpleException("AMP5530", "The requested preview range contains no audio.");
        // over a tempo map the effect begins at a bar line before the range, so what counts beats is where the song has it
        (SongClock Clock, int Lead)? place = PlaceOf(document, selectedInput.Block, sampleRate, firstSample);
        int lead = place?.Lead ?? 0;
        firstSample -= lead;
        short[] rangeSamples = inputSamples[firstSample..lastSample];
        byte[] rangeBytes = Wav.Encode(rangeSamples, sampleRate);
        byte[] originalBytes = inputBuffer.ToArray();
        if (originalBytes.Length >= 44 && System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(originalBytes.AsSpan(22)) == 2)
        {
            (StereoBuffer channels, _) = StereoWav.Decode(originalBytes);
            rangeBytes = StereoWav.Encode(new StereoBuffer(channels.Left[firstSample..lastSample], channels.Right[firstSample..lastSample]), sampleRate);
        }
        // a compressor with a connected key (the sidechain): the renderer reads the take of the key block next to the input, cut to the same range (issue 168)
        byte[]? keyBytes = null;
        FromLine? keyLine = block.Froms.FirstOrDefault(input => !input.Disabled && input.Input == "key");
        if (keyLine is not null)
        {
            IReadOnlyList<IBlockRenderer> keyRenderers = await s.RenderersAsync(c.RequestAborted).ConfigureAwait(false);
            string? keyTake = s.NewControl(document, keyRenderers).SelectedTake(keyLine.Block);
            if (keyTake is not null)
            {
                Ample.Storage.Takes.TakeRecord keyRecord = s.Bank.GetTake(s.Bank.ResolveTakeId(keyTake));
                Ample.Storage.Takes.TakeDataRef keyData = keyRecord.Data.FirstOrDefault(data => data.Role == "audio" || data.Role == "out")
                    ?? throw new AmpleException("AMP5530", "The take of the key input has no audio data.");
                await using Stream keyStream = s.Bank.OpenData(keyData.DataId);
                using MemoryStream keyBuffer = new();
                await keyStream.CopyToAsync(keyBuffer, c.RequestAborted).ConfigureAwait(false);
                keyBytes = EffectPreviewRange.Cut(keyBuffer.ToArray(), fromMs, toMs, lead / (double)sampleRate);
            }
        }

        // the render uses the tempo and the meter of the song, so a preview made at another tempo or meter is another preview (issue 169)
        double tempoThere = document.Project?.Tempo ?? 100;
        string tempoText = tempoThere.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string meterText = (document.Project?.BeatsPerBar ?? 4.0).ToString(System.Globalization.CultureInfo.InvariantCulture);
        string timing = tempoText + "/" + meterText + (place is { } at ? "/" + at.Clock.Identity : string.Empty);
        string inputHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(rangeBytes));
        if (keyBytes is not null)
        {
            inputHash += Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(keyBytes));   // another key is another preview
        }
        string keyText = string.Join('\n', block.Type, blockName, parameters.GetRawText(), takeId, fromMs, toMs, timing, inputHash);
        string cacheKey = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(keyText)));
        if (!EffectPreviewCache.TryGetValue(cacheKey, out byte[]? preview))
        {
            await EffectPreviewGate.WaitAsync(c.RequestAborted).ConfigureAwait(false);
            try
            {
                if (!EffectPreviewCache.TryGetValue(cacheKey, out preview))
                {
                    long tempoMilli = (long)Math.Round(tempoThere * 1000, MidpointRounding.AwayFromZero);
                    int samplesPerBar = FixedAudio.SamplesPerBar(sampleRate, tempoMilli);
                    int bars = Math.Max(1, (rangeSamples.Length + samplesPerBar - 1) / samplesPerBar);
                    Dictionary<string, byte[]> previewInputs = new() { ["in"] = rangeBytes };
                    if (keyBytes is not null)
                    {
                        previewInputs["key"] = keyBytes;
                    }

                    RenderRequest request = new(block, s.Spec.Templates[block.Type], sampleRate, samplesPerBar, 1, bars, Enumerable.Range(1, bars).ToHashSet(), previewInputs, 0, s.Root)
                    {
                        AmpleRoot = s.AmpleRoot,
                        AmpleVersion = AmpleVersions.Of(document.Project),
                        FloatTakes = document.Project?.FloatTakes == true,
                        FloatAll = document.Project?.FloatAll == true,
                    };
                    if (place is { } there) request = OnClock(request, there.Clock, rangeSamples.Length);
                    IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, c.RequestAborted).ConfigureAwait(false);
                    byte[] rendered = outputs.FirstOrDefault(output => output.Role == "out")?.Data ?? throw new AmpleException("AMP5530", "The effect renderer returned no audio preview.");
                    short[] renderedSamples;
                    int renderedRate;
                    try { (renderedSamples, renderedRate) = Wav.Decode(rendered); }
                    catch (Exception error) when (error is InvalidDataException or ArgumentOutOfRangeException)
                    {
                        throw new AmpleException("AMP5530", "The effect renderer returned an unsupported WAV preview.");
                    }
                    int begin = Math.Min(lead, renderedSamples.Length), previewEnd = begin + (int)Math.Min(renderedSamples.Length - begin, (long)renderedRate * 30);
                    preview = Wav.Encode(renderedSamples.AsSpan(begin, previewEnd - begin), renderedRate);
                    if (rendered.Length >= 44 && System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(rendered.AsSpan(22)) == 2)
                    {
                        (StereoBuffer channels, _) = StereoWav.Decode(rendered);
                        preview = StereoWav.Encode(new StereoBuffer(channels.Left[begin..previewEnd], channels.Right[begin..previewEnd]), renderedRate);
                    }
                    if (preview.Length <= 64 * 1024 * 1024)
                    {
                        EffectPreviewCache[cacheKey] = preview;
                        EffectPreviewCacheOrder.Enqueue(cacheKey);
                        Interlocked.Add(ref EffectPreviewCacheBytes, preview.Length);
                        while ((EffectPreviewCache.Count > 24 || Interlocked.Read(ref EffectPreviewCacheBytes) > 64 * 1024 * 1024) && EffectPreviewCacheOrder.TryDequeue(out string? oldest))
                            if (EffectPreviewCache.TryRemove(oldest, out byte[]? removed)) Interlocked.Add(ref EffectPreviewCacheBytes, -removed.Length);
                    }
                }
            }
            finally { EffectPreviewGate.Release(); }
        }

        return Results.File(preview, "audio/wav");
    }

    /// <summary>The route /api/macro/tables. (GET /api/macro/tables)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult MacroTables(ProjectSession s)
    {
        return Results.Bytes(Ample.Audio.Mutable.TwinDataFile.Bytes(Ample.Audio.Mutable.TwinDataFile.Kind.MacroTables), "application/octet-stream");
    }

    /// <summary>The route /api/modal/samples. (GET /api/modal/samples)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult ModalSamples(ProjectSession s)
    {
        return Results.Bytes(Ample.Audio.Mutable.TwinDataFile.Bytes(Ample.Audio.Mutable.TwinDataFile.Kind.ModalSamples), "application/octet-stream");
    }

    /// <summary>The route /api/epiano/waves. (GET /api/epiano/waves)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult EpianoWaves(ProjectSession s)
    {
        return Results.Bytes(Ample.Audio.Mutable.TwinDataFile.Bytes(Ample.Audio.Mutable.TwinDataFile.Kind.EPianoWaves), "application/octet-stream");
    }

    /// <summary>The route /api/soundfont/subset. (GET /api/soundfont/subset)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult SoundFontSubset(ProjectSession s, HttpContext c)
    {
        IReadOnlyList<(int Bank, int Program)> asked = SoundFontSubsets.ParsePresets(c.Request.Query["presets"].ToString());
        SoundFontSubsets.Subset subset = SoundFontSubsets.Get(s.Root, s.AmpleRoot, c.Request.Query["file"].ToString(), asked);
        c.Response.Headers["X-Ample-Sf2-Presets"] = string.Join(',', subset.Presets);
        c.Response.Headers.CacheControl = "private, max-age=86400";
        return Results.Bytes(subset.Bytes, "application/octet-stream", entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue("\"" + subset.Key.Replace('/', '-') + "\""));
    }

    /// <summary>The route /api/mda-piano/waves. (GET /api/mda-piano/waves)</summary>
    /// <param name="s">The project.</param>
    /// <returns>The answer.</returns>
    internal static IResult MdaPianoWaves(ProjectSession s)
    {
        return Results.Bytes(Ample.Audio.Mutable.TwinDataFile.Bytes(Ample.Audio.Mutable.TwinDataFile.Kind.MdaPianoWaves), "application/octet-stream");
    }
}
