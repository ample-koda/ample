using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// What a drums block asks of its kit, checked before anything is rendered: a voice in a pattern (kick, snare, tom ...) that the kit has no sample for. At render time that is AMP5350
/// and the block fails; here it is a diagnostic on the line of the pattern, so the editors, the checks of an assistant and the build check of an accepted proposal all see it first.
/// </summary>
public static partial class DrumPreflight
{
    /// <summary>The code of the diagnostic.</summary>
    public const string Code = "AMP2088";

    /// <summary>The code of the warning for a kit that cannot be found.</summary>
    public const string MissingKitCode = "AMP1129";

    [GeneratedRegex(@"(?<![\w-])([A-Za-z][\w-]*):(?=[xXo.1-9@fr])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Lane();

    [GeneratedRegex(@"(?<![\w-])([A-Za-z][\w-]*)\s*=", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex MappedVoice();

    /// <summary>The voices of a .ampledrum file used as a kit, or null when it cannot be read.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="path">The project path of the file.</param>
    /// <returns>The names.</returns>
    private static HashSet<string>? FileVoices(string projectRoot, string path)
    {
        try
        {
            string full = EngineFiles.Resolve(projectRoot, path);
            if (!File.Exists(full) || new FileInfo(full).Length > DrumVoiceFile.MaxBytes) return null;
            (IReadOnlyList<SectionNode> read, IReadOnlyList<string> problems) = DrumVoiceFile.Read(File.ReadAllText(full));
            return problems.Count == 0 ? new HashSet<string>(read.Where(s => s.Label is not null).Select(s => s.Label!), StringComparer.OrdinalIgnoreCase) : null;
        }
        catch (Ample.Core.Abstractions.AmpleException)
        {
            return null;   // the build says why the file cannot be read
        }
    }

    /// <summary>The names of the voices a sample folder offers (the base names of its WAV files: kick_v2 and kick_l2 are kick), or null when that cannot be told (no folder, an SFZ set).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="folder">The folder as the block names it.</param>
    /// <returns>The voices.</returns>
    public static IReadOnlySet<string>? VoicesOf(string projectRoot, string folder)
    {
        if (DrumVoiceFile.IsPath(folder))
        {
            return FileVoices(projectRoot, folder);   // a .ampledrum file: its voices
        }

        if (string.IsNullOrWhiteSpace(folder) || SampleSet.IsSfz(folder))
        {
            return null;
        }

        try
        {
            string full = SampleSet.ResolveFolder(projectRoot, null, folder);
            if (!Directory.Exists(full) || Directory.EnumerateFiles(full, "*.sfz").Any())
            {
                return null;
            }

            HashSet<string> voices = new(StringComparer.OrdinalIgnoreCase);
            foreach (string file in EngineFiles.FilesIn(full, "*.wav"))
            {
                voices.Add(SampleName.Parse(Path.GetFileNameWithoutExtension(file)).Base);
            }

            return voices.Count == 0 ? null : voices;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The kit of a block that starts from voices of other blocks and files: a loop or a chain that is too long is an error on its line; a drum-voice kit not found is a warning.</summary>
    private static List<Diagnostic> KitChain(string? projectRoot, BlockNode block, IReadOnlyDictionary<string, BlockNode> voiceBlocks, IReadOnlyList<string> lines)
    {
        List<Diagnostic> found = [];
        string kit = DrumKitSources.KitOf(block);
        if (kit.Length == 0 || (block.Type == "drums" && !DrumKitSources.IsSynth(kit)) || Param(block, "kit") is not { } written) return found;
        string raw = written.Line < lines.Count ? lines[written.Line] : string.Empty;
        int at = Math.Max(0, raw.IndexOf(kit, StringComparison.Ordinal));
        try
        {
            _ = DrumKitSources.VoicesOf(kit, projectRoot, voiceBlocks, block.Name);
            if (block.Type == "drum-voice" && !DrumKitSources.IsVoiceSource(kit))
            {
                found.Add(new Diagnostic("AMP1132", Severity.Error, written.Line + 1, at + 1, at + 1 + kit.Length,
                    $"The kit \"{kit}\" is not made of voices.", "Use a built-in kit, a .ampledrum file or synth:<drum-voice block>.", null, null));
            }
            else if (block.Type == "drum-voice" && !DrumKitSources.Exists(kit, projectRoot, voiceBlocks))
            {
                found.Add(new Diagnostic(MissingKitCode, Severity.Warning, written.Line + 1, at + 1, at + 1 + kit.Length,
                    $"The kit \"{kit}\" is not found; its voices are left out.", "Check the block name or the file.", null, null));
            }
        }
        catch (AmpleException ex) when (ex.DiagnosticCode is DrumKitSources.CycleCode or DrumKitSources.DepthCode)
        {
            string code = ex.DiagnosticCode == DrumKitSources.CycleCode ? "AMP1130" : "AMP1131";
            found.Add(new Diagnostic(code, Severity.Error, written.Line + 1, at + 1, at + 1 + kit.Length, ex.Message, "Let a kit start from another one only once along the chain.", null, null));
        }
        catch (AmpleException)
        {
            // a file that cannot be read: the build says why
        }

        return found;
    }

    /// <summary>The folders of the map and the fallback of a block that cannot be found: a warning on their line, the lanes that need them play silence.</summary>
    private static List<Diagnostic> MissingFolders(string? projectRoot, BlockNode block, IReadOnlyList<string> lines, IReadOnlyDictionary<string, BlockNode> voiceBlocks)
    {
        List<Diagnostic> found = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string name in new[] { "map", "fallback" })
        {
            if (Param(block, name) is not { } parameter) continue;
            string value = parameter.Value.Trim().Trim('"');
            IEnumerable<string> folders;
            try
            {
                folders = name == "map" ? SampledInstruments.ParseVoiceMap(value).Values.Select(m => m.Folder) : [value];
            }
            catch (AmpleException)
            {
                continue;   // a map the build cannot read is its own error
            }

            foreach (string folder in folders.Where(f => f.Length > 0))
            {
                if (SampleSet.IsFound(projectRoot, null, folder, voiceBlocks) || !seen.Add(folder)) continue;
                string raw = parameter.Line < lines.Count ? lines[parameter.Line] : string.Empty;
                int at = Math.Max(0, raw.IndexOf(folder, StringComparison.Ordinal));
                string why = folder.StartsWith("pack:", StringComparison.Ordinal) ? "the pack is not installed"
                    : projectRoot is null ? "there is no project to look in" : "the folder is not there or holds no WAV files";
                found.Add(new Diagnostic(MissingKitCode, Severity.Warning, parameter.Line + 1, at + 1, at + 1 + folder.Length,
                    $"The folder \"{folder}\" is not found ({why}); the lanes that need it play silence.",
                    "Check the folder or pack, or use a built-in kit: ample-circuit, 808, 909, chip.", null, null));
            }
        }

        return found;
    }

    /// <summary>Finds the voices of the patterns of the drums blocks that their kit does not have.</summary>
    /// <param name="projectRoot">The project folder (null: nothing can be checked).</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="lines">The lines of the song text.</param>
    /// <returns>The diagnostics (errors: the block would fail when it is built).</returns>
    public static IReadOnlyList<Diagnostic> Check(string? projectRoot, IReadOnlyList<BlockNode> blocks, IReadOnlyList<string> lines)
    {
        List<Diagnostic> found = [];
        IReadOnlyDictionary<string, BlockNode> voiceBlocks = DrumKitSources.VoiceBlocks(blocks);
        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type is "drums" or "drum-voice"))
        {
            found.AddRange(KitChain(projectRoot, block, voiceBlocks, lines));
        }

        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "drums"))
        {
            if (DrumKits.MissingKit(block, projectRoot, null, voiceBlocks) is not { } missing) continue;
            Parameter written = block.Parameters.Last(p => p.Name == "kit");
            string raw = written.Line < lines.Count ? lines[written.Line] : string.Empty;
            int at = Math.Max(0, raw.IndexOf(missing, StringComparison.Ordinal));
            string why = DrumKitSources.IsSynth(missing) ? "there is no such drum-voice block or file"
                : missing.StartsWith("pack:", StringComparison.Ordinal) ? "the pack is not installed"
                : missing.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase) ? (projectRoot is null ? "there is no project to look in" : "the file is not there")
                : projectRoot is null ? "there is no project to look in" : missing.Contains('/', StringComparison.Ordinal) ? "the folder is not there or holds no WAV files" : "it is not a kit";
            found.Add(new Diagnostic(MissingKitCode, Severity.Warning, written.Line + 1, at + 1, at + 1 + missing.Length,
                $"The kit \"{missing}\" is not found ({why}); the block plays silence.",
                "Check the folder or pack, or use a built-in kit: ample-circuit, 808, 909, chip.", null, null));
        }

        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "drums"))
        {
            found.AddRange(MissingFolders(projectRoot, block, lines, voiceBlocks));
        }

        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type is "drums" or "drum-voice"))
        {
            found.AddRange(KitChoices(block, lines));
        }

        if (projectRoot is null)
        {
            return found;
        }

        foreach (BlockNode block in blocks.Where(b => !b.Skipped && b.Type == "drums"))
        {
            string kit = Param(block, "kit")?.Value.Trim().Trim('"') ?? string.Empty;
            IReadOnlySet<string>? voices = VoicesOf(projectRoot, kit);
            if (voices is null)
            {
                continue;
            }

            string fallback = Param(block, "fallback")?.Value.Trim().Trim('"') ?? string.Empty;
            IReadOnlySet<string>? fallbackVoices = fallback.Length > 0 ? VoicesOf(projectRoot, fallback) : null;
            // a built-in kit gives every lane a voice; a fallback that is not found plays silence for them (AMP1129 says so)
            bool fallbackBuiltIn = DrumKits.IsVoiceKit(fallback) || DrumKitSources.IsSynth(fallback)
                || (fallback.Length > 0 && !SampleSet.IsFound(projectRoot, null, fallback, voiceBlocks));
            HashSet<string> mapped = new(StringComparer.OrdinalIgnoreCase);
            if (Param(block, "map") is { } map)
            {
                foreach (Match m in MappedVoice().Matches(map.Value))
                {
                    mapped.Add(m.Groups[1].Value);
                }
            }

            // a voice section with a source gives its lane a sound
            foreach (SectionNode section in block.Sections.Where(s => s.Kind == "voice" && s.Label is not null && s.Parameters.Any(p => p.Name == "source")))
            {
                mapped.Add(section.Label!);
            }

            foreach (string name in new[] { "pattern", "patterns" })
            {
                if (Param(block, name) is not { } parameter)
                {
                    continue;
                }

                HashSet<string> reported = new(StringComparer.OrdinalIgnoreCase);
                foreach (Match lane in Lane().Matches(parameter.Value))
                {
                    string voice = lane.Groups[1].Value;
                    if (voices.Contains(voice) || mapped.Contains(voice) || fallbackBuiltIn || (fallbackVoices?.Contains(voice) ?? false) || !reported.Add(voice))
                    {
                        continue;
                    }

                    (int line, int col) = Place(parameter, lane.Groups[1].Index, lines);
                    string has = string.Join(", ", voices.Order(StringComparer.OrdinalIgnoreCase));
                    found.Add(new Diagnostic(Code, Severity.Error, line + 1, col + 1, col + 1 + voice.Length,
                        $"The kit \"{kit}\" has no sample for \"{voice}\". It has: {has}.",
                        "Use one of those voices, map this voice to a sample of another kit (map " + voice + "=other-kit/" + voice + "), or give the block a fallback kit that has it. Otherwise the block fails when it is built.",
                        null, null));
                }
            }

            // NT12: a voice line (ghosts = snare | strength(2)) plays the voice of its name
            foreach (Parameter line in block.Parameters.Where(p => DrumHelpers.IsVoiceLine(p.Value)))
            {
                string voice = line.Name;
                if (voices.Contains(voice) || mapped.Contains(voice) || fallbackBuiltIn || (fallbackVoices?.Contains(voice) ?? false))
                {
                    continue;
                }

                string raw = line.Line < lines.Count ? lines[line.Line] : string.Empty;
                int col = Math.Max(0, raw.IndexOf(voice, StringComparison.Ordinal));
                string has = string.Join(", ", voices.Order(StringComparer.OrdinalIgnoreCase));
                found.Add(new Diagnostic(Code, Severity.Error, line.Line + 1, col + 1, col + 1 + voice.Length,
                    $"The kit \"{kit}\" has no sample for \"{voice}\". It has: {has}.",
                    "Name the voice line after a voice of the kit, map this voice to a sample of another kit, or give the block a fallback kit that has it.",
                    null, null));
            }
        }

        return found;
    }

    private static Parameter? Param(BlockNode block, string name) => block.Parameters.FirstOrDefault(p => p.Name == name);

    /// <summary>
    /// A name, version or voice that a built-in kit does not know (<c>kit chip modern</c>, <c>kit 808 { version 7 }</c>), in kit, fallback and the folders of map:
    /// a warning (AMP1149) that names the known ones; the kit plays the default.
    /// </summary>
    private static List<Diagnostic> KitChoices(BlockNode block, IReadOnlyList<string> lines)
    {
        List<Diagnostic> found = [];
        int ample = AmpleVersions.OfBlock(block, AmpleVersions.OfLines(lines)) < KitDefaults.BalancedFrom ? DrumKitCatalog.AsWrittenUpTo : AmpleVersions.Current;   // what it plays instead
        foreach (Parameter parameter in block.Parameters.Where(p => p.Name == "kit" || (block.Type == "drums" && p.Name is "fallback" or "map")))
        {
            string value = parameter.Value.Trim().Trim('"');
            IEnumerable<string> kits = [value];
            if (parameter.Name == "map")
            {
                try
                {
                    kits = SampledInstruments.ParseVoiceMap(value).Values.Select(m => m.Folder);
                }
                catch (AmpleException)
                {
                    continue;   // a map the build cannot read is its own error
                }
            }

            foreach (string kit in kits.Where(DrumKits.IsVoiceKit).Distinct(StringComparer.Ordinal))
            {
                string raw = parameter.Line < lines.Count ? lines[parameter.Line] : string.Empty;
                int at = Math.Max(0, raw.IndexOf(kit, StringComparison.Ordinal));
                foreach (string warning in DrumKitCatalog.Reference(kit, ample)!.Warnings)
                {
                    found.Add(new Diagnostic(DrumKitCatalog.UnknownChoiceCode, Severity.Warning, parameter.Line + 1, at + 1, at + 1 + kit.Length,
                        warning[(DrumKitCatalog.UnknownChoiceCode.Length + 2)..], "Write a name and a version the kit has, or leave them out.", null, null));
                }
            }
        }

        return found;
    }

    /// <summary>The line and column (0-based) of an offset inside the value of a parameter (a value that spans several lines is counted by its own breaks).</summary>
    internal static (int Line, int Col) Place(Parameter parameter, int offset, IReadOnlyList<string> lines)
    {
        string before = parameter.Value[..Math.Min(offset, parameter.Value.Length)];
        int breaks = before.Count(c => c == '\n');
        if (breaks > 0) return (parameter.Line + breaks, offset - before.LastIndexOf('\n') - 1);
        string raw = parameter.Line < lines.Count ? lines[parameter.Line] : string.Empty;
        int at = parameter.ValueColumn > 0 ? parameter.ValueColumn : raw.IndexOf(parameter.Value, Math.Max(0, raw.IndexOf(parameter.Name, StringComparison.Ordinal)) + parameter.Name.Length, StringComparison.Ordinal);
        return (parameter.Line, Math.Max(0, at) + offset);
    }
}
