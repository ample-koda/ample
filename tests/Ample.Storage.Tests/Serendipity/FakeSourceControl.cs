using Ample.Serendipity;
using Ample.Storage.History;

namespace Ample.Core.Tests.Serendipity;

/// <summary>
/// A second source control system, with other features than AMPLE's (a checkpoint of some files, nothing of promote, drop or tags). It keeps its history in memory
/// and proves that the wizard, the session and the views take a system they do not know.
/// </summary>
internal sealed class FakeSourceControl : ISourceControlProvider, ISourceControl, ISourceControlPartial
{
    private readonly List<NodeInfo> nodes = [];

    public event Action? Changed;

    public string? Why { get; set; }

    public List<string> Calls { get; } = [];

    public string Id => "fake";

    public string Name => "Fake system";

    public string Description => "Only for the tests.";

    public SourceControlFeatures Features { get; init; } = SourceControlFeatures.PartialCommit | SourceControlFeatures.Remotes;

    public string? Unavailable(SourceControlProject project) => Why;

    public Task<SourceControlPlan> PlanSetupAsync(SourceControlProject project, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SourceControlPlan(["song.amplet"], ["nothing else"], "main", nodes.Count == 0 ? [] : ["main"], nodes.Count));

    public Task SetUpAsync(SourceControlProject project, string firstCheckpoint, CancellationToken cancellationToken = default) => Note("setup " + firstCheckpoint, firstCheckpoint);

    public ISourceControl Open(SourceControlProject project) => this;

    public Task<HistorySnapshot> ReadHistoryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new HistorySnapshot("main", false, [new LineInfo("main", "line", nodes.Count == 0 ? string.Empty : nodes[^1].NodeId, false)], [], [.. nodes]));

    public async Task<bool> CheckpointAsync(string message, CancellationToken cancellationToken = default)
    {
        await Note("checkpoint " + message, message);
        return true;
    }

    public async Task<bool> CheckpointAsync(string message, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        await Note($"checkpoint {message}: {string.Join(", ", paths)}", message);
        return true;
    }

    public Task<LineInfo> ForkAsync(string name, string? from, CancellationToken cancellationToken = default) => Task.FromResult(new LineInfo(name, "line", nodes[^1].NodeId, false));

    public Task<bool> GoAsync(string line, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<IReadOnlyDictionary<string, string>> PeekAsync(string reference, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

    public Task<IReadOnlyList<FileChange>> DiffAsync(string before, string after, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<FileChange>>([]);

    public Task<IReadOnlyList<WorkingChange>> WorkingChangesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<WorkingChange>>([new WorkingChange("song.amplet", WorkingChangeKind.Modified)]);

    public Task<string?> SavedTextAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult<string?>("saved");

    private Task Note(string call, string message)
    {
        Calls.Add(call);
        nodes.Add(new NodeInfo("fake:" + nodes.Count, nodes.Count == 0 ? null : nodes[^1].NodeId, "checkpoint", message, DateTimeOffset.UnixEpoch, new Dictionary<string, string>(), false, null));
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
