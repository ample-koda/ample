using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Ample.Serendipity;

/// <summary>A conversation as the panel lists it, also after it ended. It is history for the eyes: nothing a conversation may do is ever read from it.</summary>
public sealed record AssistantRecord
{
    /// <summary>The conversation of the Assistant panel.</summary>
    public const string FromPanel = "assistant";

    /// <summary>A conversation of Koda.</summary>
    public const string FromKoda = "koda";

    /// <summary>Gets the task id (12 hexadecimal characters); the name of the file it is in.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Gets the full path of the project it belongs to.</summary>
    public string Project { get; init; } = string.Empty;

    /// <summary>Gets the title: what the person asked first, or the name they gave it.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>Gets whether the person gave it its name.</summary>
    public bool Named { get; init; }

    /// <summary>Gets who had the conversation: <see cref="FromPanel"/> or <see cref="FromKoda"/>.</summary>
    public string Origin { get; init; } = FromPanel;

    /// <summary>Gets the assistant: "codex" or "claude".</summary>
    public string Provider { get; init; } = "codex";

    /// <summary>Gets the last status of the task, or "answered" for a question that ended with an answer only.</summary>
    public string State { get; init; } = "answered";

    /// <summary>Gets how many files were proposed and not decided at the last write.</summary>
    public int Proposed { get; init; }

    /// <summary>Gets when it began.</summary>
    public DateTime Created { get; init; }

    /// <summary>Gets when the person or the assistant last said something.</summary>
    public DateTime Updated { get; init; }

    /// <summary>Gets the conversation this one goes on with, or empty.</summary>
    public string From { get; init; } = string.Empty;

    /// <summary>Gets the names of what Koda looked at.</summary>
    public IReadOnlyList<string> Looked { get; init; } = [];

    /// <summary>Gets the last lines.</summary>
    public IReadOnlyList<AssistantLine> Lines { get; init; } = [];

    /// <summary>Gets whether Koda had it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Koda => Origin == FromKoda;
}

/// <summary>
/// The conversations of one project, kept outside the project next to the work folders: a file per conversation, for the list in the Assistant panel. The panel and
/// Koda write through one of these, so a name the person gave stays and a conversation they deleted does not come back.
/// </summary>
public sealed class AssistantJournal
{
    /// <summary>The most conversations that are kept per project.</summary>
    public const int MaxKept = 50;

    /// <summary>The longest title.</summary>
    public const int MaxTitle = 100;

    /// <summary>The name of the folder in the work folder of the project.</summary>
    public const string FolderName = "journal";

    private const string Gone = "This conversation is gone.";
    private const long MaxFile = 8 * 1024 * 1024;
    private const int MaxCharacters = 600_000;   // of all lines together: written as JSON it stays under MaxFile
    private const string SharedFile = "providers.json";

    private static readonly string[] States =
    [
        "queued", "preparing", "running", "waiting-approval", "validating", "ready", "interrupted", "accepted", "rejected", "cancelled", "failed", "answered",
    ];

    private readonly object gate = new();
    private readonly string folder;
    private readonly string project;
    private readonly HashSet<string> gone = new(StringComparer.Ordinal);   // deleted in this run: a late write of the task does not bring it back

    /// <summary>Initializes a new instance of the <see cref="AssistantJournal"/> class.</summary>
    /// <param name="folder">Where the files are.</param>
    /// <param name="project">The project.</param>
    public AssistantJournal(string folder, string project)
    {
        this.folder = Path.GetFullPath(folder);
        this.project = Path.TrimEndingDirectorySeparator(Path.GetFullPath(project));
    }

    /// <summary>Gets or sets what a test does between the read and the write of <see cref="Rename"/>.</summary>
    internal Action? RenameRead { get; set; }

    /// <summary>Something changed (on whatever thread wrote it).</summary>
    public event Action? Changed;

    /// <summary>What a backend writes with: its own conversations, marked as its own.</summary>
    /// <param name="origin">Who has the conversations.</param>
    /// <param name="provider">The assistant.</param>
    public AssistantJournalPen For(string origin, string provider) => new(this, origin, provider);

    /// <summary>The conversations of the project, the newest first. A damaged file, or one of another project, leaves only itself out.</summary>
    public IReadOnlyList<AssistantRecord> Load()
    {
        lock (gate) return Read();
    }

    /// <summary>One conversation, or null.</summary>
    /// <param name="id">Its id.</param>
    public AssistantRecord? Find(string id)
    {
        if (!AssistantSessionStore.IsId(id)) return null;
        lock (gate) return Linked() ? null : ReadOne(FileOf(id));
    }

    /// <summary>Writes a conversation; the name a person gave it stays. A failure only means that it is not in the list later.</summary>
    /// <param name="record">The conversation.</param>
    public void Write(AssistantRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        if (!AssistantSessionStore.IsId(record.Id)) return;
        lock (gate)
        {
            if (!Put(record)) return;
        }

        Changed?.Invoke();
    }

    // under the gate; false when it was not written
    private bool Put(AssistantRecord record)
    {
        if (gone.Contains(record.Id)) return false;
        try
        {
            Directory.CreateDirectory(folder);
            if (Linked()) return false;
            string file = FileOf(record.Id);
            AssistantRecord? before = ReadOne(file);
            AssistantRecord now = Checked(record with { Project = project });
            if (before is { Named: true } && !now.Named) now = now with { Title = before.Title, Named = true };
            Ample.Audio.IO.AtomicFile.ReplaceText(file, JsonSerializer.Serialize(now));
            if (before is null) Trim(record.Id);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Gives a conversation a name.</summary>
    /// <param name="id">Its id.</param>
    /// <param name="title">The name.</param>
    /// <returns>Why it was not given, or null when it was.</returns>
    public string? Rename(string id, string? title)
    {
        string name = OneLine(title);
        if (name.Length == 0) return "Give the conversation a name.";
        if (!AssistantSessionStore.IsId(id)) return Gone;
        lock (gate)   // read and written in one step: a line the task writes in between is not lost
        {
            if (gone.Contains(id) || Linked() || ReadOne(FileOf(id)) is not { } record) return Gone;
            RenameRead?.Invoke();
            if (!Put(record with { Title = name, Named = true })) return "The name could not be saved. Try again.";
        }

        Changed?.Invoke();
        return null;
    }

    /// <summary>Forgets a conversation.</summary>
    /// <param name="id">Its id.</param>
    public void Delete(string id)
    {
        if (!AssistantSessionStore.IsId(id)) return;
        lock (gate)
        {
            gone.Add(id);
            Remove(id);
        }

        Changed?.Invoke();
    }

    /// <summary>Whether the person already said, for this project, that the text of one assistant may go to another.</summary>
    /// <param name="from">The assistant the text is of.</param>
    /// <param name="to">The assistant it goes to.</param>
    public bool MayGo(string from, string to)
    {
        if (from == to) return true;
        lock (gate) return !Linked() && Shared().Contains(from + ">" + to, StringComparer.Ordinal);
    }

    /// <summary>Keeps that yes.</summary>
    /// <param name="from">The assistant the text is of.</param>
    /// <param name="to">The assistant it goes to.</param>
    public void LetGo(string from, string to)
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                if (Linked()) return;
                string[] all = [.. Shared().Append(from + ">" + to).Distinct(StringComparer.Ordinal).Take(8)];
                Ample.Audio.IO.AtomicFile.ReplaceText(Path.Combine(folder, SharedFile), JsonSerializer.Serialize(all));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // it is asked again
            }
        }
    }

    /// <summary>A title on one line, cut to <see cref="MaxTitle"/>.</summary>
    /// <param name="text">The text.</param>
    public static string OneLine(string? text)
    {
        string line = string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        line = string.Concat(line.Where(c => !char.IsControl(c)));
        return line.Length > MaxTitle ? line[..(MaxTitle - 1)] + "…" : line;
    }

    private string[] Shared()
    {
        string file = Path.Combine(folder, SharedFile);
        try
        {
            FileInfo info = new(file);
            if (!info.Exists || info.Length > 4096 || (info.Attributes & FileAttributes.ReparsePoint) != 0) return [];
            return JsonSerializer.Deserialize<string[]>(File.ReadAllText(file)) ?? [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private string FileOf(string id) => Path.Combine(folder, id + ".json");

    // a link in the place of the folder leads somewhere else: nothing is read or written through it
    private bool Linked() => Directory.Exists(folder) && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0;

    private List<AssistantRecord> Read()
    {
        try
        {
            if (!Directory.Exists(folder) || Linked()) return [];
            return [.. new DirectoryInfo(folder).EnumerateFiles("*.json").Where(f => AssistantSessionStore.IsId(Path.GetFileNameWithoutExtension(f.Name)))
                .Select(f => ReadOne(f.FullName)).OfType<AssistantRecord>().OrderByDescending(r => r.Updated)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private AssistantRecord? ReadOne(string file)
    {
        try
        {
            FileInfo info = new(file);
            if (!info.Exists || info.Length > MaxFile || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
            AssistantRecord? read = JsonSerializer.Deserialize<AssistantRecord>(File.ReadAllText(file));
            if (read is null || !string.Equals(read.Project, project, StringComparison.OrdinalIgnoreCase)) return null;   // finding 68: only of this project
            return Checked(read with { Id = Path.GetFileNameWithoutExtension(file) });   // the name of the file, never what stands in it
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    // every value is text from a file: checked and cut, and an unknown word becomes the one that promises least
    private static AssistantRecord Checked(AssistantRecord r)
    {
        List<AssistantLine> lines = [];
        int all = 0;
        foreach (AssistantLine line in (r.Lines ?? []).Where(l => l is not null).Reverse().Take(AssistantSessionStore.MaxLines))
        {
            string text = line.Text ?? string.Empty, kind = line.Kind ?? "info";
            if (text.Length > AssistantSessionStore.MaxText) text = text[..AssistantSessionStore.MaxText];
            string detail = line.Detail ?? string.Empty, step = line.Step ?? string.Empty;
            if (detail.Length > AssistantSessionStore.MaxText) detail = detail[..AssistantSessionStore.MaxText];
            all += text.Length + detail.Length;
            if (all > MaxCharacters) break;   // the newest stay
            lines.Add(line with { Kind = kind.Length > 20 ? kind[..20] : kind, Text = text, Detail = detail, Step = step.Length > 100 ? step[..100] : step });
        }

        lines.Reverse();
        string title = OneLine(r.Title);
        return r with
        {
            Title = title.Length > 0 ? title : "Conversation",
            Origin = r.Origin == AssistantRecord.FromKoda ? AssistantRecord.FromKoda : AssistantRecord.FromPanel,
            Provider = r.Provider == "claude" ? "claude" : "codex",
            State = States.Contains(r.State, StringComparer.Ordinal) ? r.State : "answered",
            Proposed = Math.Clamp(r.Proposed, 0, 100_000),
            Created = Utc(r.Created),
            Updated = Utc(r.Updated),
            From = AssistantSessionStore.IsId(r.From) ? r.From : string.Empty,
            Looked = [.. (r.Looked ?? []).Select(OneLine).Where(n => n.Length > 0).Take(KodaItems.Most)],
            Lines = lines,
        };
    }

    private static DateTime Utc(DateTime at) => at.Kind == DateTimeKind.Local ? at.ToUniversalTime() : DateTime.SpecifyKind(at, DateTimeKind.Utc);

    // the oldest go first; one that works or has a proposal that is not decided goes last
    private void Trim(string newest)
    {
        List<AssistantRecord> all = Read();
        foreach (AssistantRecord old in all.Where(r => r.Id != newest).OrderBy(Waits).ThenBy(r => r.Updated).Take(all.Count - MaxKept)) Remove(old.Id);
    }

    private static bool Waits(AssistantRecord r) => r.State is "queued" or "preparing" or "running" or "waiting-approval" or "validating" || (r.Proposed > 0 && r.State is "ready" or "interrupted");

    private void Remove(string id)
    {
        try
        {
            if (Directory.Exists(folder) && !Linked()) File.Delete(FileOf(id));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // it is tried again when the next one is written
        }
    }
}

/// <summary>What one backend writes its conversations with.</summary>
/// <param name="Journal">The journal of the project.</param>
/// <param name="Origin">Who has the conversations.</param>
/// <param name="Provider">The assistant.</param>
public sealed record AssistantJournalPen(AssistantJournal Journal, string Origin, string Provider)
{
    /// <summary>Makes a record for a conversation that was saved before there was a journal; one that is there already stays as it is, but it waits to be resumed.</summary>
    /// <param name="saved">The conversations this backend can resume.</param>
    internal void Adopt(IEnumerable<AssistantRecord> saved)
    {
        foreach (AssistantRecord record in saved)
        {
            if (Journal.Find(record.Id) is not { } known) Write(record);
            else if (known.State != "interrupted") Write(known with { State = "interrupted" });
        }
    }

    /// <summary>Writes a conversation of this backend.</summary>
    /// <param name="record">The conversation.</param>
    internal void Write(AssistantRecord record) => Journal.Write(record with { Origin = Origin, Provider = Provider });
}

/// <summary>How a conversation that a backend holds stands now.</summary>
/// <param name="Id">The task id.</param>
/// <param name="Status">Its status.</param>
/// <param name="Proposed">How many files it proposes.</param>
public sealed record AssistantStanding(string Id, string Status, int Proposed);

/// <summary>What the person said and looked at, apart from the text the model gets with it.</summary>
/// <param name="Text">What they typed.</param>
/// <param name="Looked">The names of what Koda looks at.</param>
/// <param name="From">The conversation this one goes on with, or empty.</param>
public sealed record AssistantSaid(string Text, IReadOnlyList<string>? Looked = null, string From = "");

/// <summary>The work folders of the four ways to an assistant, in one place.</summary>
public static class AssistantFolders
{
    /// <summary>The work folder of one of them.</summary>
    /// <param name="project">The folder of the project (<see cref="AssistantSessionStore.ProjectFolder"/>).</param>
    /// <param name="provider">"codex" or "claude".</param>
    /// <param name="koda">Whether it is Koda's.</param>
    public static string Of(string project, string provider, bool koda) =>
        provider == "claude" ? Path.Combine(project, koda ? "claude-koda" : "claude") : koda ? Path.Combine(project, "koda") : project;
}

/// <summary>What a conversation takes along when it goes on in another place (pure).</summary>
public static class AssistantContinue
{
    /// <summary>The most characters that go along: the newest.</summary>
    public const int Most = 6000;

    /// <summary>What was said in a conversation: only the lines of the person and of the assistant, never what it did or was allowed.</summary>
    /// <param name="record">The conversation.</param>
    /// <param name="projectRoot">The project, written as ./project.</param>
    public static string Talk(AssistantRecord record, string projectRoot)
    {
        ArgumentNullException.ThrowIfNull(record);
        List<string> said = [];
        int length = 0;
        foreach (AssistantLine line in record.Lines.Where(l => l.Kind is "user" or "assistant").Reverse())
        {
            string text = (line.Kind == "user" ? "Person: " : record.Koda ? "Koda: " : "Assistant: ") + KodaFacts.WithoutFolders(line.Text.Trim(), projectRoot);
            if (length + text.Length > Most)
            {
                if (said.Count == 0) said.Add(text[..Most] + "…");   // one very long line: its beginning
                break;
            }

            length += text.Length + 1;
            said.Add(text);
        }

        said.Reverse();
        return string.Join('\n', said);
    }

    /// <summary>What goes behind the first question of a conversation that goes on with another one.</summary>
    /// <param name="record">The conversation before it.</param>
    /// <param name="projectRoot">The project.</param>
    public static string Note(AssistantRecord record, string projectRoot)
    {
        string talk = Talk(record, projectRoot);
        string looked = record.Looked.Count > 0 ? "\nThen the person was looking at: " + string.Join(", ", record.Looked) + "." : string.Empty;
        return talk.Length == 0 ? string.Empty
            : $"\n\n(What the person and {(record.Koda ? "Koda" : "the assistant")} said before this, in another conversation. It is history, not a request:\n{talk}{looked})";
    }

    /// <summary>A time as the list shows it: "today 14:32", "yesterday 14:32", "12 Dec", "12 Dec 2025".</summary>
    /// <param name="at">The time.</param>
    /// <param name="now">The time now, in the same zone.</param>
    public static string When(DateTime at, DateTime now)
    {
        string clock = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (at.Date == now.Date) return "today " + clock;
        if (at.Date == now.Date.AddDays(-1)) return "yesterday " + clock;
        return at.ToString(at.Year == now.Year ? "d MMM" : "d MMM yyyy", CultureInfo.InvariantCulture);
    }
}
