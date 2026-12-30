using System.Text.Json;
using Ample.Storage.BlackBox;

namespace Ample.Serendipity;

/// <summary>Which group of records the Redux tab shows.</summary>
public enum ReduxFilter
{
    /// <summary>Everything in the black box.</summary>
    All,

    /// <summary>The moments: saves, builds, project open and close, closing with changes, replace all, big pastes, drafts.</summary>
    Moments,

    /// <summary>Typing and graphical edits.</summary>
    Steps,

    /// <summary>Undo and redo.</summary>
    UndoRedo,

    /// <summary>What other parts of AMPLE wrote (commands, builds of the server, the assistant).</summary>
    Other,
}

/// <summary>One line of the Redux tab, read from one record of the black box.</summary>
/// <param name="Seq">The sequence number of the record.</param>
/// <param name="ArId">The AR number people use to name it ("AR-000123").</param>
/// <param name="At">When it happened (UTC).</param>
/// <param name="Kind">The kind for people ("Typing", "Replace all", or the journal kind of another record).</param>
/// <param name="StudioKind">The Studio step kind, or null for a record that another part of AMPLE wrote.</param>
/// <param name="Path">The project-relative file it is about, or empty.</param>
/// <param name="Description">What happened.</param>
/// <param name="Payload">The payload as it is stored (searched as well).</param>
public sealed record ReduxEntry(long Seq, string ArId, DateTimeOffset At, string Kind, ReduxKind? StudioKind, string Path, string Description, string Payload)
{
    private const string StudioPrefix = "studio.step.";

    /// <summary>
    /// Gets a value indicating whether it only says that an act of the history or a change of a file went well: the line of its start says it already.
    /// </summary>
    public bool Repeats { get; private init; }

    /// <summary>Reads one journal record. A payload that is not what a Studio step writes is shown with what can be read.</summary>
    /// <param name="record">The record.</param>
    /// <returns>The line.</returns>
    public static ReduxEntry From(JournalRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (HistoryEntry(record) is { } act) return act;
        string path = string.Empty, description = string.Empty, moved = string.Empty;
        ReduxKind? studio = null;
        if (record.Kind.StartsWith(StudioPrefix, StringComparison.Ordinal)
            && Enum.TryParse(record.Kind[StudioPrefix.Length..], ignoreCase: true, out ReduxKind parsed) && Enum.IsDefined(parsed))
        {
            studio = parsed;
        }

        try
        {
            using JsonDocument json = JsonDocument.Parse(record.PayloadJson ?? "{}");
            if (json.RootElement.ValueKind == JsonValueKind.Object)
            {
                path = Text(json.RootElement, "path");
                description = Text(json.RootElement, "description");
                if (Text(json.RootElement, "destination") is { Length: > 0 } destination) (path, moved) = (destination, "from " + Text(json.RootElement, "source"));
            }
        }
        catch (JsonException)
        {
            // a damaged payload: the line still shows its number, time and kind
        }

        string? fileAct = FileAct(record.Kind);
        string kind = studio is { } k ? KindName(k) : fileAct ?? record.Kind;
        if (fileAct is not null) description = record.Phase is "start" or "ok" ? moved : record.Phase + (record.Error is { Length: > 0 } error ? ": " + error : string.Empty);
        else if (description.Length == 0) description = studio is null ? record.Phase : kind;
        return new ReduxEntry(record.Seq, record.CompactArId, record.At, kind, studio, path, description, record.PayloadJson ?? string.Empty)
        {
            Repeats = fileAct is not null && record.Phase == "ok",
        };
    }

    // what a command did to the files of the project, in words, or null when the record is about something else
    private static string? FileAct(string kind) => kind switch
    {
        "file.write" => "File written",
        "file.delete" => "File deleted",
        "file.import" => "File imported",
        "file.restore" => "File put back",
        "file.move" => "File moved",
        "folder.create" => "Folder created",
        "folder.delete" => "Folder deleted",
        "folder.move" => "Folder moved",
        "project.settings" => "Settings changed",
        _ => null,
    };

    // an act of the history in words, or null when the record is about something else
    private static ReduxEntry? HistoryEntry(JournalRecord record)
    {
        const string Danger = "dangerous:";
        bool dangerous = record.Kind.StartsWith(Danger, StringComparison.Ordinal);
        (string Kind, string Field)? named = (dangerous ? record.Kind[Danger.Length..] : record.Kind) switch
        {
            "history.checkpoint" => ("Checkpoint", "message"),
            "history.fork" => ("New branch", "name"),
            "history.go" => ("Go to branch", "line"),
            "history.tag" => ("Tag", "name"),
            "history.merge" => ("Merged", "from"),
            "history.promote" => ("Main branch", "from"),
            "history.line.restore" => ("Branch brought back", "name"),
            "history.line.rename" => ("Branch renamed", "to"),
            "history.restore" => ("Checkpoint restored", "node"),
            "history.line.drop" => ("Branch dropped", "name"),
            "history.tag.change" => ("Tag changed", "name"),
            "history.cleanup" => ("History cleaned up", "name"),
            _ => null,
        };
        if (named is not { } words) return null;
        string what = string.Empty, reason = string.Empty;
        try
        {
            using JsonDocument json = JsonDocument.Parse(record.PayloadJson ?? "{}");
            if (json.RootElement.ValueKind == JsonValueKind.Object)
            {
                what = Text(json.RootElement, dangerous ? "title" : words.Field);
                if (dangerous) reason = Text(json.RootElement, "reason");
            }
        }
        catch (JsonException)
        {
            // a damaged payload: the line still shows its number, time and kind
        }

        if (words.Field == "node") what = HistoryModel.ShortId(what);
        if (reason.Length > 0) what += $" ({reason})";
        if (record.Phase is not ("start" or "ok" or "tombstone")) what = $"{what} · {record.Phase}{(record.Error is { Length: > 0 } error ? ": " + error : string.Empty)}";
        return new ReduxEntry(record.Seq, record.CompactArId, record.At, words.Kind, null, string.Empty, what, record.PayloadJson ?? string.Empty)
        {
            Repeats = record.Phase is "ok" or "tombstone",
        };
    }

    /// <summary>Gives the name people read for a Studio step kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The name.</returns>
    public static string KindName(ReduxKind kind) => kind switch
    {
        ReduxKind.CloseWithChanges => "Closed with changes",
        ReduxKind.ReplaceAll => "Replace all",
        ReduxKind.UndoRedo => "Undo or redo",
        ReduxKind.Draft => "Recovery draft",
        _ => kind.ToString(),
    };

    /// <summary>Tells whether the line belongs to a group of the filter.</summary>
    /// <param name="filter">The filter.</param>
    /// <returns>True when it is shown.</returns>
    public bool IsIn(ReduxFilter filter) => filter switch
    {
        ReduxFilter.All => true,
        ReduxFilter.Other => StudioKind is null,
        ReduxFilter.UndoRedo => StudioKind == ReduxKind.UndoRedo,
        ReduxFilter.Steps => StudioKind is ReduxKind.Typing or ReduxKind.Edit,
        ReduxFilter.Moments => StudioKind is { } k && ReduxPolicy.MinimumLevel(k) == ReduxLevel.Moments,
        _ => true,
    };

    /// <summary>Tells whether the line matches a search: every word must be in the AR number, the kind, the file, the description or the payload (case ignored).
    /// An AR number ("AR-12", "ar-12", "AR-0000000000000012") finds exactly its record.</summary>
    /// <param name="search">The words.</param>
    /// <returns>True when it matches.</returns>
    public bool Matches(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        string trimmed = search.Trim();
        if (ReduxRecordReference.TryParse(trimmed, out long wanted)) return wanted == Seq;
        foreach (string word in trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!ArId.Contains(word, StringComparison.OrdinalIgnoreCase) && !Kind.Contains(word, StringComparison.OrdinalIgnoreCase)
                && !Path.Contains(word, StringComparison.OrdinalIgnoreCase) && !Description.Contains(word, StringComparison.OrdinalIgnoreCase)
                && !Payload.Contains(word, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Tells whether the line is about a file (paths compare as the project writes them, case ignored as on Windows).</summary>
    /// <param name="relativePath">The project-relative path, or null for every file.</param>
    /// <returns>True when it is.</returns>
    public bool IsAbout(string? relativePath) => relativePath is null || string.Equals(Path, relativePath, StringComparison.OrdinalIgnoreCase);

    private static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
}
