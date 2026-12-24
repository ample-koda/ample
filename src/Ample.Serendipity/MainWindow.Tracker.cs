using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Serendipity.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity;

/// <summary>Tracker modules in the main window: a file opens as a tab, comes in through one dialog (menu, drop), and goes out through one window.</summary>
public sealed partial class MainWindow
{
    private async Task<IStudioDocument?> OpenTrackerModuleAsync(StudioSession current, string full)
    {
        string resolved;
        try
        {
            // a file of the project only: the path goes through the project's own rules (no way out, no private folder, no link)
            resolved = ProjectPathRules.Resolve(current.ProjectRoot, current.RelativePath(full));
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException)
        {
            Say("Cannot open " + Path.GetFileName(full) + ": " + ex.Message, ToastKind.Error);
            return null;
        }

        // only a look at the first bytes here: the tab reads the rest off this thread and says itself what is wrong
        if (!await Task.Run(() => IsModule(resolved)))
        {
            Say(Path.GetFileName(full) + " is not a module AMPLE knows: it reads MOD, S3M, XM, IT and MPTM.", ToastKind.Error);
            return null;
        }

        if (current != session) return null;
        if (ShowOpen(full) is { } again) return again;
        TrackerModuleDocument doc = new(current, full, () => MakeModuleEditableAsync(current, full));
        doc.StatusChanged += line => Status.Text = line;
        AddDocument(doc);
        NoteRecentFile(current, full);
        Explorer.Reveal(full);
        return doc;
    }

    // the module as a text with its samples next to it, and that text open; the module stays as it is
    private async Task MakeModuleEditableAsync(StudioSession current, string full)
    {
        string root = current.ProjectRoot, relative = current.RelativePath(full);
        try
        {
            (string? made, string? problem) = await Task.Run<(string?, string?)>(() =>
            {
                TrackerImportSource source = TrackerFacts.Read(Path.GetFileName(full), relative, ReadModule(full), CancellationToken.None).Source;
                List<(string Path, byte[] Bytes)> files = [];
                string stem = TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(full));
                (string Text, string Path)? text = TrackerImporter.Editable(source.Module, stem, inline: false, wanted => TrackerNewFiles.Free(root, wanted), files, CancellationToken.None);
                return text is null ? (null, "There are too many files with this name.") : (text.Value.Path, TrackerNewFiles.Write(root, files));
            });
            if (current != session) return;
            if (problem is not null || made is null)
            {
                Say(problem ?? "The module cannot be read.", ToastKind.Error);
                return;
            }

            await OpenFileAsync(Path.Combine(root, made));
            Say($"Made {made} with its samples next to it. The original file is not changed.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            if (current == session) Say(Path.GetFileName(full) + " cannot be made editable: " + ex.Message, ToastKind.Error);
        }
    }

    /// <summary>Gets the tracker file the program was started with, or null.</summary>
    internal StudioStart? StartFile { get; init; }

    // a file of the open project opens; a module from elsewhere goes the way of an import, which asks first
    private async Task OpenStartFileAsync(StudioStart start)
    {
        if (session is not { } current) return;   // the project did not open, and that was said
        if (FileKinds.ProjectPath(current.ProjectRoot, start.File) is not null) await OpenFileAsync(start.File);
        else if (!start.IsText) await ImportFilesAsync([start.File]);
        else Say($"{Path.GetFileName(start.File)} is not in a project. Copy it with the samples next to it into the folder trackers of a project, and open it there.", ToastKind.Error);
    }

    private void ImportTrackerClick(object sender, RoutedEventArgs e)
    {
        if (session is not { } current)
        {
            Say("Open a project to import a module into.", ToastKind.Error);
            return;
        }

        string all = string.Join(';', TrackerFormats.Extensions.Select(x => "*" + x));
        Microsoft.Win32.OpenFileDialog dialog = new()
        {
            Title = "Import a tracker module",
            Filter = $"Tracker modules ({all})|{all}|All files|*.*",
            InitialDirectory = current.ProjectRoot,
            CheckFileExists = true,
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        // fire-and-forget-ok: each import shows its own failure
        _ = ImportFilesAsync(dialog.FileNames);
    }

    /// <summary>Brings files in, each with its own question, one after the other. A question that is cancelled does not stop the next one.</summary>
    /// <param name="paths">The MIDI files and the modules.</param>
    /// <returns>A task that ends with the last one.</returns>
    internal async Task ImportFilesAsync(IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            if (MidiImport.IsMidi(path)) await MidiDroppedAsync(path);
            else await ImportTrackerAsync(path, lastSong);
        }
    }

    /// <summary>Gets or sets what answers the question about a module instead of its window. For tests.</summary>
    internal Func<string, TrackerFacts, string?, TrackerImportChoice?>? TrackerImportAnswer { get; set; }

    // one module: read, asked, made, written: first the files (all or none), then the song as one step of Undo
    private async Task ImportTrackerAsync(string path, SongDocument? song)
    {
        string file = Path.GetFileName(path);
        if (session is not { } current)
        {
            Say("Open a project first, then drop the module again.", ToastKind.Error);
            return;
        }

        try
        {
            string root = current.ProjectRoot;
            string? inside = FileKinds.ProjectPath(root, path);
            (TrackerImportSource source, TrackerFacts facts) = await Task.Run(() => TrackerFacts.Read(file, inside, ReadModule(path), CancellationToken.None));
            if (current != session) return;
            string? open = song is null ? null : Path.GetFileName(song.Path);
            TrackerImportChoice? choice = TrackerImportAnswer is { } answer ? answer(file, facts, open) : TrackerImportWindow.Ask(this, file, facts, open);
            if (choice is null)
            {
                Say("Nothing was imported.");
                return;
            }

            if (choice.Options.Mode == TrackerImportMode.Inspect)
            {
                await InspectAsync(current, path, source, inside is not null);
                return;
            }

            SongDocument? into = choice.NewSong ? null : song;
            string? before = into?.Text;
            TrackerImporter importer = new(current.Parse, current.Spec);
            using IDisposable reading = BeginBusy("Importing " + file + "…", null);
            HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
            string? Free(string wanted)
            {
                string? free = TrackerNewFiles.Free(root, wanted, taken);
                if (free is not null) taken.Add(free);   // the files are not there yet: two of one import never get the same name
                return free;
            }

            TrackerImportResult made = await Task.Run(() => importer.Import(source, choice.Options, before, Free, CancellationToken.None));
            if (made.Problem is { } problem)
            {
                Say($"{file} was not imported: {problem}", ToastKind.Error);
                return;
            }

            if (choice.Flac) made = await Ample.Plugins.TrackerFlac.ShrinkAsync(made, CancellationToken.None);
            if (current != session) return;
            await PlaceImportAsync(current, file, made, into, before);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Say($"{file} was not imported: {ex.Message}", ToastKind.Error);
        }
    }

    private async Task PlaceImportAsync(StudioSession current, string file, TrackerImportResult made, SongDocument? into, string? before)
    {
        string root = current.ProjectRoot;
        List<(string Path, byte[] Bytes)> files = [.. made.Files];
        string? songPath = null;
        if (into is null)
        {
            songPath = TrackerNewFiles.Free(root, TrackerNewFiles.SafeStem(Path.GetFileNameWithoutExtension(file)) + ".amplet");
            if (songPath is null || made.Song is null)
            {
                Say($"{file} was not imported: there are too many songs with this name.", ToastKind.Error);
                return;
            }

            files.Add((songPath, Encoding.UTF8.GetBytes(made.Song)));
        }

        if (await Task.Run(() => TrackerNewFiles.Write(root, files)) is { } failed)
        {
            Say($"{file} was not imported: {failed}", ToastKind.Error);
            return;
        }

        if (current != session) return;
        string blocks = string.Join(", ", made.Blocks.Take(4)) + (made.Blocks.Count > 4 ? "…" : string.Empty);
        if (into is null)
        {
            await OpenFileAsync(Path.Combine(root, songPath!));
        }
        else if (made.Song is null || !into.WriteTracker(before!, made.Song, $"Imported {file} as {blocks}"))
        {
            TrackerNewFiles.Forget(root, files);
            Say("The song was changed meanwhile, so nothing was imported. Do it again.", ToastKind.Error);
            return;
        }
        else
        {
            ShowOpen(Path.GetFullPath(into.Path));
        }

        string more = made.Lost.Count > 6 ? "; and more" : string.Empty;
        string first = string.Join("; ", made.Lost.Take(6).Select(l => l.TrimEnd('.')));
        string lost = made.Lost.Count > 0 ? $" Not taken over: {first}{more}." : string.Empty;
        Say($"Imported {file} as {blocks}.{lost}");
    }

    // a file of the project gets its tab; one from outside a window that reads the bytes in hand: nothing is copied for a look
    private async Task InspectAsync(StudioSession current, string path, TrackerImportSource source, bool inProject)
    {
        if (inProject)
        {
            await OpenFileAsync(path);
            return;
        }

        TrackerView view = new(TrackerHosts.OfModule(current, source.FileName, null, source.Bytes));
        Window window = new()
        {
            Title = source.FileName + " - tracker (only a look)",
            Width = 1180,
            Height = 760,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = view,
        };
        window.SetResourceReference(BackgroundProperty, "Back");
        AutomationProperties.SetName(window, "Tracker of " + source.FileName);
        window.Closed += (_, _) => view.Close();
        window.Show();
        view.Grid.Focus();
    }

    // the block of a song: the same window as from its editor, which opens only when a place in it is asked for
    private async Task ExportTrackerBlockAsync(SongDocument doc, string block)
    {
        await Task.Yield();   // the menu of the card closes first
        if (session is not { } current || !ReferenceEquals(doc.Session, current)) return;
        TrackerHost host = TrackerHosts.OfBlock(doc, block, () => { });
        string text = host.Text();
        TrackerExportWindow.Open(this, new TrackerExportSource(TrackerHosts.ExportName(host, text), host.ProjectRoot, token =>
        {
            if (host.Read(text, token)?.Load is not { } load || host.Node(text) is not { } node) throw new AmpleException("AMP5810", $"{block} has no music to export.");
            return (load.Loaded ?? throw new AmpleException("AMP5810", load.Message ?? "The module cannot be read."), node);
        }, place => ShowTrackerPlace(doc, block, place))
        { Refresh = () => text = host.Text() });
    }

    /// <summary>Gets or sets what picks from a list in a test, instead of a window: the title and the list.</summary>
    internal Func<string, IReadOnlyList<string>, string?>? TrackerPicked { get; set; }

    // the notes of a clip, of a channel of a sequencer or of a tracker: the editor of the tracker that gets them asks where they go
    private async Task SendNotesToTrackerAsync(SongDocument doc, string from)
    {
        await Task.Yield();   // the menu of the card closes first
        if (session is not { } current || !ReferenceEquals(doc.Session, current)) return;
        string text = doc.Text, root = current.ProjectRoot;
        string? Pick(string title, IReadOnlyList<string> all) => all.Count == 1 ? all[0] : TrackerPicked is { } test ? test(title, all) : TrackerPickWindow.Ask(this, title, all);
        try
        {
            AmpleDocument song = await Task.Run(() => current.ParseForPlay(text));
            string[] trackers = [.. song.Blocks.Where(b => b.Type == "tracker" && b.Name != from && IsTrackerText(b)).Select(b => b.Name)];
            if (trackers.Length == 0)
            {
                Say("There is no tracker text in this song to send notes to. Add a new tracker module, or choose \"Make it editable\" on a tracker block.", ToastKind.Error);
                return;
            }

            if (Pick("The tracker that gets the notes", trackers) is not { } to) return;
            Ample.Audio.Engine.BuildFiles files = TrackerHosts.Files(root);
            IReadOnlyList<string> channels = await Task.Run(() => TrackerFromSong.Channels(song, from, files));
            string channel = string.Empty;
            if (channels.Count > 0)
            {
                if (Pick("The channel of " + from, channels) is not { } chosen) return;
                channel = song.Blocks.First(b => b.Name == from).Type == "tracker" ? chosen.Split(' ')[0] : chosen;
            }

            IReadOnlyList<PipeNote> notes = await Task.Run(() => TrackerFromSong.NotesAsync(song, from, channel, files, current.Spec, CancellationToken.None));
            if (notes.Count == 0)
            {
                Say($"{from} plays no notes there.", ToastKind.Error);
                return;
            }

            string name = channel.Length == 0 ? from : $"{from}, {channel}";
            await WithTrackerAsync(doc, to, view => _ = TakeNotesAsync(view, name, notes));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            Say(ex.Message, ToastKind.Error);
        }
    }

    private void ShowTrackerPlace(SongDocument doc, string block, TrackerPlace place) => _ = WithTrackerAsync(doc, block, view => view.GoTo(place));

    // the editor of a block is a window of the song, that of a text file a tab; it reads the module first
    private async Task WithTrackerAsync(SongDocument doc, string block, Action<TrackerView> then)
    {
        try
        {
            AmpleDocument song = AmpleVersions.ForBuild(doc.Session.Parse(doc.Text));
            string file = song.Blocks.FirstOrDefault(b => b.Name == block && b.Type == "tracker") is { } node ? TrackerHosts.FileOf(node) : string.Empty;
            TrackerView? view;
            if (file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase))
            {
                view = (await OpenFileAsync(ProjectPathRules.Resolve(doc.Session.ProjectRoot, file)) as TextFileDocument)?.Tracker;
            }
            else
            {
                doc.OpenTracker(block);
                view = doc.TrackerOf(block);
            }

            if (view is { } open) open.WhenReady(() => then(open));
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            Say(ex.Message, ToastKind.Error);
        }
    }

    // the editor goes on by itself; what goes wrong is said here
    private async Task TakeNotesAsync(TrackerView view, string name, IReadOnlyList<PipeNote> notes)
    {
        try
        {
            await view.TakeNotesAsync(name, notes);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Say(ex.Message, ToastKind.Error);
        }
    }

    // a text can take notes; a module file is looked at until it is made editable
    private static bool IsTrackerText(BlockNode block)
    {
        string file = TrackerHosts.FileOf(block);
        return file.Length == 0 || file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] ReadModule(string full)
    {
        FileInfo info = new(full);
        if (info.Length > TrackerLimits.Default.MaxFileBytes)
        {
            throw new AmpleException("AMP5814", $"{info.Name} is bigger than a module may be ({TrackerLimits.Default.MaxFileBytes >> 20} MiB).");
        }

        return File.ReadAllBytes(full);
    }

    private static bool IsModule(string full)
    {
        try
        {
            return TrackerFormats.Sniff(ReadModule(full)) is not null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
