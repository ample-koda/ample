using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Ample.Language;
using Ample.Storage.Package;

namespace Ample.Serendipity;

/// <summary>A file inside an .ampletx package, as the viewer lists it.</summary>
/// <param name="Path">The path it had in the project.</param>
/// <param name="Role">What it is (song, master, sample, module, ...).</param>
/// <param name="Size">Its size, readable.</param>
/// <param name="Sha256">The first characters of its SHA-256.</param>
public sealed record TxEntryRow(string Path, string Role, string Size, string Sha256);

/// <summary>What an .ampletx package holds, read once off the UI thread (the package is opened read-only, a zip is unwrapped into the project's tmp folder).</summary>
/// <param name="File">The package file.</param>
/// <param name="Summary">The lines of the summary: kind, format, created, application, project, settings, dependencies, warnings.</param>
/// <param name="Entries">The files in it.</param>
/// <param name="SongText">The text of its song, or null.</param>
/// <param name="MasterFile">The master taken out to a temporary file to play, or null when the package has none.</param>
public sealed record TxOverview(string File, IReadOnlyList<string> Summary, IReadOnlyList<TxEntryRow> Entries, string? SongText, string? MasterFile)
{
    /// <summary>The largest master that is taken out to be played.</summary>
    public const long MostMasterBytes = 2L << 30;

    /// <summary>Reads a package.</summary>
    /// <param name="full">The package (resolved inside the project).</param>
    /// <param name="tmpFolder">Where a zip is unwrapped and the master is taken out (a folder of the project's own tmp).</param>
    /// <returns>The overview.</returns>
    public static TxOverview Read(string full, string tmpFolder)
    {
        using TxPackage p = TxPackage.OpenAny(full, tmpFolder);
        JsonObject m = p.Manifest;
        List<string> summary =
        [
            $"Kind: {p.Kind}, format {p.Version.ToString(CultureInfo.InvariantCulture)}, {Size(new FileInfo(p.FilePath).Length)}",
        ];
        void Line(string label, JsonNode? value)
        {
            if (value is null) return;
            string text = value is JsonValue v ? v.ToString() : value.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
            if (text.Length > 600) text = text[..600] + " …";
            summary.Add($"{label}: {text}");
        }

        Line("Created", m["created"]);
        Line("Made with", m["application"]);
        Line("Project", m["project"]);
        Line("Settings", m["settings"]);
        Line("Dependencies", m["dependencies"]);
        Line("Derived", m["derived"]);
        Line("Warnings", m["warnings"]);
        Line("Master", m["master"]);
        TxEntry? song = p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Song);
        TxEntry? master = p.Entries.FirstOrDefault(e => e.Role == AmpleTx.Roles.Master);
        string? songText = song is not null && song.Size < 8 << 20 ? p.ReadText(song) : null;
        string? masterFile = null;
        if (master is not null && master.Size <= MostMasterBytes && IsSha256(master.Sha256))
        {
            Directory.CreateDirectory(tmpFolder);
            string file = System.IO.Path.Combine(tmpFolder, master.Sha256 + ".wav");   // the name is the checked hash, never a name from the package
            if (!System.IO.File.Exists(file))
            {
                string part;
                using (FileStream target = Ample.Audio.IO.AtomicFile.CreateTemp(file, out part))   // a random name made exclusively (issue #2546)
                {
                    try
                    {
                        p.CopyTo(master, target);
                    }
                    catch
                    {
                        target.Dispose();
                        Ample.Audio.IO.AtomicFile.TryDelete(part);
                        throw;
                    }
                }

                Ample.Audio.IO.AtomicFile.MoveOrDelete(part, file, overwrite: true);
            }

            masterFile = file;
        }

        List<TxEntryRow> rows = [.. p.Entries.Select(e => new TxEntryRow(e.Path, e.Role, Size(e.Size), e.Sha256.Length > 12 ? e.Sha256[..12] : e.Sha256))];
        return new TxOverview(System.IO.Path.GetFileName(full), summary, rows, songText, masterFile);
    }

    // a SHA-256 written as 64 lower-case hex digits and nothing else (it names the file the master is taken out to)
    private static bool IsSha256(string text) => text.Length == 64 && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>A size in bytes, readable.</summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The text.</returns>
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => bytes.ToString(CultureInfo.InvariantCulture) + " B",
        < 1024 * 1024 => (bytes / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
        < 1024L * 1024 * 1024 => (bytes / 1024.0 / 1024).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
        _ => (bytes / 1024.0 / 1024 / 1024).ToString("0.##", CultureInfo.InvariantCulture) + " GB",
    };
}

/// <summary>
/// An .ampletx package as a read-only document tab (plan V4, the web's package viewer in <c>web/app/package.js</c>): what it is, what it was made with and from, its
/// files with their roles and hashes, the text of its song, and its master to play. Nothing in the package is run or written into the project.
/// </summary>
public sealed class TxPackageDocument : UserControl, IStudioDocument, IBinaryViewer
{
    private readonly AudioPlayer player = new();
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(10, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    /// <summary>Initializes a new instance of the <see cref="TxPackageDocument"/> class.</summary>
    /// <param name="path">The full path of the package.</param>
    /// <param name="overview">What it holds.</param>
    public TxPackageDocument(string path, TxOverview overview)
    {
        ArgumentNullException.ThrowIfNull(overview);
        Path = path;
        Overview = overview;
        System.Windows.Automation.AutomationProperties.SetName(this, "Package " + overview.File);
        DockPanel root = new() { Margin = new Thickness(12) };
        StackPanel head = new();
        head.Children.Add(new TextBlock { Text = overview.File + " (read-only)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        foreach (string line in overview.Summary) head.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Margin = new Thickness(0, 0, 0, 2) });
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 8) };
        Button play = new() { Content = "Play the master", Padding = new Thickness(10, 2, 10, 2), IsEnabled = overview.MasterFile is not null };
        Button stop = new() { Content = "Stop", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(play, "Play the master");
        play.Click += (_, _) => PlayMaster();
        stop.Click += (_, _) => { player.Stop(); status.Text = "Stopped."; };
        actions.Children.Add(play);
        actions.Children.Add(stop);
        Button import = new() { Content = "Import…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        System.Windows.Automation.AutomationProperties.SetName(import, "Import the package");
        import.Click += (_, _) => ImportRequested?.Invoke(Path);
        actions.Children.Add(import);
        actions.Children.Add(status);
        if (overview.MasterFile is null) status.Text = "This package has no master to play.";
        head.Children.Add(actions);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        ListView files = new() { ItemsSource = overview.Entries };
        System.Windows.Automation.AutomationProperties.SetName(files, "Files in the package");
        GridView view = new();
        foreach ((string header, string property, double width) in (IEnumerable<(string, string, double)>)
            [("Path", nameof(TxEntryRow.Path), 320), ("Role", nameof(TxEntryRow.Role), 100), ("Size", nameof(TxEntryRow.Size), 80), ("SHA-256", nameof(TxEntryRow.Sha256), 120)])
        {
            view.Columns.Add(new GridViewColumn { Header = header, DisplayMemberBinding = new Binding(property), Width = width });
        }

        files.View = view;
        TabControl tabs = new();
        System.Windows.Automation.AutomationProperties.SetName(tabs, "Package views");
        tabs.Items.Add(new TabItem { Header = $"Files ({overview.Entries.Count.ToString(CultureInfo.InvariantCulture)})", Content = files });
        if (overview.SongText is { } text)
        {
            TextBox song = new()
            {
                Text = text,
                IsReadOnly = true,
                FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            System.Windows.Automation.AutomationProperties.SetName(song, "The song in the package");
            tabs.Items.Add(new TabItem { Header = "Song", Content = song });
        }

        root.Children.Add(tabs);
        Content = root;
    }

    /// <summary>Gets what the package holds.</summary>
    public TxOverview Overview { get; }

    /// <summary>Gets or sets the place in the file; a read-only viewer has none.</summary>
    public DocumentPlace Place { get; set; }

    /// <inheritdoc/>
    public string Path { get; }

    /// <inheritdoc/>
    public string Text => string.Empty;

    /// <inheritdoc/>
    public bool Dirty => false;

    /// <inheritdoc/>
    public IReadOnlyList<Diagnostic> Diagnostics => [];

    /// <inheritdoc/>
    public event Action? DirtyChanged
    {
        add { }
        remove { }
    }

    /// <inheritdoc/>
    public event Action<string>? StatusChanged;

    /// <summary>Raised with the package path when Import is pressed (M3: the import window opens on it).</summary>
    public event Action<string>? ImportRequested;

    /// <summary>Whether a path is an .ampletx package (plain or zipped) that opens in this viewer.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for .ampletx and .ampletx.zip.</returns>
    public static bool Is(string path) =>
        (path ?? string.Empty).EndsWith(".ampletx", StringComparison.OrdinalIgnoreCase) || (path ?? string.Empty).EndsWith(".ampletx.zip", StringComparison.OrdinalIgnoreCase);

    private void PlayMaster()
    {
        if (Overview.MasterFile is not { } file) return;
        try
        {
            player.Play(File.OpenRead(file), TimeSpan.Zero);
            status.Text = "Playing the master of the package.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            status.Text = "The master cannot be played: " + ex.Message;
        }
    }

    /// <inheritdoc/>
    public Task SaveAsync()
    {
        StatusChanged?.Invoke(Overview.File + " is shown read-only: there is nothing to save.");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public void Undo() => StatusChanged?.Invoke("Nothing to undo.");

    /// <inheritdoc/>
    public void Redo() => StatusChanged?.Invoke("Nothing to redo.");

    /// <inheritdoc/>
    public void GoToLine(int line, int col)
    {
    }

    /// <inheritdoc/>
    public void ApplyEditorSettings(EditorSettings settings)
    {
    }

    /// <inheritdoc/>
    public void ApplyReduxSettings(ReduxSettings settings)
    {
    }

    /// <inheritdoc/>
    public void FlushRedux()
    {
    }

    /// <inheritdoc/>
    public bool KeepDraft() => true;

    /// <inheritdoc/>
    public void DiscardChanges()
    {
    }

    /// <inheritdoc/>
    public void RestoreDraft(string text)
    {
    }

    /// <inheritdoc/>
    public void RestoreText(string text, string description) => StatusChanged?.Invoke(Overview.File + " is read-only.");

    /// <inheritdoc/>
    public void MarkSaved(string text)
    {
    }

    /// <inheritdoc/>
    public bool Revert() => false;

    /// <inheritdoc/>
    public void DiscardDraft(RecoveryDraft draft)
    {
    }

    /// <inheritdoc/>
    public void ShowReplace()
    {
    }

    /// <inheritdoc/>
    public bool RunEditorCommand(string id) => false;

    /// <inheritdoc/>
    public void Close() => player.Dispose();
}
