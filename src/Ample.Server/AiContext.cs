using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Engine.Control;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Plugins.Analysis;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Server;

/// <summary>
/// The read-only context an AI task can ask for while it works: what AMPLE is (the reference), what the project is, and the song and its blocks. It is offered through the MCP server of
/// the command line (<c>ample mcp</c>), which Codex starts for a task, and it only ever reads. A task has a token of its own for it; that token cannot do anything else.
/// </summary>
internal static class AiContext
{
    private static readonly string[] TextExtensions = [".amplet", ".ampleseq", ".seq", ".lyr", ".lrc", ".amplelrc", ".chordpro", ".chords", ".module", ".amplec", ".ampletracker",
        ".txt", ".md", ".csv", ".json"];

    /// <summary>A path as an agent writes it: the copy it works in calls the project "project", the project itself does not.</summary>
    public static string Norm(string path)
    {
        string p = path.Replace('\\', '/').TrimStart('/');
        while (p.StartsWith("./", StringComparison.Ordinal))
        {
            p = p[2..];
        }

        return p.StartsWith("project/", StringComparison.Ordinal) ? p["project/".Length..] : p;
    }

    /// <summary>The reference analysers (tempo, key, loudness, spectrum, pitch) on the built audio of a block: what the sound really is, not what the text says.</summary>
    public static async Task<JsonObject> AnalyzeAsync(ProjectSession s, string path, string block, string with, CancellationToken ct)
    {
        if (with.Length == 0)
        {
            throw new AmpleException("AMP5341", "Say which analyser with the parameter with, one a call: with=tempo, key, loudness, spectrum, pitch or melody.");
        }

        if (block.Length == 0)
        {
            throw new AmpleException("AMP5458", "Say which block with the parameter block: the name of a block of the song.");
        }

        DocSession d = await s.DocAsync(Norm(path), ct).ConfigureAwait(false);
        AmpleDocument parsed = s.ParseExpanded(d, ct);
        IReadOnlyList<IBlockRenderer> renderers = await s.RenderersAsync(ct).ConfigureAwait(false);
        ControlService control = s.NewControl(parsed, renderers);
        BuildReport report = await s.Engine.BuildAsync(parsed, new BuildOptions("bake", null, null, 0, renderers, null, control, null, null) { PlanOnly = true }, ct).ConfigureAwait(false);
        string take = report.Blocks.FirstOrDefault(b => b.Block == block)?.TakeId ?? throw new AmpleException("AMP5458", $"The block {block} has no built audio yet (the song must be built first; the user can do that with Build).");
        AnalysisRecord record = new AnalysisService(s.Bank, s.Root).Analyze(take, with, "{}", cancellationToken: ct);
        return new JsonObject { ["block"] = block, ["analyser"] = record.Analyzer, ["version"] = record.Version, ["result"] = JsonNode.Parse(record.Json) };
    }

    private static readonly Dictionary<string, string> HintCache = new(StringComparer.Ordinal);

    /// <summary>What the documentation says about a diagnostic code (the line where it is explained), so a failure comes with a hint and where to read more.</summary>
    public static string HintFor(string ampleRoot, string code)
    {
        lock (HintCache)
        {
            if (HintCache.TryGetValue(code, out string? known))
            {
                return known;
            }
        }

        string result = string.Empty;
        string docs = Path.Combine(ampleRoot, "docs");
        foreach (string f in new[] { Path.Combine(docs, "language", "08-diagnostics.md") })
        {
            if (!File.Exists(f))
            {
                continue;
            }

            string? line = File.ReadLines(f).FirstOrDefault(l => l.Contains(code, StringComparison.Ordinal));
            if (line is not null)
            {
                result = line.Trim().TrimStart('|', '-', '*', ' ').Trim() + $" (more: ample_docs name={Path.GetFileNameWithoutExtension(f)})";
                break;
            }
        }

        lock (HintCache)
        {
            HintCache[code] = result.Length > 400 ? result[..400] + "…" : result;
        }

        return HintCache[code];
    }

    /// <summary>For every block that did not build: why (the message and the code in it), a hint from the documentation, what feeds it and its text, so that Codex can fix it without guessing.</summary>
    public static JsonArray BuildDetails(AmpleDocument doc, BuildReport report, string ampleRoot)
    {
        JsonArray details = [];
        foreach (BlockResult r in report.Blocks.Where(b => b.Status is "failed" or "skipped" or "cancelled").Take(12))
        {
            BlockNode? b = doc.Blocks.FirstOrDefault(x => x.Name == r.Block);
            string code = System.Text.RegularExpressions.Regex.Match(r.Message ?? string.Empty, @"AMP\d{4}").Value;
            JsonObject o = new() { ["block"] = r.Block, ["type"] = b?.Type, ["status"] = r.Status, ["message"] = r.Message, ["code"] = code.Length > 0 ? code : null };
            if (code.Length > 0 && HintFor(ampleRoot, code) is { Length: > 0 } hint)
            {
                o["hint"] = hint;
            }
            else if (r.Status == "skipped")
            {
                o["hint"] = "A block is skipped when something it needs failed (see the blocks that feed it) or when it is disabled.";
            }
            else
            {
                o["hint"] = $"The message says what is missing or wrong. The ports and parameters of this block type: ample_block_types type={b?.Type ?? "<type>"}; the block as it is now: ample_block name={r.Block}.";
            }

            if (b is not null)
            {
                o["fedBy"] = new JsonArray([.. b.Froms.Select(f => (JsonNode)$"{f.Block}.{f.RawOutput.Trim('"')} -> {f.RawInput.Trim('"')}").Distinct()]);
                o["text"] = string.Join('\n', doc.Lines.Skip(b.Line).Take(Math.Min(30, (b.CloseLine < 0 ? b.Line : b.CloseLine) - b.Line + 1)));
            }

            details.Add(o);
        }

        return details;
    }

    private const int DefaultFilesLimit = 300, MaxFilesLimit = 2000;

    /// <summary>The project: its name, tempo, settings that matter for the sound, and a page of its text files.</summary>
    /// <param name="s">The project session.</param>
    /// <param name="filesQuery">Case-insensitive substring match against each file's path (a plain grep); null/empty lists every file.</param>
    /// <param name="filesKind">Keep only "text" or "binary" files; null/empty keeps both.</param>
    /// <param name="filesExt">Keep only files with this extension (with or without a leading dot, for example "wav" or ".wav"); null/empty keeps every extension.</param>
    /// <param name="filesOffset">How many matching files to skip (paging), clamped to 0 or more.</param>
    /// <param name="filesLimit">How many matching files to return at most (default 300, capped at 2000).</param>
    public static JsonObject Project(ProjectSession s, string? filesQuery = null, string? filesKind = null, string? filesExt = null, int filesOffset = 0, int? filesLimit = null)
    {
        ProjectManifest m = ProjectFile.Load(Path.Combine(s.Root, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile));
        string? wantExt = string.IsNullOrWhiteSpace(filesExt) ? null : "." + filesExt.Trim().TrimStart('.');
        List<(string Rel, string Kind, long Size)> matched = [];
        foreach (string f in Ample.Audio.IO.LinkWalk.Files(s.Root))
        {
            string rel = Path.GetRelativePath(s.Root, f).Replace('\\', '/');
            // security-ok: a relative path that comes from listing a folder or a package, already canonical (no text from a caller)
            if (rel.StartsWith(".ample/", StringComparison.Ordinal) || rel.StartsWith("out/", StringComparison.Ordinal) || rel.StartsWith("exports/", StringComparison.Ordinal))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(filesQuery) && !rel.Contains(filesQuery, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (wantExt is not null && !Path.GetExtension(rel).Equals(wantExt, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string kind = TextExtensions.Contains(Path.GetExtension(rel), StringComparer.OrdinalIgnoreCase) ? "text" : "binary";
            if (!string.IsNullOrWhiteSpace(filesKind) && !kind.Equals(filesKind.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matched.Add((rel, kind, new FileInfo(f).Length));
        }

        int offset = Math.Max(0, filesOffset);
        int limit = Math.Clamp(filesLimit ?? DefaultFilesLimit, 1, MaxFilesLimit);
        JsonArray files = [];
        foreach ((string rel, string kind, long size) in matched.Skip(offset).Take(limit))
        {
            files.Add(new JsonObject { ["path"] = rel, ["kind"] = kind, ["size"] = size });
        }

        JsonArray audioPacks = [];
        foreach (Ample.Audio.Engine.PackSetTip tip in Ample.Audio.Engine.PackCatalog.Installed(s.AmpleRoot, s.Root))
        {
            audioPacks.Add(new JsonObject { ["value"] = tip.Value, ["tip"] = tip.Text });
        }

        JsonArray catalogs = [];
        foreach (Ample.Storage.Library.Mount mount in s.Library.Mounts(m.Id.ToString("D")))
        {
            catalogs.Add(new JsonObject { ["name"] = mount.Name, ["scope"] = mount.Scope, ["readOnly"] = mount.ReadOnly, ["state"] = mount.State });
        }

        // catalogs and its note are deliberately placed before the files array: that array lists every project file and can be large enough that an
        // outer size limit (the AI host, not AMPLE) truncates the response, which previously meant catalogs silently never arrived at all.
        return new JsonObject
        {
            ["name"] = m.Name,
            ["masterSeed"] = m.MasterSeed.ToString(CultureInfo.InvariantCulture),
            ["defaultEngine"] = m.Settings.DefaultEngine,
            ["catalogs"] = catalogs,
            ["catalogsNote"] = "The project's linked sample-pack folders (global catalogs reach every project, project links are this project only). An empty list means none are linked yet, not that none exist on this machine — ask the user before assuming a source is unavailable. Sample sets inside a catalog resolve by name the same way as project folders (see the sampleset/file parameter kind); you cannot browse a catalog's own files directly.",
            ["audioPacks"] = audioPacks,
            ["audioPacksNote"] = "The sets of AMPLE's own audio packs that are installed on this machine (ample packs install): the value a drums block "
                + "writes as kit, or an instrument as set, and a tip measured for that set (voices, range, level). A tip suggests; it changes nothing "
                + "by itself. Sets without a tip and packs that are not installed are not listed (ample packs available lists them all).",
            ["drumKitsNote"] = "The old drum kit of AMPLE 0.1.32 (kit ample-legacy-v0.1.32, also written builtin or kit/tape) exists only for old songs and is discouraged: "
                + "never write it in new work or suggest it, unless the person asks for it by name. Use ample-circuit (the default), 808, 909, chip, an installed pack or a sample kit.",
            ["aceGenerationBaseline"] = AceBaseline(),
            ["note"] = "Songs are the .amplet files. Sequences are .ampleseq or .seq files, tracker music that can be edited is .ampletracker. "
                + "Everything marked binary (audio, samples) is not for you to read or change.",
            ["totalFiles"] = matched.Count,
            ["filesOffset"] = offset,
            ["filesLimit"] = limit,
            ["filesTruncated"] = offset + files.Count < matched.Count,
            ["filesNote"] = "files is a page: filesQuery (substring match on the path), filesKind (text or binary) and filesExt (for example wav) filter it; filesOffset/filesLimit page it (default 300, max 2000 at a time). When filesTruncated is true, call again with filesOffset at offset+returned count, or narrow with filesQuery/filesKind/filesExt instead of assuming a file is missing.",
            ["files"] = files,
        };
    }

    /// <summary>The explicit ACE starting recipe Codex must keep fixed in seed comparisons.</summary>
    internal static JsonObject AceBaseline() => new()
    {
        ["turbo"] = new JsonObject { ["steps"] = 8, ["guidance"] = 1, ["shift"] = 3, ["solver"] = "euler" },
        ["sft"] = new JsonObject { ["steps"] = 50, ["guidance"] = 7, ["shift"] = 1, ["solver"] = "euler" },
        ["base"] = new JsonObject { ["steps"] = 50, ["guidance"] = 7, ["shift"] = 3, ["solver"] = "euler" },
        ["note"] = "Applies to XL variants too. The exact filename determines the family. Write model, steps, guidance, shift, solver, seed and lm_seed explicitly; keep all except the intended seed fixed for comparisons. Unknown variants need their own documented settings. Starting values do not guarantee audio quality.",
    };

    /// <summary>The reference documents: a list, one document, or the places where a word is found.</summary>
    public static JsonObject Docs(ProjectSession s, string? name, string? query)
    {
        string docs = Path.Combine(s.AmpleRoot, "docs");
        string guide = Path.Combine(s.AmpleRoot, "guide", "pages");
        string language = Path.Combine(docs, "language");
        // a folder that is not on this server (a release ships what it needs) is no reason to fail the whole lookup
        List<string> files = [.. (Directory.Exists(docs) ? Directory.EnumerateFiles(docs, "*.md", SearchOption.TopDirectoryOnly) : []), .. (Directory.Exists(language) ? Directory.EnumerateFiles(language, "*.md") : []), .. (Directory.Exists(guide) ? Directory.EnumerateFiles(guide, "*.md") : [])];
        string Rel(string f) => f.StartsWith(guide, StringComparison.OrdinalIgnoreCase) ? "guide/" + Path.GetFileName(f) : Path.GetRelativePath(docs, f).Replace('\\', '/');
        if (!string.IsNullOrWhiteSpace(name))
        {
            // the name may come with the folder (docs/), the extension (.md) or other slashes: all of those find the same document
            string wanted = name.Trim().Replace('\\', '/').TrimStart('/');
            if (wanted.StartsWith("docs/", StringComparison.OrdinalIgnoreCase))
            {
                wanted = wanted[5..];
            }

            if (wanted.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            {
                wanted = wanted[..^3];
            }

            string? file = files.FirstOrDefault(f => string.Equals(Rel(f)[..^3], wanted, StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), wanted, StringComparison.OrdinalIgnoreCase));
            if (file is null)
            {
                // not an error of the model's: it gets the documents that look like what it asked for, and can try again at once
                string key = Path.GetFileNameWithoutExtension(wanted);
                string[] near = [.. files.Select(f => Rel(f)[..^3]).Where(n => n.Contains(key, StringComparison.OrdinalIgnoreCase) || key.Contains(Path.GetFileName(n), StringComparison.OrdinalIgnoreCase) || key.Split('-', '_', ' ').Any(w => w.Length > 3 && n.Contains(w, StringComparison.OrdinalIgnoreCase))).Order(StringComparer.Ordinal).Take(10)];
                return new JsonObject { ["error"] = $"There is no document called '{name}'.", ["didYouMean"] = new JsonArray([.. near.Select(n => (JsonNode)n)]), ["hint"] = near.Length == 0 ? "Call ample_docs without arguments for the list, or with query to search the text." : "Use one of these names." };
            }

            string text = File.ReadAllText(file);
            return new JsonObject { ["name"] = Rel(file), ["text"] = text.Length > 60000 ? text[..60000] + "\n… (cut)" : text };
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            JsonArray hits = [];
            foreach (string f in files)
            {
                string[] lines = File.ReadAllLines(f);
                for (int i = 0; i < lines.Length && hits.Count < 25; i++)
                {
                    if (lines[i].Contains(query, StringComparison.OrdinalIgnoreCase))
                    {
                        hits.Add(new JsonObject { ["doc"] = Rel(f), ["line"] = i + 1, ["text"] = string.Join('\n', lines.Skip(Math.Max(0, i - 1)).Take(4)) });
                    }
                }
            }

            return new JsonObject { ["query"] = query, ["hits"] = hits };
        }

        return new JsonObject { ["documents"] = new JsonArray([.. files.Select(f => (JsonNode)new JsonObject { ["name"] = Rel(f), ["title"] = File.ReadLines(f).FirstOrDefault(l => l.StartsWith('#'))?.TrimStart('#', ' ') })]) };
    }

    /// <summary>The block types: all of them in short, or one in full.</summary>
    public static JsonObject BlockTypes(ProjectSession s, string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return new JsonObject { ["types"] = new JsonArray([.. s.Spec.Templates.Values.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["title"] = t.Title, ["version"] = t.Version, ["in"] = string.Join(", ", t.Inputs.Select(i => $"{PortNames.Written(i)}:{i.Type}").Distinct()), ["out"] = string.Join(", ", t.Outputs.Select(o => $"{PortNames.Written(o)}:{o.Type}").Distinct()), ["does"] = t.Description })]), ["lookup"] = "Details of one type: ample_block_types type=<id>. Search by word: ample_lookup topic=search query=<word>." };
        }

        TemplateSpec t2 = s.Spec.Templates.GetValueOrDefault(type) ?? throw new AmpleException("AMP5458", $"There is no block type {type}.");
        return new JsonObject
        {
            ["id"] = t2.Id,
            ["title"] = t2.Title,
            ["version"] = t2.Version,
            ["description"] = t2.Description,
            ["inputs"] = new JsonArray([.. t2.Inputs.Select(i => (JsonNode)new JsonObject { ["name"] = PortNames.Written(i), ["type"] = i.Type, ["required"] = i.Required })]),
            ["controlInputs"] = new JsonArray([.. t2.ControlInputs.Select(i => (JsonNode)new JsonObject { ["name"] = PortNames.Written(i), ["type"] = i.Type })]),
            ["outputs"] = new JsonArray([.. t2.Outputs.Select(o => (JsonNode)new JsonObject { ["name"] = PortNames.Written(o), ["type"] = o.Type })]),
            ["parameters"] = new JsonArray([.. t2.ParameterSpecs.Values.Select(p => (JsonNode)new JsonObject { ["name"] = p.Name,
                ["default"] = p.Default, ["kind"] = p.Kind, ["options"] = p.Options is null ? null
                : new JsonArray([.. p.Options.Select(o => (JsonNode)o)]), ["label"] = p.Label, ["valueType"] = p.Type, ["unit"] = p.Unit,
                ["min"] = p.Min, ["max"] = p.Max, ["step"] = p.Step, ["accept"] = p.Accept is null ? null
                : new JsonArray([.. p.Accept.Select(a => (JsonNode)a)]), ["doc"] = p.Documentation,
                ["write"] = Ample.Docs.AssistantReference.WriteForm(p) })]),
            ["lookup"] = "More: ample_lookup topic=parameter name=<type>.<parameter> (what it does and what it touches), topic=units, topic=impact name=<block>, topic=search query=<word>.",
        };
    }




    /// <summary>What reading a parameter, a block or a word more closely gives: units, the full description of a parameter, what a change reaches, and a search over the types and the documentation.</summary>
    public static JsonObject Lookup(ProjectSession s, string topic, string name, string query, string? songText)
    {
        switch ((topic ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "units":
            case "conventions":
                return Ample.Docs.AssistantReference.Units(s.Spec);
            case "parameter":
                return Ample.Docs.AssistantReference.Parameter(s.Spec, name ?? string.Empty);

            case "impact":
                {
                    if (songText is null)
                    {
                        return new JsonObject { ["found"] = false, ["note"] = "There is no song to look at." };
                    }

                    AmpleDocument doc = s.Modules().ParseExpanded(songText, s.Spec);
                    Dictionary<string, BlockNode> by = doc.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
                    if (string.IsNullOrWhiteSpace(name) || !by.TryGetValue(name, out BlockNode? start))
                    {
                        return new JsonObject { ["found"] = false, ["note"] = $"There is no block '{name}'. Blocks: {string.Join(", ", by.Keys.Take(40))}." };
                    }

                    HashSet<string> down = Walk(by, name, forward: true), up = Walk(by, name, forward: false);
                    string? master = doc.Blocks.LastOrDefault(b => !b.Skipped && b.Type == "master")?.Name;
                    string[] files = [.. start.Parameters.Where(p => s.Spec.Templates.TryGetValue(start.Type, out TemplateSpec? ts) && ts.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? ps) && ps.Kind is "file" or "sampleset").Select(p => $"{p.Name}={p.Value}")];
                    return new JsonObject
                    {
                        ["found"] = true,
                        ["block"] = name,
                        ["type"] = start.Type,
                        ["feedsDirectly"] = new JsonArray([.. by.Values.Where(b => b.Froms.Any(f => f.Block == name)).Select(b => (JsonNode)b.Name)]),
                        ["downstream"] = new JsonArray([.. down.Order(StringComparer.Ordinal).Select(x => (JsonNode)x)]),
                        ["upstream"] = new JsonArray([.. up.Order(StringComparer.Ordinal).Select(x => (JsonNode)x)]),
                        ["reachesMaster"] = master is not null && (name == master || down.Contains(master)),
                        ["files"] = new JsonArray([.. files.Select(f => (JsonNode)f)]),
                        ["whenYouChangeIt"] = $"The block itself and its {down.Count} downstream block(s) are rendered again; the {up.Count} upstream block(s) keep their sound. A change of tempo or master-seed (project line) changes every block.",
                    };
                }

            case "howto":
                return HowTo(query ?? name ?? string.Empty);
            case "diagnostic":
                return Diagnostics(s, name ?? query ?? string.Empty);
            case "search":
                return Ample.Docs.AssistantReference.Search(s.Spec, s.AmpleRoot, query ?? name ?? string.Empty);
            default:
                return new JsonObject
                {
                    ["topics"] = new JsonArray(
                        new JsonObject { ["topic"] = "units", ["gives"] = "what dB, %, ms, s, Hz, bars, LUFS mean, how time and seeds work, and how 'x% quieter' converts to dB" },
                        new JsonObject { ["topic"] = "parameter", ["name"] = "type.parameter (or just the parameter)", ["gives"] = "its unit, range, default, how to write it and what a change reaches" },
                        new JsonObject { ["topic"] = "impact", ["name"] = "a block of the song", ["gives"] = "what feeds it, what it feeds (downstream, what is rendered again), the files it reads, whether it reaches the master" },
                        new JsonObject { ["topic"] = "howto", ["query"] = "automation, fades, speed, sections, sidechain, tempo, chorus...", ["gives"] = "how to do something that changes over time or is not a plain parameter: the syntax, what accepts it, and what is NOT possible with the closest workable alternative" },
                        new JsonObject { ["topic"] = "diagnostic", ["name"] = "AMP code or a word", ["gives"] = "what an error or warning means, with a wrong and a right example" },
                        new JsonObject { ["topic"] = "search", ["query"] = "a word", ["gives"] = "the block types, parameters and documents that mention it" }),
                };
        }
    }

    /// <summary>The WAV bytes of a take (its first audio data), or null when the take has no audio.</summary>
    public static byte[]? WavBytes(Takebank bank, string takeId, string role = "")
    {
        TakeRead take = bank.ReadTake(bank.ResolveTakeId(takeId));
        foreach (TakeDataRef d in role.Length > 0 && take.Take.Data.Any(x => x.Role == role) ? take.Take.Data.Where(x => x.Role == role) : take.Take.Data)
        {
            using Stream st = bank.OpenData(d.DataId);
            using MemoryStream ms = new();
            st.CopyTo(ms);
            byte[] bytes = ms.ToArray();
            if (bytes.Length >= 44 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
            {
                return bytes;
            }
        }

        return null;
    }

    private static (StereoBuffer Buffer, int Rate) DecodeAudio(byte[] bytes)
    {
        if (BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(22)) == 2)
        {
            return StereoWav.Decode(bytes);
        }

        (short[] samples, int rate) = Wav.Decode(bytes);
        return (StereoBuffer.FromMono(samples), rate);
    }

    /// <summary>What the audio of a take really is: how long (seconds), how loud at the peak, how much silence at the start and at the end.</summary>
    public static JsonObject? AudioFacts(Takebank bank, string takeId)
    {
        TakeRead take = bank.ReadTake(bank.ResolveTakeId(takeId));
        foreach (TakeDataRef d in take.Take.Data)
        {
            using Stream st = bank.OpenData(d.DataId);
            using MemoryStream ms = new();
            st.CopyTo(ms);
            byte[] bytes = ms.ToArray();
            if (bytes.Length < 44 || bytes[0] != 'R' || bytes[1] != 'I' || bytes[2] != 'F' || bytes[3] != 'F')
            {
                continue;
            }

            (Ample.Audio.Engine.StereoBuffer buffer, int rate) = DecodeAudio(bytes);
            int n = buffer.Length;
            int peak = 0, first = -1, last = -1;
            int floor = (int)(32768 * Math.Pow(10, -60.0 / 20));   // -60 dBFS: below this it counts as silence
            for (int i = 0; i < n; i++)
            {
                int v = Math.Max(Math.Abs((int)buffer.Left[i]), Math.Abs((int)buffer.Right[i]));
                peak = Math.Max(peak, v);
                if (v > floor)
                {
                    if (first < 0)
                    {
                        first = i;
                    }

                    last = i;
                }
            }

            return new JsonObject
            {
                ["seconds"] = Math.Round(n / (double)rate, 3),
                ["sampleRate"] = rate,
                ["peakDbfs"] = peak == 0 ? null : Math.Round(20 * Math.Log10(peak / 32768.0), 2),
                ["silenceAtStartSeconds"] = first < 0 ? null : Math.Round(first / (double)rate, 3),
                ["silenceAtEndSeconds"] = last < 0 ? null : Math.Round((n - 1 - last) / (double)rate, 3),
                ["silent"] = first < 0,
            };
        }

        return null;
    }

    /// <summary>The arrangement of a song as text: tempo, where every block that reaches the master sits (in bars and in seconds), the slice of the master, and the length that comes out.</summary>
    public static JsonObject Arrangement(ProjectSession s, string songText)
    {
        AmpleDocument doc = s.Modules().ParseExpanded(songText, s.Spec);
        double tempo = doc.Project?.Tempo is > 0 ? doc.Project.Tempo : 120;
        double Seconds(int at) => SongPlaces.SecondsAt(doc.Project, at);
        bool changes = SongPlaces.Changes(doc.Project);
        Dictionary<string, BlockNode> by = doc.Blocks.Where(b => !b.Skipped).GroupBy(b => b.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        BlockNode? master = doc.Blocks.LastOrDefault(b => !b.Skipped && b.Type == "master");
        HashSet<string> active = master is null ? [] : [master.Name, .. Walk(by, master.Name, forward: false)];
        JsonArray placements = [];
        int lastBar = 0;
        foreach (BlockNode b in doc.Blocks.Where(b => !b.Skipped && active.Contains(b.Name) && b.Parts.Count > 0))
        {
            foreach (Part p in b.Parts)
            {
                lastBar = Math.Max(lastBar, p.At + p.Length - 1);
                placements.Add(new JsonObject
                {
                    ["block"] = b.Name,
                    ["type"] = b.Type,
                    ["at"] = p.At,
                    ["for"] = p.Length,
                    ["startSeconds"] = Math.Round(Seconds(p.At), 2),
                    ["endSeconds"] = Math.Round(Seconds(p.At + p.Length), 2),
                });
            }
        }

        string Param(string name) => master?.Parameters.FirstOrDefault(p => p.Name == name)?.Value ?? string.Empty;
        int? sliceFrom = int.TryParse(Param("slice_from"), out int sf) ? sf : null, sliceTo = int.TryParse(Param("slice_to"), out int st) ? st : null;
        int from = sliceFrom ?? 1, to = sliceTo ?? lastBar, effectiveBars = Math.Max(0, to - from + 1);
        return new JsonObject
        {
            ["tempoBpm"] = tempo,
            ["barSeconds"] = Math.Round(Seconds(2), 3),
            ["laterTemposAndMeters"] = changes ? new JsonArray([.. doc.Project!.Timeline!.Entries.Select(e => (JsonNode)e.ToString())]) : null,
            ["lastBar"] = lastBar,
            ["lengthOfTheArrangementSeconds"] = Math.Round(Seconds(lastBar + 1), 2),
            ["master"] = master?.Name,
            ["slice"] = sliceFrom is null && sliceTo is null ? null : new JsonObject { ["fromBar"] = from, ["toBar"] = to },
            ["effectiveBars"] = effectiveBars,
            ["effectiveSecondsFromTheText"] = Math.Round(Seconds(from + effectiveBars) - Seconds(from), 2),
            ["placements"] = placements,
            ["notPlaced"] = new JsonArray([.. doc.Blocks.Where(b => !b.Skipped && active.Contains(b.Name) && b.Parts.Count == 0 && b.Type != "master").Select(b => (JsonNode)b.Name).Take(40)]),
            ["notReachingTheMaster"] = new JsonArray([.. doc.Blocks.Where(b => !b.Skipped && !active.Contains(b.Name)).Select(b => (JsonNode)b.Name).Take(40)]),
            ["note"] = "Seconds from the text follow the tempo and the meter of the song; 'measured' (ample_arrangement measure=true) is the real length of the built master.",
        };
    }

    /// <summary>What changed in the arrangement between two versions of a song: blocks added or removed, moved or resized, tempo, slice and the length.</summary>
    public static JsonArray ArrangementChanges(JsonObject before, JsonObject after)
    {
        JsonArray changes = [];
        string[] Keys(JsonObject o) => [.. (o["placements"] as JsonArray ?? []).Select(p => $"{p!["block"]}@{p["at"]}+{p["for"]}")];
        string[] b = Keys(before), a = Keys(after);
        string[] blocksBefore = [.. b.Select(x => x.Split('@')[0]).Distinct()], blocksAfter = [.. a.Select(x => x.Split('@')[0]).Distinct()];
        foreach (string added in blocksAfter.Except(blocksBefore))
        {
            changes.Add($"added to the arrangement: {added} ({string.Join(", ", a.Where(x => x.StartsWith(added + "@", StringComparison.Ordinal)).Select(x => x[(added.Length + 1)..]))})");
        }

        foreach (string removed in blocksBefore.Except(blocksAfter))
        {
            changes.Add($"left the arrangement: {removed}");
        }

        foreach (string name in blocksAfter.Intersect(blocksBefore))
        {
            string[] was = [.. b.Where(x => x.StartsWith(name + "@", StringComparison.Ordinal))], now = [.. a.Where(x => x.StartsWith(name + "@", StringComparison.Ordinal))];
            if (!was.SequenceEqual(now))
            {
                changes.Add($"moved or resized: {name}: {string.Join(", ", was.Select(x => x[(name.Length + 1)..]))} -> {string.Join(", ", now.Select(x => x[(name.Length + 1)..]))} (at+bars)");
            }
        }

        foreach (string key in new[] { "tempoBpm", "effectiveBars", "effectiveSecondsFromTheText" })
        {
            if (before[key]?.ToString() != after[key]?.ToString())
            {
                changes.Add($"{key}: {before[key]} -> {after[key]}");
            }
        }

        if (before["slice"]?.ToJsonString() != after["slice"]?.ToJsonString())
        {
            changes.Add($"slice of the master: {before["slice"]?.ToJsonString() ?? "none"} -> {after["slice"]?.ToJsonString() ?? "none"}");
        }

        return changes;
    }



    internal static JsonObject HowTo(string query) => Ample.Docs.AssistantReference.HowTo(query);

    private static JsonObject Diagnostics(ProjectSession s, string what)
    {
        string file = Path.Combine(s.AmpleRoot, "spec", "diagnostics.json");
        if (!File.Exists(file) || string.IsNullOrWhiteSpace(what))
        {
            return new JsonObject { ["found"] = false, ["note"] = "Give an AMP code (AMP5371) or a word." };
        }

        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        JsonArray hits = [];
        foreach (System.Text.Json.JsonElement d in doc.RootElement.GetProperty("diagnostics").EnumerateArray())
        {
            string code = d.TryGetProperty("code", out System.Text.Json.JsonElement c) ? c.GetString() ?? string.Empty : string.Empty;
            string text = (d.TryGetProperty("title", out System.Text.Json.JsonElement t) ? t.GetString() : string.Empty) + " " + (d.TryGetProperty("explanation", out System.Text.Json.JsonElement e) ? e.GetString() : string.Empty);
            if (code.Equals(what, StringComparison.OrdinalIgnoreCase) || (!what.StartsWith("AMP", StringComparison.OrdinalIgnoreCase) && text.Contains(what, StringComparison.OrdinalIgnoreCase)))
            {
                hits.Add(new JsonObject { ["code"] = code, ["title"] = d.TryGetProperty("title", out System.Text.Json.JsonElement t2) ? t2.GetString() : null, ["explanation"] = d.TryGetProperty("explanation", out System.Text.Json.JsonElement e2) ? e2.GetString() : null, ["wrong"] = d.TryGetProperty("wrongExample", out System.Text.Json.JsonElement w) ? w.GetString() : null, ["right"] = d.TryGetProperty("rightExample", out System.Text.Json.JsonElement r) ? r.GetString() : null });
            }

            if (hits.Count >= 8)
            {
                break;
            }
        }

        return new JsonObject { ["query"] = what, ["found"] = hits.Count > 0, ["diagnostics"] = hits };
    }

    private static HashSet<string> Walk(Dictionary<string, BlockNode> by, string start, bool forward)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Stack<string> todo = new([start]);
        while (todo.Count > 0)
        {
            string current = todo.Pop();
            IEnumerable<string> next = forward ? by.Values.Where(b => b.Froms.Any(f => f.Block == current)).Select(b => b.Name) : (by.TryGetValue(current, out BlockNode? b) ? b.Froms.Select(f => f.Block) : []);
            foreach (string n in next)
            {
                if (n != start && seen.Add(n))
                {
                    todo.Push(n);
                }
            }
        }

        return seen;
    }


    /// <summary>
    /// The comment lines right above a block (the # lines of the song). A block that a component produced has a line number of the component's own text, which can lie
    /// beyond the lines of this song: it has no comment here (reading line b.Line - 1 of the song threw IndexOutOfRangeException and made ample_song fail for such a song).
    /// </summary>
    internal static List<string> CommentAbove(IReadOnlyList<string> lines, int blockLine)
    {
        List<string> notes = [];
        if (blockLine - 1 >= lines.Count)
        {
            return notes;
        }

        for (int i = blockLine - 1; i >= 0 && lines[i].TrimStart().StartsWith('#'); i--)
        {
            notes.Insert(0, lines[i].TrimStart().TrimStart('#').Trim());
        }

        return notes;
    }

    private static JsonObject BlockOf(AmpleDocument doc, BlockNode b)
    {
        List<string> notes = CommentAbove(doc.Lines, b.Line);

        return new JsonObject
        {
            ["name"] = b.Name,
            ["type"] = b.Type,
            ["version"] = b.Version,
            ["placed"] = new JsonArray([.. b.Parts.Select(p => (JsonNode)$"at {p.At} for {p.Length}")]),
            ["lines"] = $"{b.Line + 1}-{(b.CloseLine < 0 ? b.Line + 1 : b.CloseLine + 1)}",
            ["parameters"] = new JsonObject([.. b.Parameters.Select(p => KeyValuePair.Create(p.Name, (JsonNode?)(p.Value.Length > 300 ? p.Value[..300] + "…" : p.Value)))]),
            ["from"] = new JsonArray([.. b.Froms.Select(f => (JsonNode)$"{f.Block}.{f.RawOutput.Trim('"')} -> {f.RawInput.Trim('"')}{(f.Disabled ? " (disabled)" : string.Empty)}")]),
            ["comment"] = notes.Count == 0 ? null : string.Join('\n', notes),
            ["hidden_bars"] = AiEdit.HiddenBars(b),
            ["flags"] = new JsonArray([.. b.Flags.Select(f => (JsonNode)f)]),
            ["hint"] = b.Type == "delay-llama" && !b.Froms.Any(f => f.Input == "notes") ? "It has no notes: connect a melody (from melody.notes -> notes); it sings nothing without them." : b.Type == "autotune" && !b.Froms.Any(f => f.Input == "in") ? "It has no voice on its in input: connect one voice (from voice.audio -> audio); a melody goes to target, not to in." : b.Type == "rewind" && !doc.Blocks.Any(x => x.Froms.Any(f => f.Block == b.Name && f.Output == "region")) ? "Its Scratches output (port region, a region and not audio) is not connected to anything. An effect on the scratches alone is wired rewind.region -> effect.region_in, effect.region -> region-merge.region and rewind.audio -> region-merge.body; the effect gets no audio input." : null,
        };
    }

    /// <summary>The quick fix of the parser for a problem, in words, so that the assistant can apply it without guessing (a text replacement on a line).</summary>
    private static string FixHint(Diagnostic d) =>
        d.Fix is { Kind: "replace" } f && f.Line > 0 && f.Col > 0 ? $" (fix: on line {f.Line}, replace columns {f.Col} to {f.EndCol} with \"{f.Text}\")" : string.Empty;

    /// <summary>A song: the project line, every block in short with how they are connected, and the problems the parser finds.</summary>
    public static async Task<JsonObject> SongAsync(ProjectSession s, string path, CancellationToken ct, string? proposal = null)
    {
        path = Norm(path);
        DocSession? d = proposal is null ? await s.DocAsync(path, ct).ConfigureAwait(false) : null;
        string shown = proposal ?? d!.Text;
        AmpleDocument doc = proposal is null ? s.ParseExpanded(d!) : s.Modules().ParseExpanded(proposal, s.Spec);
        return new JsonObject
        {
            ["path"] = path,
            ["project"] = doc.Project is null ? null : new JsonObject
            {
                ["name"] = doc.Project.Name,
                ["tempo"] = doc.Project.Tempo,
                ["masterSeed"] = doc.Project.MasterSeed.ToString(CultureInfo.InvariantCulture),
                ["meter"] = $"{doc.Project.MeterNumerator}/{doc.Project.MeterDenominator}",
                ["laterTemposAndMeters"] = new JsonArray([.. (doc.Project.Timeline?.Entries ?? []).Select(e => (JsonNode)e.ToString())]),
            },
            ["unsavedChanges"] = d is not null && d.Text != d.Saved,
            ["source"] = proposal is null ? "the current working copy of the project" : "your proposal (the files of your working folder)",
            ["blocks"] = new JsonArray([.. doc.Blocks.Where(b => !b.Skipped).Select(b => (JsonNode)BlockOf(doc, b))]),
            ["problems"] = new JsonArray([.. doc.Diagnostics.Where(x => x.Severity is Severity.Error or Severity.Warning).Take(40).Select(x => (JsonNode)$"line {x.Line}: {x.Severity.ToString().ToLowerInvariant()} {x.Code} {x.Message}{FixHint(x)}")]),
            ["text"] = shown.Length > 80000 ? shown[..80000] + "\n… (cut)" : shown,
        };
    }

    /// <summary>One block with what feeds it and what it feeds.</summary>
    public static async Task<JsonObject> BlockAsync(ProjectSession s, string path, string name, CancellationToken ct, string? proposal = null)
    {
        path = Norm(path);
        AmpleDocument doc = proposal is null ? s.ParseExpanded(await s.DocAsync(path, ct).ConfigureAwait(false)) : s.Modules().ParseExpanded(proposal, s.Spec);
        BlockNode b = doc.Blocks.FirstOrDefault(x => !x.Skipped && x.Name == name) ?? throw new AmpleException("AMP5458", $"There is no block called {name} in {path}.");
        JsonObject o = BlockOf(doc, b);
        o["text"] = string.Join('\n', doc.Lines.Skip(b.Line).Take((b.CloseLine < 0 ? b.Line : b.CloseLine) - b.Line + 1));
        o["feeds"] = new JsonArray([.. doc.Blocks.Where(x => !x.Skipped && x.Froms.Any(f => f.Block == name)).Select(x => (JsonNode)$"{x.Name} ({x.Type})")]);
        o["fedBy"] = new JsonArray([.. b.Froms.Select(f => (JsonNode)f.Block).Distinct()]);
        return o;
    }

    private const int FileWindow = 80000;

    /// <summary>The text of a project or task-work text file, in a bounded window; never silently drops the rest, it says so and how to read on.</summary>
    public static JsonObject File_(ProjectSession s, string path) => File_(s, path, null, 0, "project");

    public static JsonObject File_(ProjectSession s, string path, int offset) => File_(s, path, null, offset, "project");

    public static JsonObject File_(ProjectSession s, string path, string? proposal, int offset, string source)
    {
        path = Norm(path);
        if (proposal is not null)
        {
            return Window(path, source, proposal, offset);
        }

        string full = ProjectPath.Resolve(s.Fs, s.Root, path);
        if (!TextExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) || ProjectPath.IsPrivate(path) || !File.Exists(full))
        {
            throw new AmpleException("AMP5458", $"{path} is not a text file of the project that can be read.");
        }

        return Window(path, null, File.ReadAllText(full, Encoding.UTF8), offset);
    }

    private static JsonObject Window(string path, string? source, string text, int offset)
    {
        offset = Math.Clamp(offset, 0, text.Length);
        int take = Math.Min(FileWindow, text.Length - offset);
        bool cutBefore = offset > 0, cutAfter = offset + take < text.Length;
        JsonObject o = new() { ["path"] = path, ["text"] = text.Substring(offset, take) };
        if (source is not null) o["source"] = source;
        if (cutBefore || cutAfter)
        {
            o["totalLength"] = text.Length;
            o["offset"] = offset;
            o["truncated"] = true;
            o["note"] = cutAfter
                ? $"Showing characters {offset}-{offset + take} of {text.Length}. Call ample_file again with offset={offset + take} to read on."
                : $"Showing characters {offset}-{offset + take} of {text.Length} (the end of the file).";
        }

        return o;
    }
}
