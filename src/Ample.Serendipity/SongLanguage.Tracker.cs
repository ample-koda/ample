using Ample.Language;

namespace Ample.Serendipity;

/// <content>The help for a <c>.ampletracker</c> file: one text without a song around it. The answers are those of the language server.</content>
public sealed partial class SongLanguage
{
    /// <summary>Gets the path of the tracker file this editor holds, or null for a song or a component file.</summary>
    public string? TrackerFile { get; init; }

    private static (IReadOnlyList<CodeCompletion> Items, int WordStart) TrackerCompletions(IReadOnlyList<CompletionItem> items, int col) =>
        ([.. items.Select(i => new CodeCompletion(i.Label, i.Kind, i.Detail, i.Insert ?? i.Label))], items.Count > 0 && items[0].Replace is { } at ? at.From : col);

    private static CodeTarget Target(Location at, string? file = null) => new(at.Line, at.Col, at.EndCol, file);

    private CodeTarget? TrackerDefinition(string text, int line, int col)
    {
        if (TrackerFile is not null) return TrackerLanguage.DefinitionInFile(text, line, col) is { } here ? Target(here) : null;
        return TrackerLanguage.DefinitionAt(Model(text), line, col) is { File: { } file } there ? Target(there.At, file) : null;
    }

    private (string Name, CodeTarget At)? TrackerName(string text, int line, int col)
    {
        (string Name, Location At)? found = TrackerFile is not null ? TrackerLanguage.NameInFile(text, line, col) : TrackerLanguage.NameAt(Model(text), line, col);
        return found is { } name ? (name.Name, Target(name.At)) : null;
    }

    // a rename that also changes another file is refused here: this gives back one text, and half a rename breaks the song
    private (string? NewText, string? Error) RenameTracker(string text, int line, int col, string name)
    {
        TrackerRename? made = TrackerFile is { } file ? TrackerLanguage.RenameInFile(text, file, line, col, name) : TrackerLanguage.Rename(Model(text), line, col, name);
        if (made is null) return (null, "There is no name of the module here.");
        if (made.Error is not null) return (null, made.Error);
        if (TrackerFile is not null) return (Edits.Apply(text, made.InFile), null);
        return made.File is null
            ? (Edits.Apply(text, made.Song), null)
            : (null, $"The name stands in \"{made.File}\". Open that file and rename it there; then change the lists of this song.");
    }
}
