using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Language;
using Ample.Storage.BlackBox;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The module routes (#2544, step 10): MIDI modules (make, activate) and the source and document of a module (read, write, edit, save).
/// Routes.Declare keeps their registrations (the catalogue and openapi.json are made from those) and calls these handlers.
/// </summary>
internal static class ModulesApi
{
    /// <summary>Makes a MIDI module. (POST /api/midi/module)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> MidiModule(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        string file = Str(b, "file").Replace('\\', '/');
        BlockNode midi = new() { Type = "midi", Name = "convert" };
        midi.Parameters.Add(new Parameter("file", file, 0));
        string full = Ample.Audio.Engine.BuiltInRenderers.MidiFile(s.Root, midi) ?? throw new AmpleException("AMP5501", "The MIDI file must be a project-contained .mid or .midi file.");
        SmfFile parsed;
        try { parsed = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard); }
        catch (SmfFormatException ex) { throw new AmpleException("AMP5501", ex.Message); }
        string track = Opt(b, "track") ?? "all";
        if (track != "all" && (!int.TryParse(track, out int trackIndex) || trackIndex < 0 || trackIndex >= parsed.Tracks.Count))
        {
            throw new AmpleException("AMP5503", "The MIDI track selector must be 'all' or a valid zero-based track number.");
        }
        SmfFile selected = track == "all" ? parsed : SmfTracks.SelectWithGlobalMeta(parsed, ParseInt(track, System.Globalization.CultureInfo.InvariantCulture));
        MidiModuleConversion result = await MidiModuleConverter.WriteAsync(selected, s.Root, Str(b, "name"), s.Bus, c.RequestAborted);
        int tempo = Math.Clamp((60_000_000 + parsed.TempoMap[0].MicrosecondsPerQuarter / 2) / parsed.TempoMap[0].MicrosecondsPerQuarter, 20, 300);
        return Ok(new { path = "modules/" + result.Name + ".module", result.Name, tempo, ppq = parsed.TicksPerQuarter, warnings = result.Warnings });
    }

    /// <summary>Activates a MIDI module. (POST /api/midi/module-activate)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> ActivateMidiModule(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement body = await Body(c);
        string modulePath = Str(body, "path").Replace('\\', '/');
        if (!modulePath.StartsWith("modules/", StringComparison.Ordinal) || !modulePath.EndsWith(".module", StringComparison.Ordinal))
        {
            throw new AmpleException("AMP5504", "The MIDI variant module path is invalid.");
        }
        string moduleName = modulePath[8..^7];
        if (moduleName.Length is < 1 or > 64 || moduleName.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_'))) throw new AmpleException("AMP5504", "The MIDI module name is invalid.");
        string songPath = Str(body, "songPath");
        string blockName = Str(body, "block");
        DocSession document = await s.DocAsync(songPath, c.RequestAborted);
        Check(document, body);
        AmpleDocument parsed = s.Parse(document);
        BlockNode midi = parsed.Blocks.FirstOrDefault(block => block.Name == blockName && block.Type == "midi") ?? throw new AmpleException("AMP5504", "The associated MIDI block no longer exists.");
        if (midi.Parameters.FirstOrDefault(parameter => parameter.Name == "variant-module")?.Value != moduleName
            || string.IsNullOrWhiteSpace(midi.Parameters.FirstOrDefault(parameter => parameter.Name == "source-file")?.Value))
        {
            throw new AmpleException("AMP5504", "The module is not registered as this MIDI block's editable variant.");
        }
        ModuleDocState state = await s.ModuleDocAsync(modulePath, c.RequestAborted);
        string moduleSource;
        lock (state) moduleSource = state.Source;
        MidiModuleExport export = MidiModuleExporter.Export(moduleSource, s.Spec);
        string outputPath = "assets/midi/" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(export.Bytes)) + ".mid";
        string outputFullPath = ProjectPath.Resolve(s.Fs, s.Root, outputPath);
        if (!File.Exists(outputFullPath)) await s.Bus.RunAsync("midi.variant-export", JsonSerializer.Serialize(new { path = outputPath, bytes = export.Bytes.Length }), async () =>
        {
            string directory = Path.GetDirectoryName(outputFullPath)!;
            s.Fs.CreateDirectory(directory);
            string temporary = outputFullPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { await s.Fs.WriteAllBytesDurableAsync(temporary, export.Bytes, c.RequestAborted); s.Fs.Move(temporary, outputFullPath, overwrite: false); s.Fs.FlushDirectory(directory); }
            catch { s.Fs.DeleteFile(temporary); throw; }
        }, c.RequestAborted);
        await s.Bus.ExecuteAsync(new WriteFileCommand(modulePath, moduleSource), c.RequestAborted);
        EditResult fileEdit = Edits.SetParameter(parsed, blockName, "file", outputPath);
        if (!fileEdit.Ok) throw new AmpleException("AMP5504", "The MIDI block cannot activate its exported variant.");
        DocSession nextDocument = new(songPath, Edits.Apply(document.Text, fileEdit.Edits));
        AmpleDocument nextParsed = s.Parse(nextDocument);
        EditResult variantEdit = Edits.SetParameter(nextParsed, blockName, "variant-file", outputPath);
        if (!variantEdit.Ok) throw new AmpleException("AMP5504", "The MIDI block cannot retain its exported variant path.");
        string nextText = Edits.Apply(nextDocument.Text, variantEdit.Edits);
        ChangeDoc(document, body, versionRequired: true, basis: null, _ => nextText, events);
        return Ok(new { midi = DocView(document, s.Parse(document), s), path = outputPath, warnings = export.Warnings });
    }

    /// <summary>The document of a module. (GET /api/module/doc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Doc(ProjectSession s, HttpContext c)
    {
        ModuleDocState state = await s.ModuleDocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        return Ok(ModuleDocView(state, s));
    }

    /// <summary>The source of a module. (GET /api/module/source)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> Source(ProjectSession s, HttpContext c)
    {
        ModuleDocState state = await s.ModuleDocAsync(c.Request.Query["path"].ToString(), c.RequestAborted);
        return Ok(new { path = state.Document.Path, version = state.Document.Version, text = state.Source, facts = Ample.Audio.Midi.MidiModuleFacts.FromSource(state.Source).UnsupportedFeatures });
    }

    /// <summary>Writes the source of a module. (PUT /api/module/source)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveSource(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        ModuleDocState state = await s.ModuleDocAsync(Str(b, "path"), c.RequestAborted);
        Check(state.Document, b);
        Ample.Language.ModuleDefinition parsed = Ample.Language.ModuleDefinition.Parse(Str(b, "text"));
        if (parsed.Problems.Count > 0) throw new AmpleException("AMP5326", "The project module source is malformed.");
        lock (state)
        {
            Check(state.Document, b);
            state.Source = Str(b, "text");
            state.Document.Text = parsed.Body;
            state.Document.Version++;
        }
        events!.Publish("doc.changed", new { state.Document.Path, state.Document.Version });
        return Ok(ModuleDocView(state, s));
    }

    /// <summary>Writes the document of a module. (PUT /api/module/doc)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveDoc(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        ModuleDocState state = await s.ModuleDocAsync(Str(b, "path"), c.RequestAborted);
        Check(state.Document, b);
        lock (state)
        {
            Check(state.Document, b);
            PasteMadeFor made = new(PasteMadeFor.Name(true, Str(b, "path")), state.Document.Version, Str(b, "text"));
            PendingPasteFiles.TakenPaste? taken = s.PasteFiles.Write(Opt(b, "paste"), made, s.Root, s.Clock.UtcNow, c.RequestAborted);
            try
            {
                ProjectSession.UpdateModuleDoc(state, Str(b, "text"));
            }
            catch
            {
                // the text did not come into the module: its files go again and the paste waits for a second try
                s.PasteFiles.PutBack(taken);
                throw;
            }
        }
        events!.Publish("doc.changed", new { state.Document.Path, state.Document.Version });
        return Ok(ModuleDocView(state, s));
    }

    /// <summary>Edits the document of a module. (POST /api/module/doc/edit)</summary>
    /// <param name="s">The project.</param>
    /// <param name="events">The event bus of the studio (null in the catalogue run).</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> EditDoc(ProjectSession s, EventBus? events, HttpContext c)
    {
        JsonElement b = await Body(c);
        ModuleDocState state = await s.ModuleDocAsync(Str(b, "path"), c.RequestAborted);
        Check(state.Document, b);
        AmpleDocument parsed = s.Parse(state.Document);
        JsonElement op = b.GetProperty("op");
        // the same dispatcher as a song edit (#2540): a hand copy here drifted and refused copyBlock, insertEffect, bypassEffect and the settings
        EditResult result = RunDocEdit(s, parsed, b, op);
        if (!result.Ok) throw new AmpleException("AMP5286", result.Error!);
        lock (state)
        {
            Check(state.Document, b);
            if (!string.Equals(state.Document.Text, parsed.Text, StringComparison.Ordinal)) throw new AmpleException("AMP5280", "The module changed while the edit was prepared; try again.");
            ProjectSession.UpdateModuleDoc(state, Edits.Apply(state.Document.Text, result.Edits));
        }
        events!.Publish("doc.changed", new { state.Document.Path, state.Document.Version });
        return Ok(ModuleDocView(state, s));
    }

    /// <summary>Saves the document of a module. (POST /api/module/doc/save)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The answer.</returns>
    internal static async Task<IResult> SaveDocText(ProjectSession s, HttpContext c)
    {
        JsonElement b = await Body(c);
        ModuleDocState state = await s.ModuleDocAsync(Str(b, "path"), c.RequestAborted);
        await s.Bus.ExecuteAsync(new WriteFileCommand(state.Document.Path, state.Source), c.RequestAborted);
        state.Document.Saved = state.Document.Text;
        return Ok(ModuleDocView(state, s));
    }
}
