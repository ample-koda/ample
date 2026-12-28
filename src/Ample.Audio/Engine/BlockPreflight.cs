using Ample.Audio.Midi;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// What the build refuses for a block, found before anything is rendered, so that <c>ample check</c> and the editors say what the build would say. One entry for the hosts:
/// <see cref="Check"/> runs <see cref="DrumPreflight"/> and the checks of this class. A refusal that needs a file of the project (the MIDI file of a <c>midi</c> block and the
/// track it plays) is a diagnostic with the code the build gives (AMP5501, AMP5503, AMP5201 ...), on the line of the setting.
/// </summary>
public static partial class BlockPreflight
{
    /// <summary>Checks the blocks of a song against the files of the project.</summary>
    /// <param name="projectRoot">The project folder (null: nothing can be checked).</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="lines">The lines of the song text.</param>
    /// <param name="behind">The real project when <paramref name="projectRoot"/> is a proposal that holds only some of its files, or null; trackers look there too.</param>
    /// <param name="spec">The language data for a check: the sections, the drum grids, the text of a sequence and the curves are then read as the build reads them. Null for a
    /// build, which says these at the block that fails.</param>
    /// <param name="token">Ends the check with an <see cref="OperationCanceledException"/>.</param>
    /// <returns>The diagnostics (errors: the block would fail when it is built).</returns>
    public static IReadOnlyList<Diagnostic> Check(string? projectRoot, IReadOnlyList<BlockNode> blocks, IReadOnlyList<string> lines, string? behind = null,
        SpecData? spec = null, CancellationToken token = default)
    {
        List<Diagnostic> found = [.. DrumPreflight.Check(projectRoot, blocks, lines)];
        foreach (BlockNode block in blocks.Where(b => !b.Skipped)) CheckValues(projectRoot, block, lines, found);
        if (spec is not null) CheckReaders(projectRoot, blocks, spec, lines, found);
        token.ThrowIfCancellationRequested();
        if (projectRoot is null) return found;
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type is "opl" or "synth" or "sampler")) CheckSoundFiles(projectRoot, block, lines, found);
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "midi")) CheckMidi(projectRoot, block, lines, found);
        BuildFiles files = behind is null ? BuildFiles.Of(projectRoot, null) : BuildFiles.Layered(projectRoot, behind, null);
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "tracker")) TrackerPreflight.Check(files, block, lines, found, token);
        return found;
    }

    // the values the build reads with its own parsers (the same function, so the same words): a refusal is the diagnostic with the code of the build
    private static void CheckValues(string? root, BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        CheckDrumSong(block, lines, found);
        foreach (Parameter p in block.Parameters)
        {
            string value = p.Value.Trim().Trim('"').Trim();
            if (value.Length == 0) continue;
            try
            {
                if (p.Name == "engine" && EngineChoice.Applies(block.Type)) _ = EngineChoice.Parse(value, block.Type);
                else if (p.Name == "engine" && block.Type is "gm" or "midi-render") _ = MachineExactRenderer.IsFloat(block);
                else if (p.Name == "key" && block.Type == "autotune") Autotune.CheckKey(value);
                else if (p.Name == "map" && block.Type == "drum-voice" && !DrumNoteMap.TryParse(value, out _, out string? mapProblem)) throw new AmpleException("AMP5351", "The map " + mapProblem);
                else if (block.Type == "midi-clip" && ClipControlSyntax.Problem(p.Name, value) is { } problem)
                {
                    found.Add(At(p, lines, "AMP5506", problem, "Write a number in the range, or a curve."));
                }
                else if (block.Type == "midi-clip" && p.Name == "loop" && !ClipLoop.TryParse(value, out _))
                {
                    found.Add(At(p, lines, "AMP5507", "The loop of a midi-clip is off, on, a number of times or until a bar.", "Write off, on, 2 or until 8."));
                }
                else if (p.Name == "lanes" && block.Type == "sequencer") CheckLanes(root, block, value);
                // the mix of an effect reads a curve in whole bars (Effect.MixCurve); other parameters read curves in their own way (fine bars), so only this one is checked here
                else if (p.Name == "mix" && Automation.Is(value) && !Fades.Is(value) && !ControlBinding.Is(value)) _ = Automation.Parse(UnitValues.Normalize(value, "%"), 100);
            }
            catch (AmpleException ex)
            {
                found.Add(At(p, lines, ex.DiagnosticCode, ex.Message, "The build refuses this value too."));
            }
        }
    }

    // the named patterns and the song of a drums, drum-voice or guitar block, read by the build's own reader (the names a song may use are the ones of patterns, pattern and the built-in ones)
    private static void CheckDrumSong(BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        if (block.Type is not ("drums" or "drum-voice" or "guitar")) return;
        Parameter? patterns = block.Parameters.FirstOrDefault(p => p.Name == "patterns"), song = block.Parameters.FirstOrDefault(p => p.Name == "song");
        if (patterns is null && song is null) return;
        try
        {
            _ = DrumSong.Parse(patterns?.Value ?? string.Empty, song?.Value ?? string.Empty, block.Type == "guitar" ? [] : ["beat-A", "beat-B"]);
        }
        catch (AmpleException ex)
        {
            bool aboutSong = song is not null && (ex.Message.StartsWith("The song", StringComparison.Ordinal) || ex.Message.StartsWith("The repeat", StringComparison.Ordinal));
            found.Add(At(aboutSong ? song! : patterns ?? song!, lines, ex.DiagnosticCode, ex.Message, "patterns: name=voice:grid voice:grid / name=...; song: those names, pattern, beat-A, beat-B."));
        }
    }

    // the lanes name channels of the sequence the block plays: its own text, or the file when the project has it
    private static void CheckLanes(string? root, BlockNode block, string value)
    {
        string text = block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value ?? string.Empty;
        string file = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        if (text.Trim().Length == 0)
        {
            if (root is null || file.Length == 0) return;
            string path = EngineFiles.Resolve(root, file);
            if (!File.Exists(path) || new FileInfo(path).Length > 4_000_000) return;
            text = File.ReadAllText(path);
        }

        _ = SequenceFile.Parse(text).ParseLanes(value);
    }

    // the instrument file of an opl block and the Scala file of a tuning, read as the build reads them
    private static void CheckSoundFiles(string root, BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        Parameter? file = block.Type == "opl" ? block.Parameters.LastOrDefault(p => p.Name == "file") : null;
        Parameter? tuning = block.Sections.LastOrDefault(s => s.Kind == "voice")?.Parameters.LastOrDefault(p => p.Name == "tuning");
        void Try(Parameter? p, Action<string> read)
        {
            string value = p is null ? string.Empty : Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();
            if (p is null || value.Length == 0) return;
            try
            {
                read(value);
            }
            catch (AmpleException ex)
            {
                found.Add(At(p, lines, ex.DiagnosticCode, ex.Message, "The build refuses this file too."));
            }
        }

        Try(file, name => _ = OplPresets.FromHex(name) ?? OplRenderer.ReadFile(root, block.Name, name));
        Try(tuning, name => _ = Ample.Audio.Voice.VoiceTuning.Load(root, block.Name, name, 60));
    }

    // the same rules as MidiRenderer.ReadSource and MidiRenderer.Tracks: the file is inside the project and a MIDI file, and the track is all or one of the tracks it has
    private static void CheckMidi(string root, BlockNode block, IReadOnlyList<string> lines, List<Diagnostic> found)
    {
        Parameter? file = block.Parameters.FirstOrDefault(p => p.Name == "file");
        string value = file?.Value.Trim().Trim('"') ?? string.Empty;
        if (file is null || value.Length == 0) return;   // no file: the build says so (AMP5501), and the block may take its notes from elsewhere
        SmfFile parsed;
        try
        {
            string path = EngineFiles.Resolve(root, value);
            FileInfo info = new(path);
            if (!info.Exists || info.Length > SmfLimits.Standard.MaxFileBytes)
            {
                found.Add(At(file, lines, "AMP5501", "The MIDI file is missing or exceeds the supported size limit.", "Choose a .mid file of the project."));
                return;
            }

            parsed = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(path), SmfLimits.Standard);
        }
        catch (AmpleException ex)
        {
            found.Add(At(file, lines, ex.DiagnosticCode, ex.Message, "Choose a .mid file of the project."));
            return;
        }
        catch (SmfFormatException ex)
        {
            found.Add(At(file, lines, "AMP5501", ex.Message, "Choose a valid .mid file of the project."));
            return;
        }
        catch (IOException)
        {
            found.Add(At(file, lines, "AMP5501", "The MIDI file cannot be read.", "Choose a .mid file of the project."));
            return;
        }

        if (block.Parameters.FirstOrDefault(p => p.Name == "track") is not { } track) return;
        string selected = track.Value.Trim().Trim('"');
        if (selected.Length == 0 || selected == "all") return;
        if (!int.TryParse(selected, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int index) || index >= parsed.Tracks.Count)
        {
            string tracks = parsed.Tracks.Count == 1 ? "1 track (0)" : $"{parsed.Tracks.Count} tracks (0 to {parsed.Tracks.Count - 1})";
            found.Add(At(track, lines, "AMP5503", $"The MIDI track selector must be 'all' or a zero-based track number: this file has {tracks}.", "Write track all, or a number from 0."));
        }
    }

    private static Diagnostic At(Parameter parameter, IReadOnlyList<string> lines, string code, string message, string hint)
    {
        string raw = parameter.Line < lines.Count ? lines[parameter.Line] : string.Empty;
        string shown = parameter.Value.Trim().Trim('"');
        int col = Math.Max(0, shown.Length > 0 ? raw.LastIndexOf(shown, StringComparison.Ordinal) : 0);
        return new Diagnostic(code, Severity.Error, parameter.Line + 1, col + 1, col + 1 + Math.Max(1, shown.Length), message, hint, null, null);
    }
}
