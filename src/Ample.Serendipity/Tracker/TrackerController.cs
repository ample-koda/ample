using System.Collections.Immutable;
using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>
/// The working part of the tracker editor without its look: the module as it is now, the cursor, and one queue for everything a person does. A step begins from what the step
/// before it left, also when the text is still being read; what somebody else changes meanwhile is never overwritten. Everything runs on the UI thread, the slow parts aside.
/// </summary>
/// <param name="host">Where the module comes from.</param>
public sealed class TrackerController(TrackerHost host)
{
    private readonly Queue<(Func<Task> Job, bool Asked)> jobs = new();
    private int asked;   // what a person did and is not done yet; reading the text again is not counted
    private readonly CancellationTokenSource end = new();
    private string? read;   // the text of the host that Document was made of
    private bool pumping;
    private TaskCompletionSource? idle;

    /// <summary>Raised when another module, or another version of it, is there.</summary>
    public event Action? Changed;

    /// <summary>Raised when the cursor, the selection or a setting of the grid changed.</summary>
    public event Action? Moved;

    /// <summary>Raised with a line for the status bar.</summary>
    public event Action<string>? Said;

    /// <summary>Raised with a refusal: a screen reader says it at once.</summary>
    public event Action<string>? Refused;

    /// <summary>Raised with the notes of a step that should be heard: the cells, before anything is written.</summary>
    public event Action<TrackerGridStep>? Sounded;

    /// <summary>Gets where the module comes from.</summary>
    public TrackerHost Host { get; } = host ?? throw new ArgumentNullException(nameof(host));

    /// <summary>Gets what was read last, or null before that.</summary>
    public TrackerDocument? Document { get; private set; }

    /// <summary>Gets the module that is shown: the last one that could be read.</summary>
    public TrackerModule? Module { get; private set; }

    /// <summary>Gets why the text cannot be read now, or null.</summary>
    public string? Problem { get; private set; }

    /// <summary>Gets the cursor and the settings of the grid.</summary>
    public TrackerGridModel Grid { get; private set; } = new();

    /// <summary>Gets or sets the chosen sample, from 1.</summary>
    public int Sample { get; set; } = 1;

    /// <summary>Gets or sets the chosen plugin slot, from 1.</summary>
    public int Slot { get; set; } = 1;

    /// <summary>Gets or sets the chosen tuning, from 1.</summary>
    public int Tuning { get; set; } = 1;

    /// <summary>Gets whether this can be edited at all.</summary>
    public bool Editable => Host.Write is not null && Document is not { IsText: false };

    /// <summary>Gets what a command is about.</summary>
    public TrackerCommandContext Context => new(Grid, Sample, Slot, Tuning);

    /// <summary>Gets a value indicating whether something a person did is still being worked out: the text does not have it yet.</summary>
    public bool HasWork => asked > 0 && !end.IsCancellationRequested;

    /// <summary>Gets a task that ends when everything that was asked is done.</summary>
    public Task Idle => !pumping ? Task.CompletedTask : (idle ??= new TaskCompletionSource()).Task;

    /// <summary>The text of the host changed, by this editor or by somebody else: it is read again.</summary>
    public void Refresh() => Enqueue(() => Task.CompletedTask, isAsked: false);

    /// <summary>Does something with the cursor or a cell, after what was asked before.</summary>
    /// <param name="step">Makes the step from the grid and the module as they are then; null does nothing.</param>
    public void Do(Func<TrackerGridModel, TrackerModule, TrackerGridStep?> step)
    {
        ArgumentNullException.ThrowIfNull(step);
        Enqueue(async () =>
        {
            if (Module is not { } module || step(Grid, module) is not { } made) return;
            if (!made.Notes.IsDefaultOrEmpty) Sounded?.Invoke(made);
            if (made.Status.Length > 0) Say(made.Status, made.Refused);
            if (made.Command is { } command)
            {
                if (await ApplyAsync(command, null)) Set(made.Next);
                return;
            }

            Set(made.Next);
        });
    }

    /// <summary>Runs a command, after what was asked before.</summary>
    /// <param name="make">Makes the command from what is chosen then; a null command with a reason is refused, without one nothing happens.</param>
    /// <param name="done">What the step of Undo is called, or null for the name of the command.</param>
    /// <param name="files">Files that were written for it; they go again when it is refused.</param>
    /// <returns>Whether the text changed.</returns>
    public Task<bool> Run(
        Func<TrackerCommandContext, TrackerModule, (TrackerEditCommand? Command, string? Problem)> make, string? done = null, IReadOnlyList<(string Path, byte[] Bytes)>? files = null)
    {
        ArgumentNullException.ThrowIfNull(make);
        TaskCompletionSource<bool> result = new();
        Enqueue(async () =>
        {
            bool changed = false;
            try
            {
                if (Module is not { } module) return;
                (TrackerEditCommand? command, string? problem) = make(Context, module);
                if (problem is not null) Say(problem, true);
                if (command is not null) changed = await ApplyAsync(command, done);
            }
            finally
            {
                if (!changed && files is not null) TrackerNewFiles.Forget(Host.ProjectRoot, files);
                result.TrySetResult(changed);
            }
        });
        return result.Task;
    }

    /// <summary>Runs one command as it is.</summary>
    /// <param name="command">The command.</param>
    /// <param name="done">What the step of Undo is called, or null.</param>
    /// <returns>Whether the text changed.</returns>
    public Task<bool> Run(TrackerEditCommand command, string? done = null) => Run((_, _) => (command, null), done);

    /// <summary>Several changes as one step of Undo: each one works on the text that the one before it left.</summary>
    /// <param name="commands">The commands.</param>
    /// <param name="done">What the step is called.</param>
    /// <param name="files">New files that the commands name; they go again when nothing changes.</param>
    /// <returns>Whether the text changed.</returns>
    public Task<bool> RunAll(IReadOnlyList<TrackerEditCommand> commands, string done, IReadOnlyList<(string Path, byte[] Bytes)>? files = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        TaskCompletionSource<bool> result = new();
        Enqueue(async () =>
        {
            bool changed = false;
            try
            {
                if (!CanWrite() || !Written(files)) return;
                changed = await ApplyAllAsync(commands, done);
            }
            finally
            {
                if (!changed && files is not null) TrackerNewFiles.Forget(Host.ProjectRoot, files);
                result.TrySetResult(changed);
            }
        });
        return result.Task;
    }

    /// <summary>Changes the song around the block (a new block, a wire) as one step of Undo.</summary>
    /// <param name="make">Gives the change from the text of now, on any thread.</param>
    /// <param name="done">What the status line says.</param>
    /// <returns>What was made, or null when nothing changed.</returns>
    public Task<TrackerSongAction?> ChangeSong(Func<string, TrackerModule, TrackerSongAction> make, string done)
    {
        ArgumentNullException.ThrowIfNull(make);
        TaskCompletionSource<TrackerSongAction?> result = new();
        Enqueue(async () =>
        {
            TrackerSongAction? made = null;
            bool changed = false;
            try
            {
                if (Module is not { } module || Host.Write is not { } write) return;
                string before = Host.Text();
                made = await Task.Run(() => make(before, module), end.Token);
                if (made.Song is not { } next)
                {
                    Say(made.Problem ?? "Nothing was made.", true);
                    return;
                }

                if (!Written(made.Files)) return;
                changed = Host.Text() == before && write(before, next, done);
                if (!changed) TrackerNewFiles.Forget(Host.ProjectRoot, made.Files);
                Say(changed ? done + "." : "The text was changed meanwhile, so this change was not made. Do it again.", !changed);
            }
            finally
            {
                result.TrySetResult(changed ? made : null);
            }
        });
        return result.Task;
    }

    /// <summary>Adds a fill line: notes that a formula or a clip makes.</summary>
    /// <param name="line">The line.</param>
    public void AddFill(string line) => Enqueue(async () =>
    {
        if (Document is not { } document || !CanWrite()) return;
        string before = document.Host;
        Func<Ample.Language.NotePipeline.Context>? song = Host.Node(before)?.NoteContext;
        TrackerDocumentEdit edit = await Task.Run(() => document.AddFill(line, song), end.Token);
        Put(document, before, edit, "Added a fill line");
    });

    /// <summary>Adds the notes of fill lines in one step of Undo.</summary>
    /// <param name="lines">The lines.</param>
    /// <param name="bake">Whether they become plain rows at once.</param>
    /// <param name="done">What the step is called.</param>
    /// <returns>Whether the text changed.</returns>
    public Task<bool> AddFills(IReadOnlyList<string> lines, bool bake, string done)
    {
        TaskCompletionSource<bool> result = new();
        Enqueue(async () =>
        {
            bool changed = false;
            try
            {
                if (Document is not { } document || !CanWrite()) return;
                string before = document.Host;
                Func<Ample.Language.NotePipeline.Context>? song = Host.Node(before)?.NoteContext;
                TrackerDocumentEdit edit = await Task.Run(() => document.AddFills(lines, bake, song), end.Token);
                changed = Put(document, before, edit, done);
            }
            finally
            {
                result.TrySetResult(changed);
            }
        });
        return result.Task;
    }

    // new files first; when one cannot be written nothing is
    private bool Written(IReadOnlyList<(string Path, byte[] Bytes)>? files)
    {
        if (files is null || files.Count == 0 || TrackerNewFiles.Write(Host.ProjectRoot, files) is not { } problem) return true;
        Say(problem, true);
        return false;
    }

    /// <summary>Writes out what fill lines make.</summary>
    /// <param name="lines">The 0-based lines of the tracker text, or null for all.</param>
    public void Bake(IReadOnlySet<int>? lines) => Enqueue(async () =>
    {
        if (Document is not { } document || !CanWrite()) return;
        string before = document.Host;
        Func<Ample.Language.NotePipeline.Context>? song = Host.Node(before)?.NoteContext;
        TrackerDocumentEdit edit = await Task.Run(() => document.Bake(lines, song), end.Token);
        Put(document, before, edit, "Baked the fill lines");
    });

    /// <summary>Changes the grid at once: a setting that needs no module (the size of the window, follow while it plays).</summary>
    /// <param name="change">The change.</param>
    public void Set(Func<TrackerGridModel, TrackerGridModel> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        Set(change(Grid));
    }

    /// <summary>Ends all work.</summary>
    public void Close()
    {
        end.Cancel();
        jobs.Clear();
    }

    /// <summary>The name of a command in the menus.</summary>
    /// <param name="command">The command.</param>
    /// <returns>Its name, without the dots of a question.</returns>
    public static string TitleOf(TrackerEditCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        string op = JsonNode.Parse(command.ToJson())?["op"]?.GetValue<string>() ?? "";
        return TrackerCommandTable.Find(op)?.Title.TrimEnd('.') ?? op;
    }

    private void Set(TrackerGridModel next)
    {
        if (Module is { } module) next = next.Inside(module);
        if (next == Grid) return;
        if (next.Instrument != Grid.Instrument && next.Instrument > 0) Sample = SampleOf(next.Instrument, Sample);
        Grid = next;
        Moved?.Invoke();
    }

    // the sample of an instrument is the one of its middle key; without instruments the number is the sample itself
    private int SampleOf(int instrument, int sample)
    {
        if (Module is not { } module) return sample;
        if (!module.ByInstruments) return Math.Clamp(instrument, 1, Math.Max(1, module.Samples.Length));
        if (instrument > module.Instruments.Length) return sample;
        ImmutableArray<NoteMapEntry> map = module.Instruments[instrument - 1].Map;
        int middle = TrackerNote.Middle - TrackerNote.Min;
        return middle < map.Length && map[middle].Sample > 0 ? map[middle].Sample : sample;
    }

    private void Enqueue(Func<Task> job, bool isAsked = true)
    {
        if (end.IsCancellationRequested) return;
        jobs.Enqueue((job, isAsked));
        if (isAsked) asked++;
        if (!pumping) _ = PumpAsync();
    }

    private async Task PumpAsync()
    {
        pumping = true;
        try
        {
            while (jobs.TryDequeue(out (Func<Task> Job, bool Asked) next))
            {
                try
                {
                    await CurrentAsync();
                    await next.Job();
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                    Say(ex.Message, true);
                }
                finally
                {
                    if (next.Asked) asked--;
                }
            }

            await CurrentAsync();
        }
        catch (OperationCanceledException)
        {
            // the editor was closed
        }
        finally
        {
            pumping = false;
            idle?.TrySetResult();
            idle = null;
        }
    }

    private async Task CurrentAsync()
    {
        for (string now = Host.Text(); !ReferenceEquals(now, read) && !string.Equals(now, read, StringComparison.Ordinal); now = Host.Text())
        {
            TrackerDocument? document = await Task.Run(() => Host.Read(now, end.Token), end.Token);
            end.Token.ThrowIfCancellationRequested();
            read = now;
            Document = document;
            Problem = document is null ? "The song has no such block any more, or it reads a file." : document.Module is null ? document.Load.Message ?? "The module cannot be read." : null;
            if (document?.Module is { } module)
            {
                bool first = Module is null;
                Module = module;
                TrackerGridModel inside = Grid.Inside(module);
                if (first && inside.Order == 0 && module.Sequences.Length > 0) inside = inside.GoTo(module, 0, 0);
                Grid = inside;
                Sample = Math.Clamp(Sample, 1, Math.Max(1, module.Samples.Length));
            }

            Changed?.Invoke();
        }
    }

    private bool CanWrite()
    {
        if (Editable && Problem is null) return true;
        Say(Problem is { } problem ? "Repair the text first: " + problem : "This is the original file. Make it editable first.", true);
        return false;
    }

    private async Task<bool> ApplyAsync(TrackerEditCommand command, string? done)
    {
        if (Document is not { } document || !CanWrite()) return false;
        string before = document.Host;
        TrackerSampleSource samples = TrackerFiles.SampleSource(Host.ProjectRoot, document.Folder);
        TrackerDocumentEdit edit = await Task.Run(() => document.Apply(command, samples), end.Token);
        return Put(document, before, edit, done ?? TitleOf(command));
    }

    private async Task<bool> ApplyAllAsync(IReadOnlyList<TrackerEditCommand> commands, string done)
    {
        if (Document is not { } document || !CanWrite()) return false;
        string first = document.Host;
        List<(string Path, byte[] Bytes)> written = [];
        bool elsewhere = false;
        TrackerSampleSource samples = TrackerFiles.SampleSource(Host.ProjectRoot, document.Folder);
        foreach (TrackerEditCommand command in commands)
        {
            TrackerDocument from = document;
            TrackerDocumentEdit edit = await Task.Run(() => from.Apply(command, samples), end.Token);
            string? problem = edit.Problem ?? (edit.Files.Count > 0 ? TrackerNewFiles.Write(Host.ProjectRoot, edit.Files) : null);
            if (problem is null)
            {
                written.AddRange(edit.Files);
                elsewhere |= edit.Elsewhere;
                string next = from.Patched(edit.Patches);
                TrackerDocument? made = next == from.Host ? from : await Task.Run(() => Host.Read(next, end.Token), end.Token);
                if (made?.Module is null) problem = made?.Load.Message ?? "The change would make a text that cannot be read.";
                else document = made;
            }

            if (problem is null) continue;
            TrackerNewFiles.Forget(Host.ProjectRoot, written);
            Say(problem, true);
            return false;
        }

        if (document.Host == first) return false;
        if (Host.Text() == first && Host.Write!(first, document.Host, done))
        {
            if (elsewhere) Say(done + ". " + TrackerDocument.LookAtSongs, false);
            return true;
        }

        TrackerNewFiles.Forget(Host.ProjectRoot, written);
        Say("The text was changed meanwhile, so this change was not made. Do it again.", true);
        return false;
    }

    private bool Put(TrackerDocument document, string before, TrackerDocumentEdit edit, string done)
    {
        if (edit.Problem is { } problem)
        {
            Say(problem, true);
            return false;
        }

        if (edit.Patches.Count == 0) return false;
        if (edit.Files.Count > 0 && TrackerNewFiles.Write(Host.ProjectRoot, edit.Files) is { } wrong)
        {
            Say(wrong, true);
            return false;
        }

        if (Host.Text() != before || !Host.Write!(before, document.Patched(edit.Patches), done))
        {
            TrackerNewFiles.Forget(Host.ProjectRoot, edit.Files);
            Say("The text was changed meanwhile, so this change was not made. Do it again.", true);
            return false;
        }

        TrackerIssue[] losses = [.. edit.Issues.Where(i => i.Severity != TrackerSeverity.Info)];
        string look = edit.Elsewhere ? " " + TrackerDocument.LookAtSongs : string.Empty;
        Say(losses.Length == 0 ? done + "." + look : $"{done}. {losses[0].Message}{(losses.Length > 1 ? $" ({losses.Length - 1} more)" : "")}", false);
        return true;
    }

    private void Say(string line, bool refused)
    {
        Said?.Invoke(line);
        if (refused) Refused?.Invoke(line);
    }
}
