using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Serendipity;

/// <summary>An assistant whose conversations survive a restart of the Studio (todo R1): the saved ones can be listed and resumed.</summary>
public interface IAssistantSessions
{
    /// <summary>The conversations that were saved (newest first): status "interrupted" until they are resumed.</summary>
    /// <returns>The tasks.</returns>
    IReadOnlyList<AssistantTask> Saved();

    /// <summary>Goes on with a saved conversation: Codex resumes the same thread in the same copy, and the proposal of that copy is offered again.</summary>
    /// <param name="id">The task id.</param>
    /// <param name="cancellationToken">Stops the resume.</param>
    /// <returns>The task.</returns>
    Task<AssistantTask> ResumeAsync(string id, CancellationToken cancellationToken);

    /// <summary>Lets go of the process of a conversation that rests, so another one can be opened; the next message or a resume goes on with it. One that works stays as it is.</summary>
    /// <param name="id">The task id.</param>
    Task PauseAsync(string id);

    /// <summary>How every conversation stands that is held here, without its text and its changes.</summary>
    /// <returns>The conversations.</returns>
    IReadOnlyList<AssistantStanding> Standing();
}

/// <summary>A conversation as it is kept in the work folder.</summary>
/// <param name="Id">The task id (12 hexadecimal characters: the name of its work folder).</param>
/// <param name="Prompt">What was asked first.</param>
/// <param name="ThreadId">The Codex thread.</param>
/// <param name="Kind">"do" or "koda" (a question to explain is never kept).</param>
/// <param name="Summary">What Codex said last.</param>
/// <param name="SavedUtc">When it was saved.</param>
/// <param name="Lines">The last lines of the conversation.</param>
/// <param name="Project">The full path of the project it belongs to (finding 68: a session of one project is never offered in another).</param>
/// <param name="CodexHome">The Codex home its thread is kept in: empty for the usual one of the person, null in an older record.</param>
/// <param name="Browser">Whether Claude had the person's Chrome in it: a conversation never gets it later.</param>
public sealed record SavedAssistantSession(
    string Id, string Prompt, string ThreadId, string Kind, string Summary, DateTime SavedUtc, IReadOnlyList<AssistantLine> Lines, string Project = "",
    string? CodexHome = null, bool Browser = false);

/// <summary>
/// The file of the saved conversations of a project (<c>sessions.json</c> in the assistant's work folder, outside the project): read back with every value checked,
/// as text from a file. A session is kept only while its work folder (the copy) is there; at most <see cref="MaxSessions"/>, the newest first.
/// </summary>
public static partial class AssistantSessionStore
{
    /// <summary>The most conversations that are kept.</summary>
    public const int MaxSessions = 20;

    /// <summary>The most lines kept per conversation.</summary>
    public const int MaxLines = 400;

    /// <summary>The longest text of a line, a prompt or a summary that is kept.</summary>
    public const int MaxText = 8000;

    /// <summary>The name of the file in the work folder.</summary>
    public const string FileName = "sessions.json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>How old a work folder of a task that is not saved must be before a new start removes it (a second Studio on the same project may still use it).</summary>
    public static readonly TimeSpan LeftoverAge = TimeSpan.FromDays(1);

    /// <summary>Removes the work folders of tasks of an earlier run that were not kept: old enough, named as a task, never through a link.</summary>
    /// <param name="workFolder">The backend's own folder.</param>
    /// <param name="open">The tasks that are open now.</param>
    public static void RemoveLeftovers(string workFolder, IReadOnlyCollection<string> open)
    {
        try
        {
            if (!Directory.Exists(workFolder)) return;
            HashSet<string> kept = [.. AssistantSessionStore.Load(workFolder).Select(s => s.Id)];   // also the sessions of another project
            foreach (DirectoryInfo old in new DirectoryInfo(workFolder).EnumerateDirectories())
            {
                if (!AssistantSessionStore.IsId(old.Name) || open.Contains(old.Name) || kept.Contains(old.Name) || (old.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (DateTime.UtcNow - old.LastWriteTimeUtc < AssistantSessionStore.LeftoverAge) continue;   // it may belong to a Studio that still runs
                DeleteCopy(old);   // a work folder of a task of an earlier run that was not kept (a link is never followed: it is skipped above)
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // what cannot be removed now is tried at the next start
        }
    }

    private static void DeleteCopy(DirectoryInfo copy)
    {
        copy.Delete(recursive: true);
        string baseline = AssistantWorkspace.BaselineOf(copy.FullName);
        if (File.Exists(baseline)) File.Delete(baseline);
        AssistantWorkspace.DeleteGiven(copy.FullName);
    }

    /// <summary>Forgets a saved conversation of an assistant that is not in use now: its entry and its copy. Only an id names the folder, and a link is never followed.</summary>
    /// <param name="workFolder">The work folder of that assistant.</param>
    /// <param name="id">The task id.</param>
    /// <returns>What went wrong, or null.</returns>
    public static string? Forget(string workFolder, string id)
    {
        if (!IsId(id)) return "This is not a conversation.";
        try
        {
            IReadOnlyList<SavedAssistantSession> all = Load(workFolder);
            if (all.Any(s => s.Id == id)) Save(workFolder, all.Where(s => s.Id != id));
            DirectoryInfo copy = new(Path.Combine(Path.GetFullPath(workFolder), id));
            if (copy.Exists && (copy.Attributes & FileAttributes.ReparsePoint) == 0) DeleteCopy(copy);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return "Its copy could not be removed: " + exception.Message;
        }
    }

    /// <summary>The work folder of one project inside the assistant's folder: a name made from a hash of the full project path, so projects never share sessions.</summary>
    /// <param name="workRoot">The assistant's folder (next to the settings).</param>
    /// <param name="projectRoot">The project.</param>
    /// <returns>The folder.</returns>
    public static string ProjectFolder(string workRoot, string projectRoot)
    {
        string key = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot)).ToUpperInvariant();
        byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
        return Path.Combine(Path.GetFullPath(workRoot), "p-" + Convert.ToHexString(hash)[..16].ToLowerInvariant());
    }

    /// <summary>Whether a text is a task id (the name of a work folder).</summary>
    /// <param name="id">The text.</param>
    /// <returns>True for 12 lower-case hexadecimal characters.</returns>
    public static bool IsId(string? id) => id is not null && SafeRegex.IsMatch(IdShape(), id);

    /// <summary>Reads the saved conversations; a missing or broken file gives none, a session whose values do not hold or whose copy is gone is left out.</summary>
    /// <param name="workFolder">The assistant's work folder.</param>
    /// <param name="projectRoot">The project that asks: only its own sessions come back (null: every session, for a test of the file).</param>
    /// <returns>The sessions, newest first.</returns>
    public static IReadOnlyList<SavedAssistantSession> Load(string workFolder, string? projectRoot = null)
    {
        string? project = projectRoot is null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectRoot));
        string file = Path.Combine(workFolder, FileName);
        List<SavedAssistantSession>? read;
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 16 * 1024 * 1024) return [];
            read = JsonSerializer.Deserialize<List<SavedAssistantSession>>(File.ReadAllText(file), Json);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return [];
        }

        return [.. (read ?? []).Where(s => s is not null && Valid(s) && (project is null || string.Equals(s.Project, project, StringComparison.OrdinalIgnoreCase))
                && Directory.Exists(Path.Combine(workFolder, s.Id, AssistantWorkspace.CopyName)))
            .Select(Trim).OrderByDescending(s => s.SavedUtc).DistinctBy(s => s.Id).Take(MaxSessions)];
    }

    /// <summary>Writes the sessions through a temporary file (newest first, capped).</summary>
    /// <param name="workFolder">The assistant's work folder.</param>
    /// <param name="sessions">The sessions.</param>
    public static void Save(string workFolder, IEnumerable<SavedAssistantSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        List<SavedAssistantSession> kept = [.. sessions.Where(Valid).Select(Trim).OrderByDescending(s => s.SavedUtc).DistinctBy(s => s.Id).Take(MaxSessions)];
        Directory.CreateDirectory(workFolder);
        string file = Path.Combine(workFolder, FileName);
        Ample.Audio.IO.AtomicFile.ReplaceText(file, JsonSerializer.Serialize(kept, Json));
    }

    private static bool Valid(SavedAssistantSession s) =>
        IsId(s.Id) && s.ThreadId is { Length: > 0 and <= 200 } && !s.ThreadId.Any(char.IsControl) && s.Kind is "do" or "koda" && s.Prompt is not null && s.Lines is not null;

    private static SavedAssistantSession Trim(SavedAssistantSession s) => s with
    {
        Prompt = Cut(s.Prompt),
        Summary = Cut(s.Summary ?? string.Empty),
        Lines = [.. s.Lines.Where(l => l is not null).TakeLast(MaxLines).Select(TrimLine)],
    };

    // a line from the file: a short kind, a capped text
    private static AssistantLine TrimLine(AssistantLine l)
    {
        string kind = l.Kind ?? "info";
        return l with
        {
            Kind = kind.Length > 20 ? kind[..20] : kind,
            Text = Cut(l.Text ?? string.Empty),
            Detail = Cut(l.Detail ?? string.Empty),
            Step = l.Step is { Length: <= 100 } step ? step : string.Empty,
        };
    }

    private static string Cut(string text) => text.Length > MaxText ? text[..MaxText] : text;

    [GeneratedRegex(@"^[0-9a-f]{12}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex IdShape();
}

/// <summary>
/// The files a person attaches to a request (todo R1, the web's attachments): copied into <c>attachments/</c> of the task's work folder under a safe name (never a
/// name or path from the file), capped in count and size; a picture is also shown to the model (a <c>localImage</c> input, as the server does).
/// </summary>
public static class AssistantAttachments
{
    /// <summary>The most files one request takes.</summary>
    public const int MaxFiles = 8;

    /// <summary>The largest file.</summary>
    public const long MaxFileBytes = 20L * 1024 * 1024;

    /// <summary>The most bytes of all files together.</summary>
    public const long MaxTotalBytes = 50L * 1024 * 1024;

    /// <summary>The extensions of pictures the model is shown.</summary>
    public static IReadOnlySet<string> Pictures { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".gif", ".webp" };

    /// <summary>What is wrong with a choice of files, before anything is copied (count, size, a folder, a link), or null when they can be attached.</summary>
    /// <param name="files">The full paths the person chose.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Problem(IReadOnlyList<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (files.Count > MaxFiles) return $"At most {MaxFiles} files can be attached to one request.";
        long total = 0;
        foreach (string file in files)
        {
            FileInfo info = new(file);
            if (!info.Exists) return $"{info.Name} is not a file.";
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return $"{info.Name} is a link: attach the file itself.";
            if (info.Length > MaxFileBytes) return $"{info.Name} is bigger than {MaxFileBytes / 1024 / 1024} MB.";
            total += info.Length;
        }

        return total > MaxTotalBytes ? $"The files are bigger than {MaxTotalBytes / 1024 / 1024} MB together." : null;
    }

    /// <summary>Copies the files into <c>attachments/</c> of the work folder: a safe name per file (letters, digits, '-', '_', its lower-case extension; -2, -3 when taken).</summary>
    /// <param name="files">The full paths (checked with <see cref="Problem"/>).</param>
    /// <param name="workRoot">The task's work folder.</param>
    /// <returns>The names in the folder, and the full paths of the pictures.</returns>
    public static (IReadOnlyList<string> Names, IReadOnlyList<string> Pictures) Copy(IReadOnlyList<string> files, string workRoot)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (Problem(files) is { } problem) throw new AssistantException(problem);
        string folder = Path.Combine(Path.GetFullPath(workRoot), "attachments");
        Directory.CreateDirectory(folder);
        List<string> names = [];
        List<string> pictures = [];
        foreach (string file in files)
        {
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (extension.Length > 10 || extension.Skip(1).Any(c => !char.IsAsciiLetterOrDigit(c))) extension = string.Empty;
            string stem = FileKinds.SafeStem(Path.GetFileNameWithoutExtension(file));
            if (stem.Length > 60) stem = stem[..60];
            string name = stem + extension;
            for (int n = 2; names.Contains(name, StringComparer.OrdinalIgnoreCase) || File.Exists(Path.Combine(folder, name)); n++) name = $"{stem}-{n}{extension}";
            string target = Path.Combine(folder, name);   // the name is made here from safe characters only
            File.Copy(file, target, overwrite: false);
            names.Add(name);
            if (Pictures.Contains(extension)) pictures.Add(target);
        }

        return (names, pictures);
    }

    /// <summary>The line the first turn gets about the attachments.</summary>
    /// <param name="names">The names in the folder.</param>
    /// <param name="pictures">How many of them are pictures.</param>
    /// <returns>The text, or empty without attachments.</returns>
    public static string Note(IReadOnlyList<string> names, int pictures)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (names.Count == 0) return string.Empty;
        string list = string.Join(", ", names.Select(n => "./attachments/" + n));
        return $"\n(The person attached {names.Count} file(s): {list}." + (pictures > 0 ? " The pictures are shown to you as well." : string.Empty)
            + " Read them there; they are not part of the project.)";
    }
}
