using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// The draft / live switch of Koda and the assistant (the web's risk pill, <c>web/app/koda.js</c>): draft (the person decides on a proposal), live (Codex works without
/// asking inside its copy and the proposal is taken over at once, as one change that Undo takes back) and bare metal (live, and the model is told to be quick and
/// rough, as <c>setBare</c> of <c>web/app/koda-server.js</c>). Pure, so it is tested as a table.
/// </summary>
public static class KodaRisk
{
    /// <summary>Draft: a proposal, the person decides (the web's "safe").</summary>
    public const string Safe = "safe";

    /// <summary>Live: Codex acts without asking inside its copy and the proposal is taken over at once (the web's "unsafe").</summary>
    public const string Unsafe = "unsafe";

    /// <summary>Bare metal: live, quick and rough (the web's "bare").</summary>
    public const string Bare = "bare";

    /// <summary>
    /// What bare metal adds to a request, word for word the web's <c>BARE_TEXT</c>.
    /// </summary>
    public const string BareText = "\n\nBARE METAL mode (the person chose it for speed and knows it is rough): work fast on what you are asked and do all of it in one go "
        + "(for example five effects at once). Make sensible assumptions instead of asking, and say in one short line which assumptions you made. Check only what is "
        + "quick: that the song text would compile (the diagnostics tool answers in seconds). Do not run or wait for a full build, a render or a long computation, and "
        + "do not re-check what you already know. If something is unclear, take the likeliest choice and carry on.";

    /// <summary>The tooltip of the switch (the web's <c>risk.title</c>, with the native Koda's draft: Koda answers, the assistant proposes).</summary>
    public const string Title = "Draft: Koda answers and the assistant makes a proposal that you decide on. Live: they change it at once (one Undo takes it back). "
        + "Bare metal: live, and quick and rough: assumptions instead of questions, only a quick compile check. Click to switch.";

    /// <summary>The text of the first-use acknowledgement (asked once, before the first live or bare metal use).</summary>
    public const string AcknowledgeText = "Live and bare metal let the assistant (Codex or Claude) act without asking you first.\n\n"
        + "- It works in a temporary copy of the project without a question, and may not write outside that copy.\n"
        + "- What it changed is taken over into the project at once, without a review; a file you changed meanwhile is not overwritten.\n"
        + "- Undo (in Koda's bubble or the Assistant panel) brings the files back as they were.\n"
        + "- It can use up the limit of your account quickly, because nothing slows it down.\n\n"
        + "This is asked once. You can switch back to draft at any time.";

    /// <summary>Holds a value from a file or a button to a known one (anything else is draft).</summary>
    public static string Normalize(string? risk) => risk switch
    {
        Unsafe => Unsafe,
        Bare => Bare,
        _ => Safe,
    };

    /// <summary>The next state of the switch, as the web's pill cycles: draft, live, bare metal, draft.</summary>
    public static string Next(string? risk) => Normalize(risk) switch
    {
        Safe => Unsafe,
        Unsafe => Bare,
        _ => Safe,
    };

    /// <summary>Whether changes are taken over at once (live and bare metal).</summary>
    public static bool IsLive(string? risk) => Normalize(risk) != Safe;

    /// <summary>Whether the model is told to be quick and rough.</summary>
    public static bool IsBare(string? risk) => Normalize(risk) == Bare;

    /// <summary>The word on the switch (the web's <c>risk.safe</c>, <c>risk.unsafe</c>, <c>risk.bare</c>).</summary>
    public static string Label(string? risk) => Normalize(risk) switch
    {
        Unsafe => "live",
        Bare => "bare metal",
        _ => "draft",
    };

    /// <summary>The two lines of the hint at the top right: what holds now, and what a click on the switch chooses.</summary>
    public static string HintOf(string? risk) => char.ToUpperInvariant(Says(risk)[0]) + Says(risk)[1..] + "\nClick for " + Says(Next(risk));

    private static string Says(string? risk) => Normalize(risk) switch
    {
        Unsafe => "live: changes go into the song at once",
        Bare => "bare metal: live, quicker, fewer checks",
        _ => "draft: Koda proposes, you decide",
    };

    /// <summary>The line that says what a request will do (the web's <c>do.mode.*</c>).</summary>
    public static string ModeLine(string? risk) => Normalize(risk) switch
    {
        Unsafe => "live (changes are applied as they are made)",
        Bare => "live, bare metal (applied at once, quick and rough)",
        _ => "draft (nothing changes until you keep it)",
    };

    /// <summary>
    /// What Codex may do for a request, as the server's <c>ModeParameters</c>: a question to explain is read-only and never asks; live and bare metal never ask
    /// (approval policy "never") and keep the sandbox on the copy ("workspace-write"); draft asks as the person chose (manual: "untrusted", auto: "on-request").
    /// </summary>
    /// <param name="kind">The kind of request ("explain" is read-only).</param>
    /// <param name="mode">How much the assistant asks in draft ("manual" or "auto").</param>
    /// <param name="risk">Draft, live or bare metal.</param>
    public static (string Approval, string Sandbox) ThreadPolicy(string kind, string mode, string risk)
    {
        if (kind == "explain") return ("never", "read-only");
        if (IsLive(risk)) return ("never", "workspace-write");
        return (mode == AssistantSettings.ModeManual ? "untrusted" : "on-request", "workspace-write");
    }

    /// <summary>
    /// Chooses a state: live and bare metal need the acknowledgement once (asked with <paramref name="acknowledge"/>; no way to ask or a refusal keeps the
    /// state as it was). Gives the state that holds now.
    /// </summary>
    public static string Choose(AssistantSettings settings, string? wanted, Func<string, bool>? acknowledge)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string next = Normalize(wanted);
        if (IsLive(next) && !settings.LiveAcknowledged)
        {
            if (acknowledge?.Invoke(next) != true) return settings.Risk;
            settings.LiveAcknowledged = true;
        }

        settings.Risk = next;
        return next;
    }

    /// <summary>Whether a finished task is taken over at once: it was started live (or bare metal) and it proposes changes.</summary>
    public static bool ShouldAutoApply(string? startedRisk, AssistantTask task) => IsLive(startedRisk) && task is { CanAccept: true };
}

/// <summary>
/// A live change that was taken over at once, and the way back: the files as they were before (captured just before the accept) and as the accept left them. Undo
/// writes the old text back only where the file is still what the accept wrote; a file that changed since is left alone and named. Every path goes through
/// <c>ProjectPath.Resolve</c> (with the file system: no link out of the project) and <see cref="AssistantWorkspace.IsAllowedPath"/>, the same checks as the accept.
/// </summary>
public sealed class LiveChange
{
    private readonly string root;
    private readonly Dictionary<string, byte[]?> before = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]?> after = new(StringComparer.Ordinal);

    private LiveChange(string root) => this.root = root;

    /// <summary>Gets the files the accept wrote.</summary>
    public IReadOnlyList<string> Paths => [.. after.Keys];

    /// <summary>Gets what the accept put into open editors; the window takes that back there, on top of what was typed since.</summary>
    public IReadOnlyList<AssistantEdit> Edits { get; private set; } = [];

    /// <summary>Gets how many files the live change touched.</summary>
    public int Count => after.Count + Edits.Count;

    /// <summary>The edits that take the editor part back.</summary>
    /// <returns>The edits, each from the changed text to the one of before.</returns>
    public IReadOnlyList<AssistantEdit> Back() => [.. Edits.Select(e => new AssistantEdit(e.Path, e.Text, e.Before))];

    /// <summary>Gets whether Undo has run.</summary>
    public bool Undone { get; private set; }

    /// <summary>Remembers the files as they are now (a missing file is remembered as missing).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="paths">The proposed files, relative to the project.</param>
    public static LiveChange Capture(string projectRoot, IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        LiveChange change = new(Path.GetFullPath(projectRoot));
        foreach (string relative in paths.Distinct(StringComparer.Ordinal))
        {
            if (change.Read(relative, out byte[]? data)) change.before[relative] = data;
        }

        return change;
    }

    /// <summary>Remembers what the accept wrote (only the files that were captured before).</summary>
    /// <param name="done">What was taken over.</param>
    public void Taken(AssistantAccepted done)
    {
        ArgumentNullException.ThrowIfNull(done);
        Taken(done.Paths);
        Edits = done.Edits;
    }

    /// <summary>Remembers the files the accept wrote.</summary>
    public void Taken(IEnumerable<string> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        foreach (string relative in written)
        {
            if (before.ContainsKey(relative) && Read(relative, out byte[]? data)) after[relative] = data;
        }
    }

    /// <summary>Puts the files back as they were; runs once. Gives the files that were put back and the ones that were left, with the reason.</summary>
    public (IReadOnlyList<string> Restored, IReadOnlyList<string> Skipped) Undo()
    {
        List<string> restored = [];
        List<string> skipped = [];
        if (Undone) return (restored, skipped);
        Undone = true;
        PhysicalFileSystem fs = new();
        foreach ((string relative, byte[]? accepted) in after)
        {
            try
            {
                if (!AssistantWorkspace.IsAllowedPath(relative)) { skipped.Add($"{relative}: not a path the assistant may change"); continue; }
                string target = ProjectPath.Resolve(fs, root, relative);
                byte[]? now = File.Exists(target) ? File.ReadAllBytes(target) : null;
                if (!Same(now, accepted)) { skipped.Add($"{relative}: it changed since the live change"); continue; }
                byte[]? old = before[relative];
                if (old is null)
                {
                    if (now is not null) File.Delete(target);   // the live change added it
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    AtomicFile.WriteNew(target, old, overwrite: true);   // never a fixed temporary name in the project (issue #1841)
                }

                restored.Add(relative);
            }
            catch (Exception exception) when (exception is AmpleException or IOException or UnauthorizedAccessException)
            {
                skipped.Add($"{relative}: {exception.Message}");
            }
        }

        return (restored, skipped);
    }

    private bool Read(string relative, out byte[]? data)
    {
        data = null;
        if (!AssistantWorkspace.IsAllowedPath(relative)) return false;
        try
        {
            string target = ProjectPath.Resolve(new PhysicalFileSystem(), root, relative);
            data = File.Exists(target) ? File.ReadAllBytes(target) : null;
            return true;
        }
        catch (Exception exception) when (exception is AmpleException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}

/// <summary>Takes a finished proposal over at once (live and bare metal), through the same accept as the Accept button, and keeps the way back.</summary>
public static class LiveApply
{
    /// <summary>Captures the proposed files, accepts every one of them and remembers what was written.</summary>
    public static async Task<(AssistantAccepted Done, LiveChange Change)> AcceptAllAsync(
        IAssistantBackend backend, AssistantTask task, string projectRoot, CancellationToken cancellationToken, IReadOnlyList<AssistantEditor>? editors = null)
    {
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(task);
        LiveChange change = LiveChange.Capture(projectRoot, task.Changes.Select(c => c.Path));
        AssistantAccepted done = await backend.AcceptAsync(task.Id, task.Changes, cancellationToken, editors).ConfigureAwait(false);
        change.Taken(done);
        return (done, change);
    }

    /// <summary>The sentence after an undo: what came back and what was left.</summary>
    public static string UndoMessage(IReadOnlyList<string> restored, IReadOnlyList<string> skipped) =>
        restored.Count == 0 && skipped.Count == 0 ? "There was nothing to undo."
        : skipped.Count == 0 ? $"Undone: {restored.Count} file(s) are as they were."
        : $"Undone {restored.Count} file(s). Left as they are: {string.Join("; ", skipped)}";
}
