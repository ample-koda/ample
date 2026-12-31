using System.CommandLine;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;

namespace Ample.Cli;

/// <summary>The <c>ample check</c>, <c>ample lint</c> and <c>ample fmt</c> commands.</summary>
internal static class CheckCommands
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    internal static IReadOnlyList<Command> Create(TextWriter output) => [Check(output), Lint(output), Fmt(output), Migrate(output), FollowSuggest(output)];

    private static Command Check(TextWriter output)
    {
        (Argument<string> file, Option<string> format, Option<string?> root) = Common();
        Option<bool> log = new("--log") { Description = "Also print the log view: the events of log, debug, trace and warn that the song registered (as logging.level says)." };
        Option<string?> logLevel = new("--log-level") { Description = "For this run only: off, warning, info, debug or trace, whatever the song says (implies --log)." };
        Option<string?> assertions = new("--assertions") { Description = "For this run only: on or off, whatever the song says." };
        Command command = new("check", "Validates a song file; exit code 1 when there are errors.") { file, format, root, log, logLevel, assertions };
        command.SetAction(parse =>
        {
            Dictionary<string, string> session = new(StringComparer.Ordinal);
            if (parse.GetValue(logLevel) is { } level) session["logging.level"] = level;
            if (parse.GetValue(assertions) is { } asserted) session["diagnostics.assertions"] = asserted;
            foreach ((string key, string value) in session)
            {
                if (ObservationConfig.Validate(key, value) is not { } problem) continue;
                output.WriteLine(problem);
                return 2;
            }

            bool withLog = parse.GetValue(log) || session.ContainsKey("logging.level");
            return Report(output, parse.GetValue(file)!, parse.GetValue(root), parse.GetValue(format)!, onlyLint: false, withLog, session);
        });
        QualityCreditsCommands.AddQuality(command, output);
        return command;
    }

    private static Command Lint(TextWriter output)
    {
        (Argument<string> file, Option<string> format, Option<string?> root) = Common();
        Command command = new("lint", "Shows only the lint rules (L001 and up) for a song file; exit code 1 when a rule is set to error.") { file, format, root };
        command.SetAction(parse => Report(output, parse.GetValue(file)!, parse.GetValue(root), parse.GetValue(format)!, onlyLint: true));
        return command;
    }

    private static Command Fmt(TextWriter output)
    {
        Argument<string> file = new("file") { Description = "The .amplet or .ampletracker file." };
        Option<bool> check = new("--check") { Description = "Do not write; exit code 1 when the file is not formatted." };
        Option<string?> root = new("--root") { Description = "Old name of --app (works for one more release, with a warning)." };
        Command command = new("fmt", "Rewrites a song file into the canonical form.") { file, check, root };
        command.SetAction(parse =>
        {
            string path = parse.GetValue(file)!;
            if (!File.Exists(path))
            {
                output.WriteLine($"File not found: {path}");
                return 2;
            }

            if (TrackerCommands.IsText(path)) return TrackerCommands.FormatFile(output, path, parse.GetValue(check));
            SpecData spec = Load(parse.GetValue(root));
            string text = File.ReadAllText(path);
            string formatted = Formatter.Format(text, spec);
            bool same = string.Equals(text.Replace("\r\n", "\n", StringComparison.Ordinal), formatted, StringComparison.Ordinal);
            if (parse.GetValue(check))
            {
                output.WriteLine(same ? $"{path}: formatted" : $"{path}: needs formatting");
                return same ? 0 : 1;
            }

            if (!same)
            {
                Ample.Audio.IO.ProjectText.Write(path, formatted);
            }

            output.WriteLine(same ? $"{path}: already formatted" : $"{path}: formatted");
            return 0;
        });
        return command;
    }

    private static Command FollowSuggest(TextWriter output)
    {
        Argument<string> file = new("file") { Description = "A .wav file (a recording with passing cars, a drum loop, ...)." };
        Command command = new("follow-suggest", "Looks at a recording and suggests the settings of a follow block (band, baseline, attack, release); write them in the block to keep them.") { file };
        command.SetAction(parse =>
        {
            string path = parse.GetValue(file)!;
            if (!File.Exists(path))
            {
                output.WriteLine($"File not found: {path}");
                return 2;
            }

            Ample.Audio.Engine.FollowSuggestion s = Ample.Audio.Engine.FollowAnalysis.SuggestFromWav(File.ReadAllBytes(path));
            output.WriteLine($"{path}: the loud moments stand out most in the {s.Band} band ({s.Prominence / 10}% above the background).");
            output.Write(s.ToBlockLines());
            return 0;
        });
        return command;
    }

    private static Command Migrate(TextWriter output)
    {
        Argument<string> file = new("file") { Description = "The .amplet file." };
        Option<bool> write = new("--write") { Description = "Write the migrated song (without it the command only shows what would change)." };
        Option<string?> root = new("--root") { Description = "Old name of --app (works for one more release, with a warning)." };
        Option<string?> newSound = new("--new-sound")
        {
            Description = "Take the new sound of a sound choice (ample 3 to 4) instead of keeping the old one: for every block, or for the blocks named (a,b).",
            Arity = ArgumentArity.ZeroOrOne,
        };
        Command command = new("migrate", "Moves a song to the current AMPLE version: shows the steps and the changed lines first, writes only with --write.") { file, write, root, newSound };
        command.SetAction(parse =>
        {
            string path = parse.GetValue(file)!;
            if (!File.Exists(path))
            {
                output.WriteLine($"File not found: {path}");
                return 2;
            }

            // the components of the song are known, so the old port names of a component instance (in1, mix) are renamed too
            SpecData migrateSpec = Load(parse.GetValue(root));
            string migrateText = File.ReadAllText(path);
            if (Ample.Language.ComponentRegistry.IsComponentFile(path)) return MigrateComponentFile(output, path, migrateText, migrateSpec, parse.GetValue(write));
            // also a module file whose module line has a mistake
            if (Path.GetExtension(path).Equals(Ample.Engine.Modules.ModuleService.Extension, StringComparison.OrdinalIgnoreCase) || ModuleDefinition.Is(migrateText))
            {
                output.WriteLine($"{path}: {AmpleMigration.ModuleRefusal}");
                return 1;
            }

            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(ProjectFolderOf(path), new Ample.Audio.IO.SystemClock());
            (IReadOnlyList<ComponentDefinition> imported, _) = modules.ComponentsForEditors(migrateText.Replace("\r\n", "\n", StringComparison.Ordinal), migrateSpec);
            SongMigrationPlan plan;
            try
            {
                // the sound is kept unless --new-sound is given (owner, 2026-12-19): alone for every block, with names for those blocks
                Func<BlockNode, bool>? takesNew = null;
                if (parse.GetResult(newSound) is not null)
                {
                    HashSet<string> names = [.. (parse.GetValue(newSound) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
                    takesNew = b => names.Count == 0 || names.Contains(b.Name);
                }

                plan = AmpleMigration.Plan(migrateText, migrateSpec, null, imported, null, Ample.Audio.Engine.SetShifts.Resolver(ProjectFolderOf(path)), takesNew,
                    Ample.Audio.Engine.SequencerBends.Resolver(ProjectFolderOf(path)), Ample.Audio.Engine.SfzOffsets.Resolver(ProjectFolderOf(path)));
            }
            catch (InvalidOperationException refused)
            {
                // a migration that cannot be written with the same sound is refused, and the file is left as it is
                output.WriteLine($"{path}: {refused.Message}");
                return 1;
            }

            output.WriteLine($"{path}: written for AMPLE {plan.From}, current is AMPLE {plan.To}.");
            foreach (UpgradeStep step in plan.Steps)
            {
                string types = step.AppliesToEveryType ? "every block" : string.Join(", ", step.TouchedTypes.Order());
                output.WriteLine($"  step {step.From} -> {step.From + 1}: {step.Title} (blocks: {types})");
            }
            IReadOnlySet<string> stale = AmpleVersions.StaleTypes(Load(parse.GetValue(root)), plan.From);
            if (stale.Count > 0) output.WriteLine($"  blocks that changed since AMPLE {plan.From}: {string.Join(", ", stale.Order())}");
            // what each choice writes into its block, exactly, for both: the lines of the text that change
            Func<string, int, int> shifts = Ample.Audio.Engine.SetShifts.Resolver(ProjectFolderOf(path));
            IReadOnlyList<ChoiceDiff> edits = plan.Choices.Count == 0 ? [] : AmpleMigration.ChoiceDiffs(migrateText, migrateSpec, imported, shifts,
                Ample.Audio.Engine.SequencerBends.Resolver(ProjectFolderOf(path)), Ample.Audio.Engine.SfzOffsets.Resolver(ProjectFolderOf(path)));
            foreach (SoundChoice choice in plan.Choices)
            {
                string how = choice.NewSound ? "takes the new sound" : "keeps its sound (--new-sound " + choice.Block + " takes the new one)";
                output.WriteLine($"  sound choice: {choice.Block} {how}: {choice.Step.Title}");
                if (choice.Question.Length > 0) output.WriteLine($"      {choice.Question}");
                if (edits.FirstOrDefault(e => e.Block == choice.Block && ReferenceEquals(e.Step, choice.Step)) is not { } edit) continue;
                foreach (string line in edit.Lines(false)) output.WriteLine($"      keep old sound:  {line}");
                foreach (string line in edit.Lines(true)) output.WriteLine($"      new sound:       {line}");
            }

            if (!plan.Changed)
            {
                output.WriteLine("Nothing to change.");
                return 0;
            }

            foreach (LineChange change in plan.Changes)
            {
                if (change.HasBefore) output.WriteLine($"  {change.Line,4} - {change.Before}");
                if (change.HasAfter) output.WriteLine($"  {change.Line,4} + {change.After}");
            }

            if (!parse.GetValue(write))
            {
                output.WriteLine("Not written: run again with --write to apply.");
                return 0;
            }

            // a file with CRLF line ends keeps them (the plan works on LF)
            Ample.Audio.IO.ProjectText.Write(path, migrateText.Contains("\r\n", StringComparison.Ordinal) ? plan.Text.Replace("\n", "\r\n", StringComparison.Ordinal) : plan.Text);
            output.WriteLine("Written.");
            return 0;
        });
        return command;
    }

    // a component file: the steps are written into the calls of its processes and the ample line is set; the same checked result as for a song
    private static int MigrateComponentFile(TextWriter output, string path, string text, SpecData spec, bool write)
    {
        ComponentMigrationPlan plan;
        try
        {
            plan = ComponentFileMigration.Plan(text, spec);
        }
        catch (InvalidOperationException refused)
        {
            output.WriteLine($"{path}: {refused.Message}");
            return 1;
        }

        output.WriteLine($"{path}: written for AMPLE {plan.From}, current is AMPLE {plan.To}.");
        if (!plan.Changed)
        {
            output.WriteLine("Nothing to change.");
            return 0;
        }

        foreach (LineChange change in plan.Changes)
        {
            if (change.HasBefore) output.WriteLine($"  {change.Line,4} - {change.Before}");
            if (change.HasAfter) output.WriteLine($"  {change.Line,4} + {change.After}");
        }

        if (plan.Sealed) output.WriteLine("The file has a seal: after this it no longer matches the file. Seal the component again (`ample component seal`) when you are happy with it.");
        if (!write)
        {
            output.WriteLine("Not written: run again with --write to apply.");
            return 0;
        }

        Ample.Audio.IO.ProjectText.Write(path, text.Contains("\r\n", StringComparison.Ordinal) ? plan.Text.Replace("\n", "\r\n", StringComparison.Ordinal) : plan.Text);
        output.WriteLine("Written.");
        return 0;
    }

    private static (Argument<string>, Option<string>, Option<string?>) Common() =>
    (
        new Argument<string>("file") { Description = "The .amplet file." },
        new Option<string>("--format") { Description = "Output format: text or json.", DefaultValueFactory = _ => "text" },
        new Option<string?>("--root") { Description = "Old name of --app (works for one more release, with a warning)." }
    );

    /// <summary>The project folder of a song: the folder above it that has .ample, or the folder of the song (project files such as a note bake are relative to it).</summary>
    internal static string ProjectFolderOf(string path)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return Ample.Storage.Projects.ProjectLayout.ProjectAbove(folder) ?? folder;
    }

    private static SpecData Load(string? root) => (root is null ? SpecRoot.Find() : SpecRoot.At(root)).LoadSpecData();

    private static int Report(TextWriter output, string path, string? root, string format, bool onlyLint, bool withLog = false, IReadOnlyDictionary<string, string>? session = null)
    {
        if (!File.Exists(path))
        {
            output.WriteLine($"File not found: {path}");
            return 2;
        }

        if (TrackerCommands.IsText(path)) return TrackerCommands.CheckFile(output, path, strict: false, string.Equals(format, "json", StringComparison.Ordinal), CancellationToken.None);
        string folder = ProjectFolderOf(path);
        AmpleDocument doc;
        if (Ample.Language.ComponentRegistry.IsComponentFile(path))
        {
            // a file of components has no project line; its imports are found from the project folder, like the editor does
            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(folder, new Ample.Audio.IO.SystemClock());
            modules.ObservationSession = session;
            doc = Parser.Parse(File.ReadAllText(path), Load(root), modules.ComponentFileOptions());
        }
        else
        {
            using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(folder, new Ample.Audio.IO.SystemClock());
            modules.ObservationSession = session;
            modules.ReadsBlocks = true;
            doc = modules.ParseExpanded(File.ReadAllText(path), Load(root));
        }

        List<Diagnostic> list = [.. doc.Diagnostics.Where(d => !onlyLint || d.Code.StartsWith('L'))];
        if (string.Equals(format, "json", StringComparison.Ordinal))
        {
            output.WriteLine(JsonSerializer.Serialize(list.Select(d => new { d.Code, Severity = d.Severity.ToString().ToLowerInvariant(), d.Line, d.Col, d.EndCol, d.Message, d.Hint }), JsonOptions));
        }
        else
        {
            foreach (Diagnostic d in list)
            {
                output.WriteLine($"{path}:{d.Line}:{d.Col}: {d.Severity.ToString().ToLowerInvariant()} {d.Code} {d.Message}");
                if (d.Hint.Length > 0)
                {
                    output.WriteLine($"  hint: {d.Hint}");
                }
            }

            output.WriteLine(list.Count == 0 ? $"{path}: no problems" : $"{path}: {list.Count(d => d.Severity == Severity.Error)} error(s), {list.Count(d => d.Severity != Severity.Error)} other");
        }

        if (withLog) WriteLog(output, path, doc.Observations, string.Equals(format, "json", StringComparison.Ordinal));
        return list.Any(d => d.Severity == Severity.Error) ? 1 : 0;
    }

    /// <summary>The log view after the diagnostics: one line per event; with JSON one object per line (JSON lines), so a tool can read them as they come.</summary>
    private static void WriteLog(TextWriter output, string path, IReadOnlyList<LogEvent> events, bool json)
    {
        JsonSerializerOptions line = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        foreach (LogEvent e in events)
        {
            string level = e.Level.ToString().ToLowerInvariant();
            if (json)
            {
                IEnumerable<string> stack = e.Stack.Select(f => f.Name + (f.Instance is null ? string.Empty : " in " + f.Instance));
                var entry = new { log = level, e.Code, e.Message, e.Hint, context = Ample.Language.ObsRedactor.ParseContext(e.ContextJson), origin = e.Site?.Origin, line = e.Site?.Line, col = e.Site?.Col, stack };
                output.WriteLine(JsonSerializer.Serialize(entry, line));
                continue;
            }

            string where = e.Site is null ? path : e.Site.Origin == "song" ? $"{path}:{e.Site.Line}:{e.Site.Col}" : $"{e.Site.Origin}:{e.Site.Line}";
            output.WriteLine($"{where}: {level} {e.Message}{(e.Code is null ? string.Empty : " [" + e.Code + "]")}{(e.ContextJson is null ? string.Empty : " " + e.ContextJson)}");
        }

        if (!json) output.WriteLine($"{path}: {events.Count} log event(s)");
    }
}
