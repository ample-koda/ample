using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The learned controllers of a project where the web keeps them: the key <c>learn</c> of <c>.ample/ui-state.json</c>, in one format for both. The bindings the
/// Studio had in its own settings go there once; the old copy stays in the settings.
/// </summary>
public static class LearnStore
{
    /// <summary>How deep the text of the mappings may go (a field this version does not know can have fields of its own).</summary>
    internal const int MaxDepth = 16;

    /// <summary>The key of the bindings in the project.</summary>
    public const string Key = "learn";

    /// <summary>The key that says the bindings of the Studio's settings were taken over (the web leaves it as it is).</summary>
    public const string MovedKey = "learnFromStudio";

    /// <summary>Reads the bindings of a project, and takes the old ones of the Studio's settings over when that was not done yet.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="old">The text the settings had for this project, or null.</param>
    /// <param name="mayWrite">Whether the project may be written.</param>
    /// <returns>The bindings, and why they could not be saved.</returns>
    public static (KnobLearnState State, string? Error) Load(string projectRoot, string? old, bool mayWrite)
    {
        KnobLearnState state = new();
        state.Load(ProjectUiState.LoadKey(projectRoot, Key)?.ToJsonString());
        if (string.IsNullOrWhiteSpace(old) || ProjectUiState.LoadKey(projectRoot, MovedKey) is not null) return (state, null);
        KnobLearnState before = new();
        before.Load(old);
        bool added = state.AddMissing(before);   // what the project says itself counts first
        if (!mayWrite) return (state, null);
        string? error = added ? Save(projectRoot, state) : null;
        error ??= ProjectUiState.SaveKey(projectRoot, MovedKey, JsonValue.Create(true)).Error;   // last: without it the next start does it again
        return (state, error);
    }

    /// <summary>Writes the bindings of a project.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="state">The bindings.</param>
    /// <returns>Why not, or null.</returns>
    public static string? Save(string projectRoot, KnobLearnState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return ProjectUiState.SaveKey(projectRoot, Key, JsonNode.Parse(state.Serialize(), documentOptions: new JsonDocumentOptions { MaxDepth = MaxDepth })).Error;
    }
}
