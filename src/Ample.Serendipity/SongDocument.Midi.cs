using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Engine.Midi;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.Projects;

namespace Ample.Serendipity;

/// <summary>
/// The MIDI variants of a midi block and "Turn into plain notes" (plan/native-studio-gaps.md I14, the web's <c>editMidiVariant</c>, <c>switchMidiVariant</c> and
/// <c>/api/notes/bake</c> with detach): a MIDI file becomes an editable module (written through the journal) that the block can use instead of the file, the block
/// switches back and forth, and a midi-clip's note pipeline is turned into the plain notes it gives.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>The name of a new variant module of a block: block-midi, then -2, -3… when the module exists (letters, digits, - and _, at most 64).</summary>
    /// <param name="block">The block.</param>
    /// <param name="exists">Whether a module name is taken.</param>
    public static string VariantModuleName(string block, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        string clean = new([.. (block ?? string.Empty).Select(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' ? c : '-')]);
        string name = (clean.Length > 48 ? clean[..48] : clean) + "-midi";
        string candidate = name;
        for (int i = 2; exists(candidate); i++)
        {
            string suffix = "-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            candidate = (name.Length + suffix.Length > 64 ? name[..(64 - suffix.Length)] : name) + suffix;
        }

        return candidate;
    }

    /// <summary>
    /// The full path of the module that a block's written <c>variant-module</c> names, or null when the name leaves the project (the value is text of the song, which can
    /// come from a shared project: it goes through the one project-path function, never joined onto a folder).
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="module">The written module name.</param>
    internal static string? VariantModulePath(string projectRoot, string module) =>
        ProjectFileAccess.Resolve(projectRoot, "modules/" + module + ".module");

    /// <summary>Makes (or opens) the editable module of a midi block's file and names it in the block (source-file, variant-module), then opens the module.</summary>
    /// <param name="block">The midi block.</param>
    /// <returns>The task.</returns>
    public async Task EditMidiVariantAsync(string block)
    {
        string module = WrittenValue(block, "variant-module");
        string modulesFolder = System.IO.Path.Combine(ProjectRoot, "modules");
        if (module.Length > 0)
        {
            string? existing = VariantModulePath(ProjectRoot, module);
            if (existing is null || !File.Exists(existing)) { Say("The MIDI variant module is missing; the original file is still active."); return; }
            OpenRequested?.Invoke(existing);
            return;
        }

        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "midi" } node) return;
        string trackText = WrittenValue(block, "track");
        string source = WrittenValue(block, "source-file") is { Length: > 0 } s ? s : WrittenValue(block, "file");
        BlockNode probe = new() { Type = "midi", Name = "convert" };
        probe.Parameters.Add(new Parameter("file", source, 0));
        string? full = BuiltInRenderers.MidiFile(ProjectRoot, probe);
        if (full is null || ProjectFileAccess.Resolve(ProjectRoot, source) is null)
        {
            Say("The MIDI file must be a project-contained .mid or .midi file.");
            return;
        }

        string name = VariantModuleName(block, n => File.Exists(System.IO.Path.Combine(modulesFolder, n + ".module")));
        string root = ProjectRoot;
        try
        {
            await Task.Run(async () =>
            {
                SmfFile parsed = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(full), SmfLimits.Standard);
                // I14: a block that plays one track makes a variant of that track, with the tempo, meter and key of the whole file (the server's rule)
                if (!SmfTracks.TryTrack(trackText, parsed.Tracks.Count, out int? track))
                {
                    throw new AmpleException("AMP5503", $"The MIDI track selector must be 'all' or a track from 0 to {parsed.Tracks.Count - 1}.");
                }

                if (track is int one) parsed = SmfTracks.SelectWithGlobalMeta(parsed, one);
                PhysicalFileSystem fs = new();
                SystemClock clock = new();
                using OpenProject open = await ProjectStore.OpenAsync(fs, clock, root, readOnly: false).ConfigureAwait(false);
                using Journal journal = await Journal.OpenAsync(fs, clock, root, open.Manifest.Id.ToString("D")).ConfigureAwait(false);
                await MidiModuleConverter.WriteAsync(parsed, root, name, new CommandBus(journal, new CommandContext(fs, root, clock), "ui"), CancellationToken.None).ConfigureAwait(false);
            }).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or SmfFormatException or AmpleException)
        {
            Say("The MIDI variant could not be made: " + ex.Message);
            return;
        }

        SetParameters(block, [("source-file", SpeechModel.Quote(source)), ("variant-module", name)], $"{block}: a MIDI variant {name} to edit");
        OpenRequested?.Invoke(System.IO.Path.Combine(modulesFolder, name + ".module"));
        Say($"Made the module {name} of {source}. The original stays available from the block's menu.");
    }

    /// <summary>Switches a midi block to its original file or to its edited variant (one change).</summary>
    /// <param name="block">The block.</param>
    /// <param name="edited">True for the variant.</param>
    public void UseMidiVariant(string block, bool edited)
    {
        string file = edited ? WrittenValue(block, "variant-file") : WrittenValue(block, "source-file") is { Length: > 0 } s ? s : WrittenValue(block, "file");
        if (file.Length == 0) { Say("Save the MIDI variant first."); return; }
        if (file == WrittenValue(block, "file")) { Say(edited ? "The edited MIDI is already active." : "The original MIDI is already active."); return; }
        SetParameter(block, "file", SpeechModel.Quote(file));
    }

    /// <summary>Turns the note pipeline of a midi-clip into the plain notes it gives (or bakes it), as one change.</summary>
    /// <param name="block">The midi-clip.</param>
    /// <param name="detach">True: plain notes; false: bake.</param>
    public void BakeNotes(string block, bool detach)
    {
        ParseOptions options = session.NoteOptions();
        int count = 0;
        ApplyEdit(
            (doc, text) =>
            {
                try
                {
                    BakeOutcome outcome = detach
                        ? NoteBake.Detach(text, doc.Spec ?? session.Spec, block, options)
                        : NoteBake.Bake(text, doc.Spec ?? session.Spec, block, null, null, options);
                    count = outcome.Notes;
                    return (outcome.Text, null);
                }
                catch (NoteBakeException e)
                {
                    return (null, $"{e.Code}: {e.Message}");
                }
            },
            detach ? $"{block} is plain notes now." : $"Baked the notes of {block}.");
        if (count > 0 && !detach) Say($"Baked {count} notes of {block}.");
    }

    /// <summary>Shows the track events of the MIDI file of a midi block, read-only (I14).</summary>
    /// <param name="block">The block.</param>
    public void OpenMidiEvents(string block)
    {
        string file = WrittenValue(block, "file");
        if (ProjectFileAccess.Resolve(ProjectRoot, file) is not { } full || !File.Exists(full))
        {
            Say($"{file} is not a MIDI file of the project.");
            return;
        }

        (IReadOnlyList<MidiEventLine>? lines, string? error) = MidiEventsWindow.Read(full);
        if (lines is null)
        {
            Say("The MIDI file cannot be read: " + error);
            return;
        }

        OpenEditor("midi-events\n" + block, () => new MidiEventsWindow(file, lines));
    }

    // I14: the menu of a midi block and a midi-clip
    private IEnumerable<(string Header, string Gesture, Action Run)> MidiItems(BlockNode block)
    {
        string name = block.Name;
        if (block.Type == "midi" && WrittenValue(name, "file").Length > 0)
        {
            yield return ("Edit MIDI variant…", string.Empty, () => _ = EditMidiVariantAsync(name));
            yield return ("Track events…", string.Empty, () => OpenMidiEvents(name));
        }

        if (block.Type == "midi" && WrittenValue(name, "source-file").Length > 0) yield return ("Use original MIDI", string.Empty, () => UseMidiVariant(name, false));
        if (block.Type == "midi" && WrittenValue(name, "variant-file").Length > 0) yield return ("Use edited MIDI variant", string.Empty, () => UseMidiVariant(name, true));
        if (block.Type == "midi-clip" && block.Parameters.Any(p => p.Name == "notes" && NotePipeline.IsPropertyExpression(p.Value)))
        {
            yield return ("Turn into plain notes", string.Empty, () => BakeNotes(name, true));
        }

        if (block.Type == "midi-clip") yield return ("Export to MIDI…", string.Empty, () => ExportMidi(name));
    }

    /// <summary>Gets or sets what asks where a MIDI file is saved (a test gives the answer).</summary>
    internal Func<string, string?>? AskMidiFile { get; set; }

    /// <summary>Writes the notes of a midi-clip in a MIDI file, from its own first bar.</summary>
    /// <param name="clip">The name of the clip.</param>
    internal void ExportMidi(string clip)
    {
        if (Parsed is not { } doc || doc.Blocks.FirstOrDefault(b => b.Name == clip) is not { } block) return;
        MidiLive.MadeNotes made = MidiLive.ClipOutNotes.Evaluate(editor.Text, session.Spec, session.NoteOptions());
        (MidiLive.MidiExportTrack? track, string? why) = MidiLive.MidiExport.OfClip(doc, clip, made.Notes);
        if (track is null)
        {
            StatusChanged?.Invoke("Not exported. " + why);
            return;
        }

        if ((AskMidiFile ?? SaveAs)(clip + ".mid") is not { } file) return;
        try
        {
            AtomicFile.WriteNew(file, MidiLive.MidiExport.Write([track], SongPlaces.From(doc.Project, SongPlaces.Origin(block))), overwrite: true);
            StatusChanged?.Invoke($"{track.Notes.Count} notes in {System.IO.Path.GetFileName(file)}.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SmfFormatException)
        {
            StatusChanged?.Invoke("Not exported: " + exception.Message);
        }

        string? SaveAs(string name)
        {
            Microsoft.Win32.SaveFileDialog dialog = new() { Title = "Export to MIDI", Filter = MidiLive.MidiExport.Filter, FileName = name };
            return dialog.ShowDialog(System.Windows.Window.GetWindow(this)) == true ? dialog.FileName : null;
        }
    }
}
