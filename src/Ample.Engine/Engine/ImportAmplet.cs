using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Engine.Engine;

/// <summary>
/// The import-amplet block (plan/amplet-render-block): builds another song of the project as that song builds alone (its own ample N, tempo, meter and seeds)
/// and plays one of its outputs. The inner build is an ordinary build of the same engine and take bank, so its takes are the ones a build of that song makes;
/// the take of the chosen output goes into the plan of the import-amplet block, so a change anywhere in the inner song (its text, its modules, a file it
/// reads) gives a new take. Loops, depth and the number of imports are counted before an inner build starts.
/// </summary>
internal static class ImportAmplet
{
    /// <summary>The deepest chain of songs in songs (a song that imports a song that imports a song ...).</summary>
    public const int MaxDepth = 4;

    /// <summary>The most inner builds one outer build starts, all levels together.</summary>
    public const int MaxImports = 32;

    /// <summary>The chain of the build that runs now: the songs above it (full paths) and the count shared by the whole outer build.</summary>
    private sealed record Chain(IReadOnlyList<string> Songs, int[] Count);

    private static readonly AsyncLocal<Chain?> Current = new();

    /// <summary>The count of the outermost build, keyed by its options (every block of one build gets the same options object); inner builds carry it in the chain.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BuildOptions, int[]> Counts = new();

    private static readonly StringComparer PathComparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>The version of the recipe: a change of what goes into it makes every recipe new.</summary>
    public const string RecipeVersion = "import-amplet-recipe/1";

    /// <summary>
    /// The recipe of an import-amplet block, worked out without rendering (plan 4.7 point 2): a sha256 over the recipe version, the output, the tempo, the part
    /// that plays (left, right, bars, section, each when set), and per song
    /// (this one and every song it imports, depth first) its path and its text with modules and components expanded, line ends made LF. It cannot see a
    /// sample file inside the song; that needs a build.
    /// </summary>
    public static string Recipe(string projectRoot, SpecData spec, BlockNode block, double? songTempo = null, SongTimeline? later = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        System.Text.StringBuilder text = new();
        text.Append(RecipeVersion).Append('\n').Append("output:").Append(Value(block, "output")).Append('\n');
        text.Append("tempo:").Append(Value(block, "tempo"));
        // tempo song plays at this song's tempo: a new tempo here makes a bake stale
        if (Value(block, "tempo") == "song" && songTempo is { } bpm) text.Append(' ').Append(bpm.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        if (Value(block, "tempo") == "song" && later is not null)
        {
            // the later tempos of this song too, and where the block stands in them
            text.Append(" later:").Append(later).Append(" from:").Append(OriginOf(block).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        text.Append('\n');
        // the part of the song that plays (review of ample#704): written only when set, so the recipe of a block without them stays what it was
        foreach (string name in (string[])["left", "right", "bars", "section"])
        {
            if (Value(block, name) is { Length: > 0 } part) text.Append(name).Append(':').Append(part).Append('\n');
        }

        int count = 0;
        Visit(projectRoot, spec, block, [], text, ref count);
        return "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>
    /// The songs the import-amplet blocks of a song import, every level (Tools > Clear the takes of this song): the project path and the expanded text of
    /// each, once. A block whose song cannot be read (missing, a loop, too deep) is left out with what it imports.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="blocks">The blocks of the song (expanded).</param>
    /// <returns>The imported songs.</returns>
    internal static IReadOnlyList<(string Path, string Text)> ImportedSongs(string projectRoot, SpecData spec, IEnumerable<BlockNode> blocks)
    {
        List<(string Path, string Text)> songs = [];
        foreach (BlockNode block in blocks.Where(b => b.Type == "import-amplet"))
        {
            List<(string Path, string Text)> found = [];
            int count = 0;
            try
            {
                Visit(projectRoot, spec, block, [], new System.Text.StringBuilder(), ref count, found);
            }
            catch (AmpleException)
            {
                continue;   // the build says what is wrong with it; its takes are those of a song that does not build
            }

            foreach ((string path, string text) in found)
            {
                if (!songs.Exists(s => string.Equals(s.Path, path, StringComparison.Ordinal))) songs.Add((path, text));
            }
        }

        return songs;
    }

    private static void Visit(string projectRoot, SpecData spec, BlockNode block, List<string> chain, System.Text.StringBuilder text, ref int count,
        List<(string Path, string Text)>? songs = null)
    {
        string file = FileOf(block);
        string full = EngineFiles.Resolve(projectRoot, file);
        string physical = Path.GetFullPath(full);
        if (chain.Contains(physical, PathComparer)) throw new AmpleException("AMP5403", $"'{block.Name}' imports a song that imports it back: {file}.");
        if (chain.Count >= MaxDepth) throw new AmpleException("AMP5404", $"'{block.Name}': songs are imported more than {MaxDepth} deep.");
        if (++count > MaxImports) throw new AmpleException("AMP5404", $"'{block.Name}': more than {MaxImports} songs are imported.");
        string song = ProjectPath.ReadImportText(full)
            ?? throw new AmpleException("AMP5400", $"The song '{file}' that '{block.Name}' imports is missing, unreadable or larger than {ProjectPath.MaxTextBytes / (1024 * 1024)} MB.");
        using Ample.Engine.Modules.ModuleService modules = new(projectRoot, (Ample.Storage.Library.Library?)null);
        string expanded = modules.Expand(song, spec).Text.Replace("\r\n", "\n", StringComparison.Ordinal);
        string relative = Path.GetRelativePath(projectRoot, physical).Replace('\\', '/');
        text.Append("song:").Append(relative).Append('\n').Append(expanded).Append('\n');
        songs?.Add((relative, expanded));
        chain.Add(physical);
        foreach (BlockNode inner in Parser.Parse(expanded, spec).Blocks.Where(b => b.Type == "import-amplet"))
        {
            Visit(projectRoot, spec, inner, chain, text, ref count, songs);
        }

        chain.RemoveAt(chain.Count - 1);
    }

    /// <summary>
    /// The line of a baked import-amplet block (plan 4.7 states): null when its recipe is the current one or not written; AMP5405 when the song changed
    /// since the bake (a warning, or info when <c>override</c> pins it); AMP5400 when the song is gone (the baked take still plays).
    /// </summary>
    public static string? Baked(string projectRoot, SpecData spec, BlockNode block, double? songTempo = null, SongTimeline? later = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        string written = Value(block, "recipe");
        bool pinned = written.EndsWith(" override", StringComparison.Ordinal);
        string stored = (pinned ? written[..^" override".Length] : written).Trim().Trim('"');
        if (stored.Length == 0) return null;
        string current;
        try
        {
            current = Recipe(projectRoot, spec, block, songTempo, later);
        }
        catch (AmpleException ex)
        {
            // a song that is gone, loops, is too deep or leaves the project: the recipe cannot be checked, the baked take still plays
            return $"{ex.DiagnosticCode}: {ex.Message} The baked take plays.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // a module or component of the song that cannot be expanded
            return $"AMP5405: the recipe of '{block.Name}' cannot be checked ({ex.Message}). The baked take plays.";
        }

        if (string.Equals(current, stored, StringComparison.Ordinal)) return null;
        return pinned
            ? $"AMP5405: '{block.Name}' plays its baked take on purpose (override); '{FileOf(block)}' changed since the bake."
            : $"AMP5405: '{block.Name}' plays its baked take, but '{FileOf(block)}' changed since the bake: re-bake it, keep it, or pin it with override.";
    }

    /// <summary>
    /// The text after the bake flag of a block changed (plan 4.7 point 2), one rule for every writer of the flag: a baked import-amplet block without a
    /// recipe gets the recipe of its song as it is now; an unbaked one loses its recipe. A written recipe of a baked block stays: that is how it turns
    /// stale. A song that cannot be read leaves the block as it is (the build says why). Text without an import-amplet block comes back unparsed.
    /// </summary>
    /// <param name="text">The song text after the edit.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <returns>The text with the recipes, or the same text.</returns>
    public static string StampRecipes(string text, string projectRoot, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains("import-amplet", StringComparison.Ordinal)) return text;
        AmpleDocument doc = Parser.Parse(text, spec);
        List<TextEdit> edits = [];
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "import-amplet"))
        {
            bool baked = block.Flags.Contains("bake"), written = Value(block, "recipe").Length > 0;
            EditResult? r = null;
            if (!baked && written)
            {
                r = Edits.RemoveParameter(doc, block.Name, "recipe");
            }
            else if (baked && !written)
            {
                string recipe;
                try
                {
                    recipe = Recipe(projectRoot, spec, block, doc.Project?.Tempo, doc.Project?.Timeline);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
                {
                    continue;
                }

                r = Edits.SetParameter(doc, block.Name, "recipe", "\"" + recipe + "\"", spec);
            }

            if (r is { Ok: true }) edits.AddRange(r.Edits);
        }

        return edits.Count == 0 ? text : Edits.Apply(text, edits);
    }

    // the bar of this song where the imported one begins
    private static int OriginOf(BlockNode block) => block.Parts.Count > 0 ? block.Parts.Min(p => p.At) : 1;

    private static string Value(BlockNode block, string name) => block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim() ?? string.Empty;

    /// <summary>The take of the inner output: its id, the role of its audio and the song as the block names it.</summary>
    /// <param name="TakeId">The take of the chosen inner output.</param>
    /// <param name="Role">The role of its audio.</param>
    /// <param name="File">The song as the block names it (with .amplet).</param>
    /// <param name="TextHash">The sha256 of the text that was built (it goes into the plan, so the provenance of a cached take is never stale).</param>
    /// <param name="Provenance">The provenance JSON of the take (plan section 5 point 5).</param>
    /// <param name="Note">AMP5407 when the song is an older ample N and steps touched its blocks, else null.</param>
    /// <param name="Part">The bars that play, as "first end tempoMilli numerator denominator" of the inner song (end not included), or null for all of it.</param>
    /// <param name="Right">The take and role of the right side when the block names a pair (left and right), or null.</param>
    public sealed record Inner(string TakeId, string Role, string File, string TextHash, string Provenance, string? Note, string? Part = null,
        (string TakeId, string Role)? Right = null);

    /// <summary>The song a block names: the file parameter, with .amplet added when it has no extension (project files are written without it).</summary>
    public static string FileOf(BlockNode block)
    {
        string name = block.Parameters.LastOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        if (name.Length == 0) throw new AmpleException("AMP5400", $"'{block.Name}' names no song: write file <song of the project>.");
        return name.EndsWith(".amplet", StringComparison.OrdinalIgnoreCase) ? name : name + ".amplet";
    }

    /// <summary>
    /// Builds the song a block imports and gives the take of the output it plays.
    /// </summary>
    /// <param name="engine">The engine of the outer build (same project, same take bank).</param>
    /// <param name="bank">The take bank.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The import-amplet block.</param>
    /// <param name="outer">The options of the outer build: its intent (bake or preview) and its parse of a song.</param>
    /// <param name="song">The composition line of this song, to say when the imported song has another tempo or meter (AMP5406); null: not said.</param>
    /// <param name="layers">The project layers this song was read with: the imported song gets the same.</param>
    /// <param name="cancellationToken">Stops the inner build.</param>
    /// <returns>The take of the inner output.</returns>
    public static async Task<Inner> BuildAsync(BuildEngine engine, Takebank bank, SpecData spec, string projectRoot, BlockNode block, BuildOptions outer,
        ProjectInfo? song, ProjectLayers? layers, CancellationToken cancellationToken)
    {
        string file = FileOf(block);
        string full = EngineFiles.Resolve(projectRoot, file);   // AMP5201-AMP5203: relative, inside the project, no link out, not the private folder
        string physical = Path.GetFullPath(full);
        Chain chain = Current.Value ?? new Chain([], Counts.GetValue(outer, _ => [0]));
        if (chain.Songs.Contains(physical, PathComparer))
        {
            string loop = string.Join(" -> ", chain.Songs.Append(physical).Select(s => Path.GetRelativePath(projectRoot, s).Replace('\\', '/')));
            throw new AmpleException("AMP5403", $"'{block.Name}' imports a song that is already being built: {loop}.");
        }

        if (chain.Songs.Count >= MaxDepth) throw new AmpleException("AMP5404", $"'{block.Name}': songs are imported more than {MaxDepth} deep.");
        if (Interlocked.Increment(ref chain.Count[0]) > MaxImports)
        {
            throw new AmpleException("AMP5404", $"'{block.Name}': one build imports more than {MaxImports} songs.");
        }

        // read once, bounded (a file can grow between the check and the read); the text that was read is the text that is built
        string text = ProjectPath.ReadImportText(full)
            ?? throw new AmpleException("AMP5400", $"The song '{file}' that '{block.Name}' imports is missing, unreadable or larger than {ProjectPath.MaxTextBytes / (1024 * 1024)} MB.");
        AmpleDocument doc;
        if (outer.ParseSong is { } parse)
        {
            doc = parse(text);
        }
        else
        {
            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.ForImportedSong(projectRoot, layers);
            doc = modules.ParseExpanded(text, spec, cancellationToken);
        }

        // the inner song builds as its own ample N says: never guessed, never this song's version
        if (doc.Diagnostics.FirstOrDefault(d => d.Code is "AMP1118" or "AMP1119") is { } version)
        {
            throw new AmpleException("AMP5401", $"The song '{file}' cannot be built ({version.Code}): {version.Message} Open it and fix that first.");
        }

        int errors = doc.Diagnostics.Count(d => d.Severity == Severity.Error);
        if (errors > 0)
        {
            Diagnostic first = doc.Diagnostics.First(d => d.Severity == Severity.Error);
            throw new AmpleException("AMP5401", $"The song '{file}' has {errors} error(s), the first {first.Code} on line {first.Line}: {first.Message} Open it and fix them first.");
        }

        bool pair = Value(block, "left").Length > 0 || Value(block, "right").Length > 0;
        if (pair && (Value(block, "left").Length == 0 || Value(block, "right").Length == 0 || Value(block, "output").Length > 0))
        {
            throw new AmpleException("AMP5402", $"'{block.Name}': left and right go together, and not with output.");
        }

        // tempo song: the parsed song gets this song's tempo (its text is not touched, so a title or a comment cannot be changed by mistake)
        double? tempo = Value(block, "tempo") == "song" ? song?.Tempo : null;
        if (tempo is not null && doc.Project is { } line) doc = doc.WithProject(SongTimeline.Follow(line, song!, OriginOf(block)));
        (BlockNode source, string role) = OutputOf(doc, spec, block, file, pair ? "left" : "output");
        (BlockNode Block, string Role)? right = pair ? OutputOf(doc, spec, block, file, "right") : null;
        (int First, int End)? part = PartOf(block, text, file);
        Chain inner = new([.. chain.Songs, physical], chain.Count);
        async Task<string> Build(BlockNode output, string port)
        {
            Chain? before = Current.Value;
            BuildReport report;
            try
            {
                Current.Value = inner;
                BuildOptions options = new(outer.Intent, null, output.Name, outer.Parallelism, outer.ExtraRenderers)
                {
                    ParseSong = outer.ParseSong,
                    Control = outer.Control,
                    ReportImports = outer.ReportImports,
                };
                if (outer.ReportImports)
                {
                    // the blocks of the imported song report under the name of the import block (a nested import: import/import/block)
                    string prefix = block.Name + "/";
                    Action<string, string>? done = outer.Progress;
                    Action<BlockProgress>? detail = outer.Detail;
                    options = options with
                    {
                        Progress = done is null ? null : (b, s) => done(prefix + b, s),
                        Detail = detail is null ? null : d => detail(d with { Block = prefix + d.Block }),
                    };
                }

                report = await engine.BuildAsync(doc, options, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Current.Value = before;
            }

            BlockResult? result = report.Blocks.FirstOrDefault(b => b.Block == output.Name);
            if (result?.TakeId is not { } built)
            {
                throw new AmpleException("AMP5401", $"The song '{file}' did not build '{output.Name}': {result?.Message ?? result?.Status ?? "no result"}.");
            }

            if (!bank.GetTake(built).Data.Any(d => d.Role == port)) throw new AmpleException("AMP5402", $"'{output.Name}' of '{file}' gave no output '{port}'.");
            return built;
        }

        // a pair builds its two outputs one after the other (the second mostly from the cache: they share their sources)
        // the inner song builds as it builds alone, with its own version: an ample 3 master gives its float take (limiter and slice done), an ample 2 master its 16-bit take
        string takeId = await Build(source, role).ConfigureAwait(false);
        (string TakeId, string Role)? rightTake = right is { } r ? (await Build(r.Block, r.Role).ConfigureAwait(false), r.Role) : null;
        int stated = AmpleVersions.Of(doc);
        string[] steps = [.. AmpleVersions.Steps.Where(s => s.From >= stated).Select(s => s.Title)];
        // the block types of this song that a step reads differently: the song still sounds as it did (each step writes the old word)
        IReadOnlySet<string> touched = AmpleVersions.TouchedTypes(stated, AmpleVersions.StepsFor(doc.Lines));
        bool everyType = AmpleVersions.TouchesEveryType(stated);
        string[] types = [.. doc.Blocks.Where(b => touched.Contains(b.Type) || (everyType && CurveCalls.HasSpaced(b))).Select(b => b.Type)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        string? older = types.Length == 0 ? null
            : $"AMP5407: '{file}' is ample {stated}; built as ample {stated} (carried to {AmpleVersions.Current}, same sound): {string.Join(", ", types)}.";
        string? note = string.Join('\n', new[] { Differs(file, doc.Project, song), older }.OfType<string>()) is { Length: > 0 } lines ? lines : null;
        // the hash names what was built: the text, and the tempo when the block gave it
        string built = tempo is { } bpm ? text + "\ntempo:" + bpm.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : text;
        if (tempo is not null && song?.Timeline is not null) built += "\ntimeline:" + doc.Project?.Timeline;
        string hash = "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(built)));
        string provenance = System.Text.Json.JsonSerializer.Serialize(new
        {
            song = file,
            text = hash,
            ample = stated,
            steps,
            seed = doc.Project?.MasterSeed,
            tempo = doc.Project?.Tempo,
            output = $"{source.Name}.{role}",
            right = right is { } rr ? $"{rr.Block.Name}.{rr.Role}" : null,
            bars = part is { } b ? $"{b.First}..{b.End}" : null,
            take = takeId,
        });
        long tempoMilli = (long)(((doc.Project?.Tempo ?? 92) * 1000) + 0.5);
        string? cut = part is { } p
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.First} {p.End} {tempoMilli} {doc.Project?.MeterNumerator ?? 4} {doc.Project?.MeterDenominator ?? 4}")
            : null;
        if (part is { } q && doc.Project?.Timeline is not null)
        {
            // bars of several lengths: the part as frames of the take
            SongClock clock = BuildEngine.SongClockOf(doc, outer.Intent);
            cut = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"frames {clock.BarStart(q.First)} {clock.BarStart(q.End)}");
        }

        return new Inner(takeId, role, file, hash, provenance, note, cut, rightTake);
    }

    /// <summary>
    /// The song a block imports, read and parsed for a live play (plan/amplet-render-block/pulse-live.md): the same file, the same tempo rule and the same
    /// output as <see cref="BuildAsync"/>, with no build. Null with the reason when it cannot play live (a pair, an error in the song).
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The import-amplet block.</param>
    /// <param name="songTempo">The tempo of this song (for <c>tempo song</c>), or null.</param>
    /// <param name="parse">How the host parses a song for play.</param>
    /// <param name="why">Why it cannot play live; empty when it can.</param>
    /// <param name="later">The later tempos and meters of this song (for <c>tempo song</c>), or null.</param>
    /// <returns>The path, text, parsed song, the output block and port it plays, and the first bar of the inner song that plays.</returns>
    public static ImportedSong? ForPlay(string projectRoot, SpecData spec, BlockNode block, double? songTempo, Func<string, AmpleDocument> parse, out string why, SongTimeline? later = null)
    {
        ArgumentNullException.ThrowIfNull(parse);
        try
        {
            if (Value(block, "left").Length > 0 || Value(block, "right").Length > 0)
            {
                why = $"{block.Name} plays a pair (left and right): it plays from its take.";
                return null;
            }

            string file = FileOf(block);
            string full = EngineFiles.Resolve(projectRoot, file);
            string text = ProjectPath.ReadImportText(full) ?? throw new AmpleException("AMP5400", $"The song '{file}' that '{block.Name}' imports is missing or unreadable.");
            AmpleDocument doc = parse(text);
            if (doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error || d.Code is "AMP1118" or "AMP1119") is { } error)
            {
                why = $"{block.Name}: the song '{file}' has an error ({error.Code}): it plays from its take.";
                return null;
            }

            if (Value(block, "tempo") == "song" && songTempo is { } t && doc.Project is { } line && (line.Tempo != t || later is not null || line.Timeline is not null))
            {
                // v1: Pulse builds a late source of the song from its text, at the song's own tempo; another tempo plays the take the build makes
                why = $"{block.Name} plays '{file}' at this song's tempo ({t.ToString(System.Globalization.CultureInfo.InvariantCulture)}): it plays from its take.";
                return null;
            }

            (BlockNode source, string role) = OutputOf(doc, spec, block, file);
            (int First, int End)? part = PartOf(block, text, file);
            why = string.Empty;
            return new ImportedSong(Path.GetFullPath(full), text, doc, source.Name, role, part?.First ?? 1) { EndBar = part?.End };
        }
        catch (AmpleException e)
        {
            why = $"{block.Name}: {e.Message} It plays from its take.";
            return null;
        }
    }


    /// <summary>
    /// The bars of the inner song that play (plan 4.5, decision 4): <c>bars a..b</c> (half-open, as the bars operator: 9..17 is bars 9 to 16) or
    /// <c>section "Name"</c> of the song's view, or null for the whole song. A part is cut from the full build, never built as a shorter song.
    /// </summary>
    // a bar of the imported song is FixedAudio.SamplesPerBar of its composition line, or in a song with later tempos or meters what its clock says (BuildAsync)
    private static (int First, int End)? PartOf(BlockNode block, string text, string file)
    {
        string bars = Value(block, "bars").Trim('"'), section = Value(block, "section").Trim('"');
        if (bars.Length > 0 && section.Length > 0) throw new AmpleException("AMP5402", $"'{block.Name}': bars and section name the same thing; write one of them.");
        if (bars.Length > 0)
        {
            string[] ends = bars.Split("..");
            if (ends.Length != 2 || !int.TryParse(ends[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int first)
                || !int.TryParse(ends[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int end)
                || first < 1 || end <= first || end > MaxBar + 1)
            {
                throw new AmpleException("AMP5402", $"'{block.Name}': bars {bars} is not a range of whole bars a..b with 1 <= a < b <= {MaxBar + 1}.");
            }

            return (first, end);
        }

        if (section.Length == 0) return null;
        ViewSection[] sections = [.. ViewLines.Parse(text).Sections];
        ViewSection? found = sections.FirstOrDefault(s => string.Equals(s.Name, section, StringComparison.Ordinal));
        if (found is null)
        {
            string known = sections.Length == 0 ? "it has no sections" : "its sections: " + string.Join(", ", sections.Select(s => s.Name));
            throw new AmpleException("AMP5402", $"The song '{file}' has no section '{section}' ({known}).");
        }

        if (found.At < 1 || found.Length < 1 || found.At != Math.Floor(found.At) || found.Length != Math.Floor(found.Length))
        {
            throw new AmpleException("AMP5402", $"The section '{section}' of '{file}' is not a whole number of bars.");
        }

        return ((int)found.At, (int)(found.At + found.Length));
    }

    /// <summary>AMP5406 when the imported song has another tempo or meter than this song (it keeps its own, decision 5), else null.</summary>
    private static string? Differs(string file, ProjectInfo? inner, ProjectInfo? song)
    {
        if (inner is null || song is null) return null;
        bool later = !Equals(inner.Timeline, song.Timeline), tempo = later || inner.Tempo != song.Tempo;
        bool meter = later || inner.MeterNumerator != song.MeterNumerator || inner.MeterDenominator != song.MeterDenominator;
        if (!tempo && !meter) return null;
        string Of(ProjectInfo p) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Tempo:0.###} bpm in {p.MeterNumerator}/{p.MeterDenominator}")
            + (p.Timeline is null ? string.Empty : " with changes on the way");
        return $"AMP5406: '{file}' plays at its own {Of(inner)}; this song is {Of(song)}.";
    }

    /// <summary>The highest bar a part can name (the tokens' maxBar).</summary>
    private const int MaxBar = 1024;

    /// <summary>The block and port of the inner song that plays: the output parameter (block.port, or a block alone for its audio), or its master.</summary>
    private static (BlockNode Block, string Role) OutputOf(AmpleDocument doc, SpecData spec, BlockNode block, string file, string parameter = "output")
    {
        string output = block.Parameters.LastOrDefault(p => p.Name == parameter)?.Value.Trim().Trim('"') ?? string.Empty;
        BlockNode found;
        string port = "audio";
        if (output.Length == 0)
        {
            found = doc.Blocks.LastOrDefault(b => b.Type == "master" && !b.Skipped)
                ?? throw new AmpleException("AMP5402", $"The song '{file}' has no master: name an output with output <block>.<port>.");
        }
        else
        {
            int dot = output.IndexOf('.', StringComparison.Ordinal);
            string name = dot < 0 ? output : output[..dot];
            if (dot >= 0) port = output[(dot + 1)..];
            found = doc.Blocks.FirstOrDefault(b => b.Name == name && !b.Skipped)
                ?? throw new AmpleException("AMP5402", $"The song '{file}' has no block '{name}'{Nearest(doc.Blocks.Select(b => b.Name), name)}.");
        }

        // the port as the song writes it (audio) or as the take stores it (the master's audio is stored as "master"): the take role is the stored name
        PortSpec? written = spec.Templates.TryGetValue(found.Type, out TemplateSpec? template)
            ? template.Outputs.FirstOrDefault(o => o.Type == "audio" && (o.Stream == port || o.Name == port)) : null;
        return written is null ? throw new AmpleException("AMP5402", $"'{found.Name}' of '{file}' has no audio output '{port}'.") : (found, written.Name);
    }

    private static string Nearest(IEnumerable<string> names, string name)
    {
        string? best = names.Where(n => n.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(n, StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
        return best is null ? string.Empty : $" (did you mean '{best}'?)";
    }
}

/// <summary>The recipe of baked import-amplet blocks, for the writers of the bake flag (server, Studio, CLI): one rule, see <see cref="ImportAmplet.StampRecipes"/>.</summary>
public static class ImportAmpletRecipes
{
    /// <summary>The songs the import-amplet blocks of a song import, every level, once each (see ImportAmplet.ImportedSongs).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="blocks">The blocks of the song (expanded).</param>
    /// <returns>The project path and expanded text of each imported song.</returns>
    public static IReadOnlyList<(string Path, string Text)> ImportedSongs(string projectRoot, SpecData spec, IEnumerable<BlockNode> blocks) =>
        ImportAmplet.ImportedSongs(projectRoot, spec, blocks);

    /// <summary>The text after the bake flag of a block changed: a baked import-amplet block gets its recipe, an unbaked one loses it.</summary>
    /// <param name="text">The song text after the edit.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <returns>The text with the recipes, or the same text.</returns>
    public static string Stamp(string text, string projectRoot, SpecData spec) => ImportAmplet.StampRecipes(text, projectRoot, spec);

    /// <summary>The song an import-amplet block plays, for a live play (see ImportAmplet.ForPlay); null with the reason when it plays from its take.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block.</param>
    /// <param name="songTempo">The tempo of this song, or null.</param>
    /// <param name="parse">How the host parses a song for play.</param>
    /// <param name="why">Why not; empty when it plays live.</param>
    /// <param name="later">The later tempos and meters of this song (for <c>tempo song</c>), or null.</param>
    /// <returns>The song, or null.</returns>
    public static ImportedSong? ForPlay(string projectRoot, SpecData spec, BlockNode block, double? songTempo, Func<string, AmpleDocument> parse, out string why, SongTimeline? later = null) =>
        ImportAmplet.ForPlay(projectRoot, spec, block, songTempo, parse, out why, later);
}

/// <summary>A song an import-amplet block plays live.</summary>
/// <param name="Path">The full path of the song.</param>
/// <param name="Text">The text that was read.</param>
/// <param name="Doc">The song parsed for play (with the tempo the block gives it).</param>
/// <param name="Output">The block whose sound plays.</param>
/// <param name="Port">Its output.</param>
/// <param name="FirstBar">The first bar of the song that plays (1: from the start).</param>
public sealed record ImportedSong(string Path, string Text, AmpleDocument Doc, string Output, string Port, int FirstBar)
{
    /// <summary>Gets the bar after the last one that plays (bars or section: half-open), or null for the rest of the song.</summary>
    public int? EndBar { get; init; }
}
