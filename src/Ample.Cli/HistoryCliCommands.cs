using System.CommandLine;
using System.Globalization;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Docs;
using Ample.Engine.Modules;
using Ample.Language;
using Ample.Storage.BlackBox;
using Ample.Storage.History;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Cli;

/// <summary>
/// The commands of AMPLE Flux, the source control of AMPLE: history, checkpoint, tag, fork, go, peek, merge, promote, drop, cleanup. Each is a
/// command of its own (<c>ample checkpoint</c>, as before) and the same command under <c>ample flux</c>, which adds <c>status</c>.
/// </summary>
internal static class HistoryCliCommands
{
    private static readonly PhysicalFileSystem Fs = new();
    private static readonly SystemClock Clock = new();

    /// <summary>The name and the line of AMPLE Flux, as the help shows them.</summary>
    internal const string FluxLine = "AMPLE FLUX — Try anything, keep everything.";

    /// <summary>The commands at the top (as before) and the same ones under <c>flux</c>.</summary>
    internal static IReadOnlyList<Command> Create(TextWriter output) => [.. Verbs(output), Flux(output)];

    // ample flux: the same commands, made a second time (a command has one place in the tree), so they cannot differ from the ones at the top
    private static Command Flux(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Command status = new("status", "Says the branch you work on, its newest checkpoint and whether there are changes without a checkpoint.") { project };
        status.SetAction(async (p, t) => await StatusAsync(output, p.GetValue(project), t));

        Command flux = new("flux", $"{FluxLine} The source control of AMPLE: checkpoints, branches, tags and merges of a project.") { status };
        foreach (Command verb in Verbs(output)) flux.Subcommands.Add(verb);
        return flux;
    }

    // Status only reads: the project and its history are opened to read, so asking makes no file, no lock and no history (the other commands open the history
    // to write, which makes the first checkpoint of a project that has none).
    private static async Task<int> StatusAsync(TextWriter output, string? projectFolder, CancellationToken cancellationToken)
    {
        try
        {
            string root = Path.GetFullPath(projectFolder ?? Directory.GetCurrentDirectory());
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, root, readOnly: true, cancellationToken);
            if (HistoryService.OpenForReading(Fs, Clock, root) is not { } h)
            {
                if (!HistoryService.HasNone(Fs, root))
                {
                    (bool completes, string reason) = HistoryService.WhyNotRead(Fs, root);
                    output.WriteLine(completes
                        ? $"The history of this project cannot be read yet: {reason}. `ample history` completes it. Nothing was changed."
                        : $"The history of this project could not be read ({reason.TrimEnd('.', ' ')}). Nothing was changed.");
                    return 1;
                }

                output.WriteLine("No history yet: this project has no checkpoint. `ample flux checkpoint -m \"...\"` makes the first one.");
                return 0;
            }

            IReadOnlyList<NodeInfo> log = h.Log(h.CurrentLine, 1);
            NodeInfo? newest = log.Count > 0 ? log[0] : null;
            output.WriteLine($"Working on: {h.CurrentLine}");
            output.WriteLine(newest is null ? "Newest checkpoint: none" : $"Newest checkpoint: {Short(newest.NodeId)}  {newest.At:u}  {newest.Message}");
            output.WriteLine(await h.IsDirtyAsync(cancellationToken)
                ? "Changes without a checkpoint: yes (ample flux checkpoint -m \"...\" keeps them)"
                : "Changes without a checkpoint: no");
            return 0;
        }
        catch (AmpleException ex)
        {
            output.WriteLine($"{ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
    }

    private static IReadOnlyList<Command> Verbs(TextWriter output)
    {
        Option<string?> project = new("--project") { Description = "The project folder (default: the current folder)." };
        Option<string> reason = new("--reason") { Description = "Why (recorded in the black box).", DefaultValueFactory = _ => string.Empty };
        Option<string> accept = new("--accept") { Description = "The exact acceptance text for a dangerous act.", DefaultValueFactory = _ => string.Empty };
        Option<string> message = new("-m") { Description = "Message.", DefaultValueFactory = _ => "checkpoint" };
        Option<string?> from = new("--from") { Description = "A branch, tag or checkpoint." };
        Option<bool> yes = new("--yes") { Description = "Do it (without it you only see the preview)." };
        Argument<string> name = new("name") { Description = "The name of a branch or tag, or the number of a checkpoint." };

        Command history = new("history", "Shows the branches and the newest checkpoints of the current branch.") { project };
        history.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            output.WriteLine($"Working on: {h.CurrentLine}{(await h.IsDirtyAsync(t) ? " (changes without a checkpoint)" : string.Empty)}");
            foreach (LineInfo l in h.Lines())
            {
                output.WriteLine($"  {l.Name,-12} {l.Kind,-7} head {Short(l.Head)}{(l.Archived ? "  (dropped)" : string.Empty)}");
            }

            foreach ((string tag, string node, string why) in h.Tags())
            {
                output.WriteLine($"  tag {tag} -> {Short(node)}  {why}");
            }

            foreach (NodeInfo n in h.Log(h.CurrentLine, 10))
            {
                output.WriteLine($"  {Short(n.NodeId)}  {n.At:u}  {n.Kind,-10} {n.Message}");
            }

            return 0;
        }));

        Command checkpoint = new("checkpoint", "Makes a checkpoint of the sources (nothing happens when nothing changed).") { project, message };
        checkpoint.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            NodeInfo? n = await h.CheckpointAsync(p.GetValue(message)!, t);
            output.WriteLine(n is null ? "Nothing changed since the last checkpoint." : $"Checkpoint {Short(n.NodeId)} on {h.CurrentLine}.");
            return 0;
        }));

        Command tag = new("tag", "Creates a locked tag.") { name, project, from, reason };
        tag.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            await h.TagAsync(p.GetValue(name)!, p.GetValue(from) ?? h.CurrentLine, p.GetValue(reason)!, t);
            output.WriteLine($"Tagged {p.GetValue(name)}.");
            return 0;
        }));

        Command fork = new("fork", "Creates a new branch (default: at the newest checkpoint of the current branch).") { name, project, from };
        fork.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            LineInfo l = await h.ForkAsync(p.GetValue(name)!, p.GetValue(from), t);
            output.WriteLine($"Branch {l.Name} created at {Short(l.Head)}. Use 'ample go {l.Name}' to work on it.");
            return 0;
        }));

        Command go = new("go", "Switches the working files to a branch (work without a checkpoint gets one first).") { name, project };
        go.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            await h.GoAsync(p.GetValue(name)!, t);
            output.WriteLine($"Now on {p.GetValue(name)}.");
            WriteSamples(output, h.SampleChanges("line:" + p.GetValue(name), t));
            return 0;
        }));

        Option<string?> file = new("--file") { Description = "Print this file of the checkpoint." };
        Command peek = new("peek", "Looks at a branch, tag or checkpoint without changing anything.") { name, project, file };
        peek.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            IReadOnlyDictionary<string, string> files = await h.PeekAsync(p.GetValue(name)!, t);
            string? want = p.GetValue(file);
            if (want is null)
            {
                foreach ((string path, string text) in files)
                {
                    output.WriteLine($"{path}  ({text.Length.ToString(CultureInfo.InvariantCulture)} chars)");
                }

                WriteSamples(output, h.SampleChanges(p.GetValue(name)!, t));
            }
            else
            {
                output.WriteLine(files.TryGetValue(want, out string? text) ? text : $"AMP5243: {want} is not in that checkpoint.");
            }

            return want is not null && !files.ContainsKey(want) ? 1 : 0;
        }));

        Option<string> to = new("--to") { Description = "Target branch.", DefaultValueFactory = _ => "studio" };
        Option<string> source = new("--source") { Description = "Source branch.", DefaultValueFactory = _ => "garage" };
        Command promote = new("promote", "Shows what replacing a branch with another would change; --yes does it.") { project, source, to, yes };
        promote.SetAction(async (p, t) => await Run(output, p.GetValue(project), async h =>
        {
            IReadOnlyList<FileChange> changes = h.PreviewPromote(p.GetValue(source)!, p.GetValue(to)!);
            foreach (FileChange c in changes)
            {
                output.WriteLine($"  {c.Change,-8} {c.Path}");
            }

            output.WriteLine($"{changes.Count.ToString(CultureInfo.InvariantCulture)} change(s) if {p.GetValue(source)} replaces {p.GetValue(to)}.");
            foreach (NodeInfo own in changes.Count == 0 ? [] : h.OnlyOnPromoted(p.GetValue(source)!, p.GetValue(to)!))
            {
                output.WriteLine($"  only on {p.GetValue(to)}: {Short(own.NodeId)} {own.Message}");
            }

            if (changes.Count > 0 && h.CurrentLine == p.GetValue(to) && await h.IsDirtyAsync(t))
            {
                output.WriteLine($"  only on {p.GetValue(to)}: changes that are not in a checkpoint yet");
            }

            if (p.GetValue(yes))
            {
                NodeInfo n = await h.PromoteAsync(p.GetValue(source)!, p.GetValue(to)!, cancellationToken: t);
                output.WriteLine($"Promoted: {p.GetValue(to)} is now {Short(n.NodeId)}. The old checkpoint stays in the history.");
            }

            return 0;
        }));

        Command drop = new("drop", "Drops (archives) a branch. Without --accept you see the dry run.") { name, project, accept, reason };
        drop.SetAction(async (p, t) => await RunAct(output, p.GetValue(project), p.GetValue(accept)!, p.GetValue(reason)!, (h, journal, context) =>
        {
            DropLineAct act = new(h, p.GetValue(name)!);
            return (act.Acceptance, act.DryRunAsync(context, t).AsTask(), () => act.RunAsync(journal, context, "cli", p.GetValue(accept)!, p.GetValue(reason)!, t).AsTask());
        }));

        Command cleanup = new("cleanup", "Removes unreachable history content. Without --accept you see the dry run.") { project, accept, reason };
        cleanup.SetAction(async (p, t) => await RunAct(output, p.GetValue(project), p.GetValue(accept)!, p.GetValue(reason)!, (h, journal, context) =>
        {
            CleanupAct act = new(h);
            return (act.Acceptance, act.DryRunAsync(context, t).AsTask(), () => act.RunAsync(journal, context, "cli", p.GetValue(accept)!, p.GetValue(reason)!, t).AsTask());
        }));

        return [history, checkpoint, tag, fork, go, peek, Merge(output, project, yes), promote, drop, cleanup];
    }

    private static Command Merge(TextWriter output, Option<string?> project, Option<bool> yes)
    {
        Argument<string> branch = new("branch") { Description = "The branch whose changes come into the open one." };
        Option<string[]> take = new("--take")
        {
            Description = "A block (or file) that both branches changed: take it from the other branch.",
            AllowMultipleArgumentsPerToken = true,
        };
        Option<string[]> keep = new("--keep")
        {
            Description = "A block (or file) that both branches changed: keep it as it is here.",
            AllowMultipleArgumentsPerToken = true,
        };
        Option<bool> withErrors = new("--with-errors")
        {
            Description = "Merge also when the merged song has errors that neither branch had (they are listed first).",
        };
        Command merge = new("merge", "Shows what a branch brings into the open one, block by block; --yes does it.") { branch, project, take, keep, withErrors, yes };
        merge.SetAction(async (p, t) => await WithHistory(output, p.GetValue(project), async (h, _, context) =>
        {
            MergeSides sides = await h.ReadMergeAsync(p.GetValue(branch)!, t);
            SpecData spec = SpecRoot.Find().LoadSpecData();
            using ModuleService modules = ModuleService.WithUserLibrary(context.ProjectRoot, Clock);
            ProjectMerge plan = ProjectMerge.Of(sides, (text, files) => Parser.Parse(text, spec, modules.SnapshotOptions(text, spec, files)));
            if (plan.ChangesNothing)
            {
                output.WriteLine($"{sides.To} has everything of {sides.From} already.");
                return 0;
            }

            foreach (MergeArrival a in plan.Arrivals) output.WriteLine($"  {a.Change,-8} {a.What}{(a.What == a.Path ? string.Empty : "  (" + a.Path + ")")}");
            HashSet<string> taken = [.. p.GetValue(take) ?? []], kept = [.. p.GetValue(keep) ?? []];
            bool Names(HashSet<string> names, MergeChoice c) => names.Contains(c.What) || names.Contains(c.Path + ":" + c.What);
            int open = 0;
            foreach (MergeChoice c in plan.Choices)
            {
                bool one = Names(taken, c), other = Names(kept, c);
                if (one == other) open++;
                output.WriteLine($"  both     {c.What}{(c.Key is null ? string.Empty : "  (" + c.Path + ")")}: {(one == other ? "choose with --take or --keep" : one ? sides.From : sides.To)}");
            }

            string[] unknown = [.. taken.Concat(kept).Where(n => !plan.Choices.Any(c => n == c.What || n == c.Path + ":" + c.What))];
            if (unknown.Length > 0) throw new AmpleException("AMP5243", $"Not changed on both branches: {string.Join(", ", unknown)}.");
            IReadOnlyDictionary<string, string> merged = plan.Files(new HashSet<MergeChoice>(plan.Choices.Where(c => Names(taken, c))));
            IReadOnlyList<string> errors = plan.NewErrors(merged);
            foreach (string error in errors) output.WriteLine($"  error    {error}");
            if (!p.GetValue(yes)) return 0;
            if (open > 0)
            {
                output.WriteLine($"Nothing was merged: {open.ToString(CultureInfo.InvariantCulture)} to choose.");
                return 1;
            }

            // --yes says "do what the preview shows", not "also with a song that is broken by it": that is asked for by its own name, by a person and by a script alike
            if (errors.Count > 0 && !p.GetValue(withErrors))
            {
                string count = errors.Count == 1 ? "1 new error" : errors.Count.ToString(CultureInfo.InvariantCulture) + " new errors";
                output.WriteLine($"Nothing was merged: the merged song has {count}. Repair them on one of the branches, or merge with --with-errors.");
                return 1;
            }

            NodeInfo made = await h.MergeAsync(sides, merged, t);
            output.WriteLine($"Merged {sides.From} into {sides.To}: {Short(made.NodeId)}.");
            return 0;
        }));
        return merge;
    }

    private static string Short(string id) => id.Length > 14 ? id[..14] : id;

    private static async Task<int> Run(TextWriter output, string? projectFolder, Func<HistoryService, Task<int>> action) =>
        await WithHistory(output, projectFolder, (h, journal, context) => action(h));

    private static async Task<int> RunAct(TextWriter output, string? projectFolder, string accept, string reason, Func<HistoryService, Journal, CommandContext, (string Acceptance, Task<DryRunResult> Dry, Func<Task> Run)> make) =>
        await WithHistory(output, projectFolder, async (h, journal, context) =>
        {
            (string acceptance, Task<DryRunResult> dry, Func<Task> run) = make(h, journal, context);
            DryRunResult result = await dry;
            foreach (string line in result.Impact)
            {
                output.WriteLine("  " + line);
            }

            output.WriteLine(result.BackupSuggestion);
            if (accept.Length == 0)
            {
                output.WriteLine($"Dry run only. To do it, add: --accept \"{acceptance}\" --reason \"why\"");
                return 0;
            }

            await run();
            output.WriteLine("Done. A tombstone was written to the black box.");
            return 0;
        });

    private static void WriteSamples(TextWriter output, IReadOnlyList<FileChange>? changes)
    {
        foreach (FileChange sample in changes ?? [])
        {
            output.WriteLine($"  sample {sample.Path}: {(sample.Change == "removed" ? "missing" : "another file than in that checkpoint")}");
        }
    }

    private static async Task<int> WithHistory(TextWriter output, string? projectFolder, Func<HistoryService, Journal, CommandContext, Task<int>> action)
    {
        try
        {
            string root = Path.GetFullPath(projectFolder ?? Directory.GetCurrentDirectory());
            using OpenProject open = await ProjectStore.OpenAsync(Fs, Clock, root);
            using Journal journal = await Journal.OpenAsync(Fs, Clock, root, open.Manifest.Id.ToString("D"));
            CommandContext context = new(Fs, root, Clock);
            CommandBus bus = new(journal, context, "cli");
            HistoryService history = await HistoryService.OpenAsync(Fs, Clock, root, Takebank.Open(Fs, Clock, root), bus);
            return await action(history, journal, context);
        }
        catch (AmpleException ex)
        {
            output.WriteLine($"{ex.DiagnosticCode}: {ex.Message}");
            return 1;
        }
    }
}
