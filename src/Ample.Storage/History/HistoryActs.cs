using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Storage.BlackBox;

namespace Ample.Storage.History;

/// <summary>Drops (archives) a line. Studio and the line you are on cannot be dropped. Recoverable with <see cref="HistoryService.RestoreLineAsync"/>.</summary>
public sealed class DropLineAct(HistoryService history, string line) : DangerousAct
{
    private string reason = string.Empty;

    /// <inheritdoc />
    public override string Title => $"Drop the branch '{line}'";

    /// <inheritdoc />
    public override string Acceptance => "drop " + line;

    /// <inheritdoc />
    protected override string Kind => "history.line.drop";

    /// <inheritdoc />
    public override ValueTask<DryRunResult> DryRunAsync(CommandContext context, CancellationToken cancellationToken)
    {
        history.CheckDrop(line);
        int own = history.OnlyOn(line).Count;
        return ValueTask.FromResult(new DryRunResult([
            $"The branch '{line}' is put away; nothing is deleted (a clean-up is a separate act).",
            $"{own.ToString(CultureInfo.InvariantCulture)} checkpoint(s) are only on this branch; a later clean-up can remove their content.",
        ], "Nothing is lost by dropping; make a backup before the later cleanup."));
    }

    /// <inheritdoc />
    protected override ValueTask ExecuteCoreAsync(CommandContext context, CancellationToken cancellationToken)
    {
        history.Archive(line, true, reason);
        return ValueTask.CompletedTask;
    }

    /// <summary>Runs the act with the reason recorded.</summary>
    public ValueTask RunAsync(Journal journal, CommandContext context, string actor, string typed, string why, CancellationToken cancellationToken = default)
    {
        reason = why;
        return ExecuteAsync(journal, context, actor, typed, why, cancellationToken);
    }
}

/// <summary>Moves or removes a locked tag.</summary>
public sealed class RetagAct(HistoryService history, string tag, string? newReference) : DangerousAct
{
    private string reason = string.Empty;

    /// <inheritdoc />
    public override string Title => newReference is null ? $"Remove the tag '{tag}'" : $"Move the tag '{tag}' to {Shown(newReference)}";

    /// <inheritdoc />
    public override string Acceptance => (newReference is null ? "remove " : "move ") + tag;

    /// <inheritdoc />
    protected override string Kind => "history.tag.change";

    /// <inheritdoc />
    public override ValueTask<DryRunResult> DryRunAsync(CommandContext context, CancellationToken cancellationToken)
    {
        (string Name, string NodeId, string Reason) current = history.Tags().FirstOrDefault(t => t.Name == tag);
        return current.Name is null
            ? throw new AmpleException("AMP5243", $"There is no tag '{tag}'.")
            : ValueTask.FromResult(new DryRunResult(
                [
                    $"On now: {Shown(current.NodeId)}",
                    newReference is null ? "The tag is removed. The checkpoint stays." : $"Goes to: {Shown(newReference)}",
                    .. current.Reason.Length == 0 ? Array.Empty<string>() : [$"Reason of the tag: {current.Reason}"],
                ],
                "A tag keeps its checkpoint from a clean-up. After this a clean-up can remove the files of the checkpoint it was on."));
    }

    /// <inheritdoc />
    protected override ValueTask ExecuteCoreAsync(CommandContext context, CancellationToken cancellationToken)
    {
        history.MoveTag(tag, newReference is null ? null : history.Resolve(newReference).NodeId, reason);
        return ValueTask.CompletedTask;
    }

    /// <summary>Runs the act with the reason recorded.</summary>
    public ValueTask RunAsync(Journal journal, CommandContext context, string actor, string typed, string why, CancellationToken cancellationToken = default)
    {
        reason = why;
        return ExecuteAsync(journal, context, actor, typed, why, cancellationToken);
    }

    // the message says which checkpoint it is; the id tells two with the same message apart
    private string Shown(string reference)
    {
        NodeInfo node = history.Resolve(reference);
        string id = node.NodeId.Replace("node:", string.Empty, StringComparison.Ordinal)[..8];
        return node.Message.Length == 0 ? id : $"{node.Message} ({id})";
    }
}

/// <summary>Removes the file contents of snapshots that no active line and no tag can reach. Tombstones remain; tags and active lines are never touched.</summary>
public sealed class CleanupAct(HistoryService history) : DangerousAct
{
    private string reason = string.Empty;
    private CleanupPlan? plan;

    /// <inheritdoc />
    public override string Title => "Clean up unreachable history";

    /// <inheritdoc />
    public override string Acceptance => "cleanup";

    /// <inheritdoc />
    protected override string Kind => "history.cleanup";

    /// <inheritdoc />
    public override ValueTask<DryRunResult> DryRunAsync(CommandContext context, CancellationToken cancellationToken)
    {
        plan = history.PlanCleanup();
        static string N(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
        static string Counted(int n, string what) => $"{N(n)} {what}{(n == 1 ? string.Empty : "s")}";

        // the exact bytes too: a plan that changed is told by its text
        static string Size(long bytes) => bytes < 1024 * 1024 ? N(bytes) + " bytes"
            : $"{(bytes / (1024.0 * 1024)).ToString("0.0", CultureInfo.InvariantCulture)} MB ({N(bytes)} bytes)";
        List<string> lines =
        [
            $"{Counted(plan.Nodes.Count, "checkpoint")} without a branch or a tag: the files in {(plan.Nodes.Count == 1 ? "it" : "them")} go, the name stays.",
            $"Removed from the history: {Counted(plan.Blobs.Count, "file")}, {Size(plan.Bytes)}",
        ];
        if (plan.ArchivedLines is { Count: > 0 })
        {
            lines.Add($"Dropped, archived first in .ample/history-archive: {string.Join(", ", plan.ArchivedLines)} ({Counted(plan.ArchivedBlobs?.Count ?? 0, "file")}, {Size(plan.ArchiveBytes)})");
            lines.Add("Bring back restores a branch from that archive. A clean-up never deletes it.");
        }

        string impact = plan.ArchivedLines is { Count: > 0 }
            ? "When the archive cannot be written and checked, nothing is removed. Files that are not of a dropped branch are removed for good: "
                + "make a backup first."
            : "Removed files come back only from a backup.";
        return ValueTask.FromResult(new DryRunResult(lines, impact));
    }

    /// <inheritdoc />
    protected override ValueTask ExecuteCoreAsync(CommandContext context, CancellationToken cancellationToken)
    {
        history.ExecuteCleanup(plan ?? history.PlanCleanup(), reason);
        return ValueTask.CompletedTask;
    }

    /// <summary>Runs the act with the reason recorded.</summary>
    public ValueTask RunAsync(Journal journal, CommandContext context, string actor, string typed, string why, CancellationToken cancellationToken = default)
    {
        reason = why;
        return ExecuteAsync(journal, context, actor, typed, why, cancellationToken);
    }
}
