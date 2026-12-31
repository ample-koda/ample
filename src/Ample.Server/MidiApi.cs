using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Midi;
using Ample.Language;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The MIDI and note routes (#2544, step 4): upload, info, notes, the notes of a clip, bake, editable pieces, random seeds, duplicate, provenance,
/// a GM audition and the two downloads. Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls
/// these handlers.
/// </summary>
internal static class MidiApi
{
    /// <summary>Validates and imports bounded MIDI bytes into assets. (POST /api/midi/upload)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Upload(ProjectSession s, HttpContext c)
    {
        Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature? limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = SmfLimits.Standard.MaxFileBytes;
        string extension = c.Request.Query["extension"].ToString().ToLowerInvariant();
        if (extension is not (".mid" or ".midi")) throw new AmpleException("AMP5501", "MIDI uploads must use .mid or .midi.");
        if (c.Request.ContentLength.HasValue && c.Request.ContentLength.Value > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
        await using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        while (true)
        {
            int read = await c.Request.Body.ReadAsync(chunk, c.RequestAborted);
            if (read == 0) break;
            if (buffer.Length + read > SmfLimits.Standard.MaxFileBytes) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported size limit.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), c.RequestAborted);
        }
        byte[] bytes = buffer.ToArray();
        if (bytes.Length == 0) throw new AmpleException("AMP5501", "The MIDI file is empty.");
        SmfFile parsed;
        try { parsed = SmfReader.Parse(bytes, SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        string selectedTrack = c.Request.Query["track"].ToString();
        bool knownTrack = selectedTrack == "all" || (int.TryParse(selectedTrack, out int trackIndex) && trackIndex >= 0 && trackIndex < parsed.Tracks.Count);
        if (!knownTrack) throw new AmpleException("AMP5501", "The selected MIDI track does not exist.");
        IEnumerable<SmfTrack> selectedTracks = selectedTrack == "all" ? parsed.Tracks : [parsed.Tracks[ParseInt(selectedTrack, System.Globalization.CultureInfo.InvariantCulture)]];
        long lastTick = selectedTracks.SelectMany(t => t.Events).Select(e => e.Tick).DefaultIfEmpty(0).Max();
        int bars = checked((int)Math.Max(1, (lastTick + 4L * parsed.TicksPerQuarter - 1) / (4L * parsed.TicksPerQuarter)));
        if (bars > 100_000) throw new AmpleException("AMP5501", "The MIDI file exceeds the supported 100,000-bar song limit.");
        string path = "assets/midi/" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant() + extension;
        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        if (!File.Exists(full)) await s.Bus.RunAsync("midi.upload", JsonSerializer.Serialize(new { path, bytes = bytes.Length }), async () =>
        {
            string directory = Path.GetDirectoryName(full)!;
            s.Fs.CreateDirectory(directory);
            string temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { await s.Fs.WriteAllBytesDurableAsync(temp, bytes, c.RequestAborted); s.Fs.Move(temp, full, overwrite: false); s.Fs.FlushDirectory(directory); }
            catch { s.Fs.DeleteFile(temp); throw; }
        }, c.RequestAborted);
        return Ok(new { path, tracks = parsed.Tracks.Count, bars });
    }

    /// <summary>A bounded summary of a project MIDI file. (GET /api/midi/info)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Info(ProjectSession s, HttpContext c)
    {
        BlockNode midi = new() { Type = "midi", Name = "info" };
        midi.Parameters.Add(new Parameter("file", c.Request.Query["file"].ToString(), 0));
        string full = BuiltInRenderers.MidiFile(s.Root, midi) ?? throw new AmpleException("AMP5501", "The MIDI file must be a project-contained .mid or .midi file.");
        SmfFile file;
        try { file = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        long ticks = file.Tracks.SelectMany(t => t.Events).Select(e => e.Tick).DefaultIfEmpty(0).Max();
        SmfTempo tempo = file.TempoMap[0];
        return Ok(new
        {
            tracks = file.Tracks.Count,
            file.Format,
            ppq = file.TicksPerQuarter,
            tempo.MicrosecondsPerQuarter,
            lengthTicks = ticks,
            bars = (ticks + 4L * file.TicksPerQuarter - 1) / (4L * file.TicksPerQuarter),
        });
    }

    /// <summary>The paired notes of a project MIDI file. (GET /api/midi/notes)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Notes(ProjectSession s, HttpContext c)
    {
        BlockNode midi = new() { Type = "midi", Name = "notes" };
        midi.Parameters.Add(new Parameter("file", c.Request.Query["file"].ToString(), 0));
        string full = BuiltInRenderers.MidiFile(s.Root, midi) ?? throw new AmpleException("AMP5501", "The MIDI file must be a project-contained .mid or .midi file.");
        SmfFile file;
        try { file = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        string selected = c.Request.Query["track"].ToString();
        int[] tracks = string.IsNullOrEmpty(selected) || selected == "all"
            ? [.. Enumerable.Range(0, file.Tracks.Count)]
            : int.TryParse(selected, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int one) && one >= 0 && one < file.Tracks.Count
                ? [one]
                : throw new AmpleException("AMP5501", "The track must be all or a zero-based track number.");
        List<object> notes = [];
        bool truncated = false;
        foreach (int index in tracks)
        {
            foreach (MidiNoteSpan note in MidiNotePairer.Pair(file.Tracks[index], index).Notes)
            {
                if (notes.Count >= 100_000) { truncated = true; break; }
                notes.Add(new
                {
                    start = note.StartTick,
                    end = note.EndTick,
                    pitch = note.Pitch,
                    velocity = note.Velocity,
                    channel = note.Channel,
                    bank = note.Bank,
                    program = note.Program,
                    track = index,
                });
            }
        }

        return Ok(new { ppq = file.TicksPerQuarter, microsecondsPerQuarter = file.TempoMap[0].MicrosecondsPerQuarter, tracks = file.Tracks.Count, notes, truncated });
    }

    /// <summary>The notes a midi-clip block plays. (POST /api/midi/clip-notes)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ClipNotes(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession session = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        // the clip as the build reads it: an older song gets its steps (an ample 1 melody reads c4:1/8 as one beat), like the build, so the browser plays what the build plays
        AmpleDocument document = AmpleVersions.ForBuild(s.ParseExpanded(session));
        if (document.Blocks.FirstOrDefault(candidate => candidate.Name == Str(body, "block") && candidate.Type == "tracker") is { } tracker)
        {
            return TrackerNotesOf(s, document, tracker, Opt(body, "channel"), c.RequestAborted);
        }

        BlockNode block = document.Blocks.FirstOrDefault(candidate => candidate.Name == Str(body, "block") && candidate.Type == "midi-clip")
            ?? throw new AmpleException("AMP5501", "The block is not a midi-clip of this song.");
        // whole: true also gives the bars that the clip hides at its start, for notes that are written beside the word (a melody or chords written out)
        if (body.TryGetProperty("whole", out JsonElement whole) && whole.ValueKind == JsonValueKind.True) block = ClipWindow.Whole(block);
        int bars = int.TryParse(UnitValues.Bare(block.Parameters.FirstOrDefault(p => p.Name == "bars")?.Value.Trim().Trim('"') ?? string.Empty, "bars"),
            System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int parsedBars) && parsedBars is > 0 and <= 512
             ? parsedBars : 16;
        // a looping clip plays for the length the build gives it (its placement), not for a fixed 16 bars
        bool loops = ClipLoop.TryParse(block.Parameters.FirstOrDefault(p => p.Name == "loop")?.Value, out ClipLoop? clipLoop) && clipLoop is { } looping && looping != new ClipLoop(1, int.MaxValue);
        if (loops || ClipPlaces.Of(block) is not null)
        {
            bars = Math.Clamp(BuildEngine.EffectiveBars(block, document, BuildFiles.Of(s.Root, s.AmpleRoot), s.Spec), 1, 512);
        }

        long tempoMilli = (long)((document.Project?.Tempo ?? 120) * 1000 + 0.5);
        HashSet<int> played = [.. Enumerable.Range(1, bars)];
        RenderRequest request = new(
            block,
            s.Spec.Templates["midi-clip"],
            44_100,
            FixedAudio.SamplesPerBar(44_100, tempoMilli),
            1,
            bars,
            played,
            new Dictionary<string, byte[]>(),
            0,
            s.Root)
        {
            AmpleRoot = s.AmpleRoot,
        };
        if (SongPlaces.Changes(document.Project))
        {
            // a bar is as long as the song has it there
            request = request with
            {
                BeatsPerBar = 0,
                ExactSamplesPerBar = 0,
                Span = new SongSpan(BuildEngine.SongClockOf(document, block), bars, played, new Dictionary<string, byte[]>()),
            };
        }


        IReadOnlyList<RenderOutput> rendered = await BuiltInRenderers.All.Single(renderer => renderer.BlockType == "midi-clip").RenderAsync(request, c.RequestAborted);
        using JsonDocument notes = JsonDocument.Parse(rendered.Single(output => output.Role == "notes").Data);
        string Text(JsonElement note, string name, decimal fallback) =>
            (note.TryGetProperty(name, out JsonElement value) && value.TryGetDecimal(out decimal number) ? number : fallback)
                .ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        List<string> entries = [];
        IEnumerable<JsonElement> ordered = notes.RootElement.GetProperty("notes").EnumerateArray()
            .OrderBy(n => n.GetProperty("bar").GetInt32())
            .ThenBy(n => n.TryGetProperty("beat", out JsonElement beat) && beat.TryGetDecimal(out decimal value) ? value : 0m)
            .ThenBy(n => n.GetProperty("pitch").GetInt32());
        foreach (JsonElement note in ordered)
        {
            int velocityValue = note.TryGetProperty("velocity", out JsonElement velocity) ? velocity.GetInt32() : 96;
            entries.Add($"{note.GetProperty("bar").GetInt32()}:{Text(note, "beat", 0)}:{Text(note, "beats", 1)}:{note.GetProperty("pitch").GetInt32()}:{velocityValue}");
        }

        // origins: true also says, for a clip whose notes are a chain, which source note each note comes from (note-origin plan, step 3); the text stays as it was
        bool wantOrigins = body.TryGetProperty("origins", out JsonElement originsFlag) && originsFlag.ValueKind == JsonValueKind.True;
        // steps: true (NT18) also gives what a pipeline makes in its own order (stepsText) and the step of every note of that text (steps), for the roll
        bool wantSteps = body.TryGetProperty("steps", out JsonElement stepsFlag) && stepsFlag.ValueKind == JsonValueKind.True;
        object[] origins = [];
        (string Text, IReadOnlyList<string> Steps)? made = null;
        if (wantOrigins || wantSteps)
        {
            using Ample.Engine.Modules.ModuleService midi = s.Modules();

            if (wantOrigins)
            {
                origins = [.. NoteBake.Origins(session.Text, s.Spec, Str(body, "block"), midi.NoteOptions(), c.RequestAborted)
                    .Select(n => (object)new { at = n.At, len = n.Len, pitch = n.Pitch, source = n.Origin?.Source, index = n.Origin?.Index, lap = n.Origin?.Lap })];
            }

            if (wantSteps) made = NoteBake.Made(session.Text, s.Spec, Str(body, "block"), midi.NoteOptions(), c.RequestAborted);
        }

        string joined = string.Join(' ', entries);
        if (wantSteps) return Ok(new { text = joined, count = entries.Count, bars, origins = wantOrigins ? origins : null, stepsText = made?.Text, steps = made?.Steps });
        return Ok(wantOrigins ? new { text = joined, count = entries.Count, bars, origins = (object[]?)origins } : new { text = joined, count = entries.Count, bars, origins = (object[]?)null });
    }

    // the notes that a tracker plays, in the same text as those of a clip; channel is a number or a name, or left out for all of them
    private static IResult TrackerNotesOf(ProjectSession s, AmpleDocument document, BlockNode tracker, string? channel, CancellationToken token)
    {
        List<SemNote> notes = Ample.Audio.Tracker.TrackerNoteList.Of(document, tracker, BuildFiles.Of(s.Root, s.AmpleRoot), channel ?? string.Empty, token);
        const decimal micro = 1_000_000m;
        ClipBars bars = ClipBars.Of(document.Project, BuildEngine.FirstBarOf(document, tracker));
        static string Text(decimal number) => number.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
        List<string> entries = [];
        int last = 1;
        foreach (SemNote note in notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
        {
            (int number, long into) = bars.Place((long)note.Start);
            last = Math.Max(last, bars.Count((long)(note.Start + note.Length)));
            entries.Add($"{Text(number)}:{Text(into / micro)}:{Text(note.Length / micro)}:{Text(note.Pitch)}:{Text(note.Velocity)}");
        }

        return Ok(new { text = string.Join(' ', entries), count = entries.Count, bars = last, origins = (object[]?)null });
    }

    /// <summary>Bakes the note pipeline of a midi-clip up to a stage. (POST /api/notes/bake)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Bake(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession doc = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        string block = Str(body, "block");
        string? stage = body.TryGetProperty("stage", out JsonElement stageValue) && stageValue.ValueKind == JsonValueKind.String && stageValue.GetString()!.Length > 0 ? stageValue.GetString() : null;
        string? file = body.TryGetProperty("file", out JsonElement fileValue) && fileValue.ValueKind == JsonValueKind.String && fileValue.GetString()!.Length > 0 ? fileValue.GetString() : null;
        bool detach = body.TryGetProperty("detach", out JsonElement detachValue) && detachValue.ValueKind == JsonValueKind.True;
        if (file is not null) Ample.Audio.Engine.EngineFiles.Resolve(s.Root, file);   // a bake file is never in the private folder
        using Ample.Engine.Modules.ModuleService midi = s.Modules();

        try
        {
            BakeOutcome outcome = detach
                ? NoteBake.Detach(doc.Text, s.Spec, block, midi.NoteOptions(), c.RequestAborted)
                : NoteBake.Bake(doc.Text, s.Spec, block, stage, file, midi.NoteOptions(), c.RequestAborted);
            return Ok(new
            {
                text = outcome.Text,
                file = outcome.FilePath,
                fileContent = outcome.FileContent,
                notes = outcome.Notes,
                stage = outcome.Stage,
                notesHash = outcome.NotesHash,
                inputHash = outcome.InputHash,
            });
        }
        catch (NoteBakeException e)
        {
            throw new AmpleException(AmpleException.RuntimeCodeOr(e.Code, "AMP5702"), AmpleException.IsRuntimeCode(e.Code) ? e.Message : $"{e.Code}: {e.Message}");
        }
    }

    /// <summary>Rewrites one hand-written editable piece of a midi-clip. (POST /api/notes/editable)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Editable(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession doc = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        int index = body.TryGetProperty("index", out JsonElement indexValue) && indexValue.TryGetInt32(out int parsed) ? parsed : 0;
        try
        {
            return Ok(new { text = NoteBake.SetEditable(doc.Text, s.Spec, Str(body, "block"), index, Str(body, "notes").Trim().Trim('"')) });
        }
        catch (NoteBakeException e)
        {
            throw new AmpleException(AmpleException.RuntimeCodeOr(e.Code, "AMP5702"), AmpleException.IsRuntimeCode(e.Code) ? e.Message : $"{e.Code}: {e.Message}");
        }
    }

    /// <summary>Replaces every random-seed() of the song by a fixed seed. (POST /api/notes/random-seed)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> RandomSeed(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession doc = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        (string text, int count) = NoteBake.PickSeeds(
            doc.Text,
            () => System.Security.Cryptography.RandomNumberGenerator.GetInt32(1, int.MaxValue) * 1_048_576L + System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_048_576));
        return Ok(new { text, count });
    }

    /// <summary>Copies a midi-clip under a new name. (POST /api/notes/duplicate)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Duplicate(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession doc = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        NoteBake.SeedCopyMode mode = Str(body, "mode") switch
        {
            "reuse" => NoteBake.SeedCopyMode.Reuse,
            "fork" => NoteBake.SeedCopyMode.Fork,
            "independent" => NoteBake.SeedCopyMode.Independent,
            _ => throw new AmpleException("AMP5285", "The mode must be reuse, fork or independent."),
        };
        try
        {
            return Ok(new { text = NoteBake.DuplicateClip(doc.Text, s.Spec, Str(body, "block"), Str(body, "name"), mode) });
        }
        catch (NoteBakeException e)
        {
            throw new AmpleException(AmpleException.RuntimeCodeOr(e.Code, "AMP5702"), AmpleException.IsRuntimeCode(e.Code) ? e.Message : $"{e.Code}: {e.Message}");
        }
    }

    /// <summary>Where the randomness of a midi-clip comes from. (POST /api/notes/provenance)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Provenance(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        DocSession doc = await s.DocAsync(Str(body, "path"), c.RequestAborted).ConfigureAwait(false);
        using Ample.Engine.Modules.ModuleService modules = s.Modules();

        (IReadOnlyList<SeedUseInfo> seeds, IReadOnlyList<StreamUseInfo> streams, IReadOnlyList<(string Name, int Count)> names) =
            NoteBake.Provenance(doc.Text, s.Spec, Str(body, "block"), modules.NoteOptions());
        return Ok(new { seeds, streams, names = names.Select(n => new { name = n.Name, count = n.Count }) });
    }

    /// <summary>Renders a bounded temporary GM note preview. (POST /api/gm/audition)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Audition(ProjectSession s, HttpContext c)
    {
        Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature? limit = c.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = 64 * 1024;
        if (c.Request.ContentLength is > 64 * 1024) throw new AmpleException("AMP5502", "The GM audition request exceeds its size limit.");
        JsonElement body = await Body(c);
        int ReadInt(JsonElement value, string name, int min, int max) =>
            value.TryGetProperty(name, out JsonElement field) && field.TryGetInt32(out int parsed) && parsed >= min && parsed <= max
                ? parsed
                : throw new AmpleException("AMP5311", $"The audition field '{name}' is outside its supported range.");
        string file = Str(body, "file");
        int bank = ReadInt(body, "bank", 0, 16383), program = ReadInt(body, "program", 0, 127), channel = ReadInt(body, "channel", -1, 15), gain = ReadInt(body, "gain", -24, 12);
        string limiter = Str(body, "limiter");
        if (limiter is not ("soft" or "off")) throw new AmpleException("AMP5352", "The limiter must be 'soft' or 'off'.");
        // raw: at the level of the font, as a gm block with level raw plays them; auto (without the field): evened out
        string level = Opt(body, "level") ?? "auto";
        if (level is not ("auto" or "raw")) throw new AmpleException("AMP5351", "The gm level must be 'auto' or 'raw'.");
        bool goodList = body.TryGetProperty("notes", out JsonElement noteList) && noteList.ValueKind == JsonValueKind.Array && noteList.GetArrayLength() is >= 1 and <= 128;
        if (!goodList) throw new AmpleException("AMP5502", "A GM audition must contain 1 to 128 notes.");
        List<object> notes = [];
        foreach (JsonElement note in noteList.EnumerateArray())
        {
            int bar = ReadInt(note, "bar", 1, 2);
            int tick = ReadInt(note, "tick", 0, 3_999_999);
            int ticks = ReadInt(note, "ticks", 1, 4_000_000);
            int ppq = ReadInt(note, "ppq", 1, 1_000_000);
            int pitch = ReadInt(note, "pitch", 0, 127);
            int velocity = ReadInt(note, "velocity", 1, 127);
            if (tick >= 4L * ppq || ticks > 4L * ppq - tick) throw new AmpleException("AMP5502", "A GM audition note exceeds the supported bar length.");
            Dictionary<string, object> item = new() { ["bar"] = bar, ["tick"] = tick, ["ticks"] = ticks, ["ppq"] = ppq, ["pitch"] = pitch, ["velocity"] = velocity };
            if (note.TryGetProperty("channel", out _)) { int noteChannel = ReadInt(note, "channel", -1, 15); if (noteChannel >= 0) item["channel"] = noteChannel; }
            if (note.TryGetProperty("bank", out _)) { int noteBank = ReadInt(note, "bank", -1, 16383); if (noteBank >= 0) item["bank"] = noteBank; }
            if (note.TryGetProperty("program", out _)) { int noteProgram = ReadInt(note, "program", -1, 127); if (noteProgram >= 0) item["program"] = noteProgram; }
            notes.Add(item);
        }
        BlockNode block = new() { Type = "gm", Name = "gm-audition" };
        System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
        (string Name, string Value)[] values =
        [
            ("file", file),
            ("bank", bank.ToString(invariant)),
            ("program", program.ToString(invariant)),
            ("channel", channel.ToString(invariant)),
            ("gain", gain.ToString(invariant)),
            ("limiter", limiter),
            ("level", level),
        ];
        foreach ((string name, string value) in values) block.Parameters.Add(new Parameter(name, value, 0));
        byte[] input = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { notes });
        RenderRequest request = new(block, s.Spec.Templates["gm"], 44_100, 88_200, 1, 2,   // the full rate: at 22.05 kHz a 44.1 kHz sample was read twice as fast and its highs folded back as hiss
            new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = input }, 0, s.Root)
        {
            AmpleRoot = s.AmpleRoot,   // the packs beside the AMPLE of this server, as a build of the project finds them
        };
        IReadOnlyList<RenderOutput> rendered = await BuiltInRenderers.All.Single(renderer => renderer.BlockType == "gm").RenderAsync(request, c.RequestAborted);
        string warnings = System.Text.Encoding.UTF8.GetString(rendered.FirstOrDefault(output => output.Role == "warnings")?.Data ?? []);
        if (warnings.Length > 0)
        {
            // a header is one line of plain ASCII
            string joined = string.Join("; ", warnings.Split(["\r\n", "\n", "\r"], StringSplitOptions.RemoveEmptyEntries));
            c.Response.Headers["X-Ample-GM-Warnings"] = new string([.. joined.Where(ch => ch is >= ' ' and <= '~')]);
        }
        return Results.File(rendered.Single(output => output.Role == "audio").Data, "audio/wav");
    }

    /// <summary>Re-encodes a project MIDI source as a download. (GET /api/midi/download)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static IResult Download(ProjectSession s, HttpContext c)
    {
        BlockNode midi = new() { Type = "midi", Name = "download" };
        midi.Parameters.Add(new Parameter("file", c.Request.Query["file"].ToString(), 0));
        string full = BuiltInRenderers.MidiFile(s.Root, midi) ?? throw new AmpleException("AMP5501", "The MIDI file must be a project-contained .mid or .midi file.");
        SmfFile file;
        try { file = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        byte[] bytes;
        try { bytes = SmfWriter.Write(file, SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        string name = Path.GetFileNameWithoutExtension(full) + "-roundtrip.mid";
        return Results.File(bytes, "audio/midi", name);
    }

    /// <summary>Exports edited notes from a generated MIDI module. (POST /api/midi/module-download)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ModuleDownload(ProjectSession s, HttpContext c)
    {
        JsonElement body = await Body(c);
        string moduleName = Str(body, "name");
        if (moduleName.Length is < 1 or > 64 || moduleName.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))) throw new AmpleException("AMP5504", "The MIDI module name is invalid.");
        string path = ProjectPath.Resolve(s.Fs, s.Root, "modules/" + moduleName + ".module");
        FileInfo info = new(path);
        if (!info.Exists || info.Length > 64L * 1024 * 1024) throw new AmpleException("AMP5504", "The generated MIDI module is missing or exceeds its export size limit.");
        ModuleDocState state = await s.ModuleDocAsync("modules/" + moduleName + ".module", c.RequestAborted);
        string moduleSource;
        lock (state) moduleSource = state.Source;
        MidiModuleExport export = MidiModuleExporter.Export(moduleSource, s.Spec);
        if (export.Warnings.Count > 0) c.Response.Headers["X-Ample-Midi-Warnings"] = string.Join("; ", export.Warnings);
        return Results.File(export.Bytes, "audio/midi", moduleName + "-edited.mid");
    }
}
