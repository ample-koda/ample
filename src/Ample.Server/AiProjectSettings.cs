using Ample.Storage.Projects;

namespace Ample.Server;

/// <summary>
/// The assistant settings that count for a project on this computer: what the project file may say (<see cref="AiAssistantSettings"/>) together with what the person accepted here
/// (<see cref="ProjectAccessStore"/>). Everything that decides how much freedom the assistant has reads this, never the file alone (finding 231).
/// </summary>
/// <param name="Assistant">The assistant of the project (see <see cref="AiAssistantSettings"/>).</param>
/// <param name="Mode"><c>unsafe</c> only when the person chose and accepted it on this computer; otherwise the mode of the project.</param>
/// <param name="Acknowledged">When the risks were accepted on this computer.</param>
/// <param name="UnsafeAcknowledged">When the extra risks of the unsafe mode were accepted on this computer.</param>
/// <param name="LinkedAccount">A label of the linked Codex account.</param>
/// <param name="LinkedAt">When it was linked.</param>
internal sealed record AiProjectSettings(
    string Assistant, string Mode, DateTimeOffset? Acknowledged, DateTimeOffset? UnsafeAcknowledged, string? LinkedAccount, DateTimeOffset? LinkedAt)
{
    /// <summary>Gets whether builds of a proposal may reuse takes of the project.</summary>
    public bool ExposeTakebankCache { get; init; } = true;

    /// <summary>Gets whether the web may be used without asking for each search or download.</summary>
    public bool WebWithoutApproval { get; init; }

    /// <summary>The settings of the project file and the consent of this computer, together.</summary>
    internal static AiProjectSettings Of(AiAssistantSettings stored, string root)
    {
        ProjectAccessStore.Record here = ProjectAccessStore.Read(root);
        string mode = here.Unsafe && here.UnsafeAcknowledged is not null ? "unsafe" : AiAssistantSettings.StoredMode(stored.Mode);
        return new(stored.Assistant, mode, here.Acknowledged, here.UnsafeAcknowledged, stored.LinkedAccount, stored.LinkedAt)
        {
            ExposeTakebankCache = stored.ExposeTakebankCache,
            WebWithoutApproval = here.WebWithoutApproval,
        };
    }
}
