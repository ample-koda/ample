using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;

namespace Ample.Serendipity;

/// <summary>The words the .ampletx windows show, made from what the shared export and import code returns (no window, so it can be tested).</summary>
public static class TxText
{
    /// <summary>What an export will do, line by line.</summary>
    /// <param name="impact">The impact.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Impact(JsonObject impact)
    {
        ArgumentNullException.ThrowIfNull(impact);
        List<string> lines = [];
        JsonArray assets = impact["assets"] as JsonArray ?? [];
        long bytes = impact["approximateBytes"]?.GetValue<long>() ?? 0;
        lines.Add($"{Mode(impact["mode"]?.ToString())} of {impact["song"]}: {assets.Count} file(s), about {TxOverview.Size(bytes)}.");
        if (impact["build"] is JsonObject build) lines.Add($"The song builds: {build["blocksInFinalResult"]} of {build["blocksInSong"]} blocks reach the result.");
        lines.Add(impact["master"]?["included"]?.GetValue<bool>() == true ? "The master is included, to listen without building." : "No master is included.");
        foreach (JsonNode? a in assets) lines.Add($"  {a?["path"]}  ({a?["kind"]}, {TxOverview.Size(a?["size"]?.GetValue<long>() ?? 0)})");
        if (impact["leftOut"] is JsonObject left && left["files"]?.GetValue<int>() is > 0 and var n)
        {
            lines.Add($"{n} file(s) of sample sets this song never plays stay out ({TxOverview.Size(left["bytes"]?.GetValue<long>() ?? 0)}); tick 'whole sample sets' to take them.");
        }

        if (impact["derived"] is JsonObject derived)
        {
            lines.Add("Editable after import: " + Join(derived["editableBlocks"]));
            lines.Add("Baked into audio (not in the package as blocks): " + Join(derived["droppedBlocks"]));
            string[] frozen = [.. (derived["paths"] as JsonArray ?? []).Where(x => x?["frozen"]?.GetValue<bool>() == true).Select(x => $"{x!["output"]}")];
            if (frozen.Length > 0) lines.Add("Frozen, with the sound of plugins of this computer: " + string.Join(", ", frozen));
        }

        foreach (JsonNode? w in impact["warnings"] as JsonArray ?? []) lines.Add("Warning: " + w);
        return lines;
    }

    /// <summary>What an import will do, line by line.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Plan(JsonObject plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<string> lines = [$"{plan["package"]} ({plan["kind"]}) into {plan["target"]}: the song becomes {plan["song"]?["to"]}."];
        JsonObject? summary = plan["summary"] as JsonObject;
        lines.Add($"{summary?["same"]} file(s) already there, {summary?["relink"]} found in packs, {summary?["extract"]}"
            + $" written ({TxOverview.Size(summary?["extractBytes"]?.GetValue<long>() ?? 0)}).");
        foreach (JsonNode? d in plan["differences"] as JsonArray ?? []) lines.Add($"{Cap(d?["severity"]?.ToString())}: {d?["message"]} {d?["impact"]}");
        foreach (JsonNode? c in plan["conversions"] as JsonArray ?? []) lines.Add("With convert: " + c?["description"]);
        foreach (JsonNode? a in plan["assets"] as JsonArray ?? [])
        {
            string note = a?["note"] is { } x && x.ToString().Length > 0 ? " - " + x : string.Empty;
            lines.Add($"  {a?["path"]}: {a?["action"]}{(a?["destination"] is { } dest ? " -> " + dest : string.Empty)}{note}");
        }

        if (plan["compatible"]?.GetValue<bool>() == false) lines.Add("This package cannot be imported here as it is: see the errors above, or import it as a new project.");
        return lines;
    }

    /// <summary>What an import did, line by line.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Imported(JsonObject result)
    {
        ArgumentNullException.ThrowIfNull(result);
        List<string> lines = [$"Imported into {result["project"]}: the song is {result["song"]}, {result["writtenCount"]} file(s) written, {result["identicalAlreadyThere"]} already there."];
        foreach (JsonNode? c in result["referenceChanges"] as JsonArray ?? []) lines.Add($"  {c?["from"]} became {c?["to"]}");
        if (result["record"] is { } record) lines.Add("A record of the import is in " + record + ".");
        return lines;
    }

    /// <summary>Which import modes a plan allows.</summary>
    /// <param name="plan">The plan.</param>
    /// <returns>anyway, convert, new-project.</returns>
    public static (bool Anyway, bool Convert, bool NewProject) Options(JsonObject plan) =>
        (plan?["options"]?["anyway"]?.GetValue<bool>() == true, plan?["options"]?["convert"]?.GetValue<bool>() == true, plan?["options"]?["newProject"]?.GetValue<bool>() != false);

    private static string Mode(string? mode) => mode == "derived" ? "A Derived package" : "A Full package";

    private static string Cap(string? s) => string.IsNullOrEmpty(s) ? "Note" : char.ToUpperInvariant(s[0]) + s[1..];

    private static string Join(JsonNode? list) => list is JsonArray a && a.Count > 0 ? string.Join(", ", a.Select(x => x?.ToString())) : "(none)";
}

/// <summary>M3: File &gt; Export as .ampletx: Full or Derived, with the master or not, previewed first, then written into the project.</summary>
public sealed class TxExportWindow : Window
{
    private readonly StudioSession session;
    private readonly string songRelative;
    private readonly Func<IReadOnlyList<OpenText>> openTexts;
    private readonly Action<string> opened;
    private readonly RadioButton full = new() { Content = "Full: the song with every file it uses", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton derived = new() { Content = "Derived: the audio inputs baked, only what comes after them stays editable", Margin = new Thickness(0, 2, 0, 2) };
    private readonly CheckBox master = new() { Content = "Include the master, to listen without building", IsChecked = true, Margin = new Thickness(0, 6, 0, 2) };
    private readonly CheckBox compress = new() { Content = "Also put it in a zip", Margin = new Thickness(0, 2, 0, 2) };
    private readonly CheckBox wholeSets = new() { Content = "Take whole sample sets (also the files this song never plays)", Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBox name = new() { Width = 260, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox report = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button preview = new() { Content = "Preview", Padding = new Thickness(12, 3, 12, 3) };
    private readonly Button export = new() { Content = "Export", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button open = new() { Content = "Open the package", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private CancellationTokenSource? running;
    private string? written;
    private bool chosen;

    internal TxExportWindow(StudioSession session, string songRelative, Func<IReadOnlyList<OpenText>> openTexts, Action<string> opened)
    {
        this.session = session;
        this.songRelative = songRelative;
        this.openTexts = openTexts;
        this.opened = opened;
        Title = "Export " + Path.GetFileName(songRelative) + " as .ampletx";
        Width = 720;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Export as .ampletx");
        System.Windows.Automation.AutomationProperties.SetName(name, "Package name");
        System.Windows.Automation.AutomationProperties.SetName(report, "What the export does");
        name.Text = Path.GetFileNameWithoutExtension(songRelative);
        StackPanel top = new() { Margin = new Thickness(12) };
        foreach (UIElement e in (UIElement[])[full, derived, master, compress, wholeSets]) top.Children.Add(e);
        StackPanel naming = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        naming.Children.Add(new TextBlock { Text = "Name:", VerticalAlignment = VerticalAlignment.Center });
        naming.Children.Add(name);
        naming.Children.Add(new TextBlock { Text = ".ampletx (in exports/)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0), Opacity = 0.8 });
        top.Children.Add(naming);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(preview);
        buttons.Children.Add(export);
        buttons.Children.Add(open);
        top.Children.Add(buttons);
        preview.Click += (_, _) => _ = RunAsync(false);
        export.Click += (_, _) => _ = RunAsync(true);
        open.Click += (_, _) => { if (written is not null) opened(written); };
        full.Click += (_, _) => chosen = true;
        derived.Click += (_, _) => chosen = true;
        Loaded += (_, _) => _ = OfferAsync();
        Closed += (_, _) => running?.Cancel();
        DockPanel root = new();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        report.Margin = new Thickness(12, 0, 12, 12);
        root.Children.Add(report);
        Content = root;
        report.Text = "Preview shows the files that go in and their size; nothing is written until Export. Unsaved changes of the song must be saved first.";
    }

    // plugins of this computer play in a tracker of the song: Derived is offered first (its sound is frozen then), unless the person chose already
    private async Task OfferAsync()
    {
        try
        {
            IReadOnlyList<OpenText> texts = openTexts();
            string[] trackers = await Task.Run(() => session.TxTrackersWithPluginsAsync(songRelative, texts, CancellationToken.None));
            if (trackers.Length == 0 || chosen || running is not null || !IsLoaded) return;
            derived.IsChecked = true;
            report.Text = $"{string.Join(", ", trackers)}: plugins of this computer play in it. Derived is chosen: the package holds the frozen sound, so it plays where the plugins "
                + "are not installed. Choose Full to keep the tracker itself." + Environment.NewLine + report.Text;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // only a proposal: the preview says what is wrong with the song
            System.Diagnostics.Trace.WriteLine("export proposal: " + ex.Message);
        }
    }

    private TxExportRequest Request() => new(
        songRelative,
        derived.IsChecked == true ? "derived" : "full",
        master.IsChecked == true,
        compress.IsChecked == true,
        null,
        string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim(),
        wholeSets.IsChecked == true);

    private async Task RunAsync(bool write)
    {
        if (running is not null) return;
        using CancellationTokenSource cts = new();
        running = cts;
        preview.IsEnabled = export.IsEnabled = false;
        report.Text = write ? "Building and writing the package…" : "Building the song to see what goes in…";
        TxExportRequest request = Request();
        IReadOnlyList<OpenText> texts = openTexts();
        try
        {
            if (write)
            {
                JsonObject result = await Task.Run(() => session.TxExportAsync(request, texts, cts.Token), cts.Token);
                written = result["path"]?.ToString();
                open.IsEnabled = written is not null;
                List<string> lines = [$"Written: {written} ({TxOverview.Size(result["size"]?.GetValue<long>() ?? 0)})."];
                if (result["impact"] is JsonObject impact) lines.AddRange(TxText.Impact(impact));
                report.Text = string.Join(Environment.NewLine, lines);
            }
            else
            {
                JsonObject impact = await Task.Run(() => session.TxPreviewAsync(request, texts, cts.Token), cts.Token);
                report.Text = string.Join(Environment.NewLine, TxText.Impact(impact));
            }
        }
        catch (OperationCanceledException)
        {
            report.Text = "Stopped.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            report.Text = (write ? "Not exported: " : "No preview: ") + ex.Message;
        }
        finally
        {
            running = null;
            preview.IsEnabled = export.IsEnabled = true;
        }
    }
}

/// <summary>M3: File &gt; Import .ampletx: what the package would do here (differences, files, reference changes), then import into this project or as a new one.</summary>
public sealed class TxImportWindow : Window
{
    private readonly StudioSession session;
    private readonly Action<string> openSong;
    private readonly TextBox package = new() { Width = 460, Margin = new Thickness(8, 0, 0, 0) };
    private readonly RadioButton anyway = new() { Content = "Import into this project as it is (keep a record of the differences)", IsChecked = true, Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton convert = new() { Content = "Import and convert (the song's references follow the files)", Margin = new Thickness(0, 2, 0, 2) };
    private readonly RadioButton newProject = new() { Content = "Make a new project from it", Margin = new Thickness(0, 2, 0, 2) };
    private readonly TextBox songName = new() { Width = 220, Margin = new Thickness(8, 0, 0, 0) };
    private readonly TextBox newFolder = new() { Width = 360, Margin = new Thickness(8, 0, 0, 0) };
    private readonly CheckBox embedded = new() { Content = "Use the package's own files even where an installed pack has the same", Margin = new Thickness(0, 6, 0, 2) };
    private readonly TextBox report = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly Button check = new() { Content = "Check", Padding = new Thickness(12, 3, 12, 3) };
    private readonly Button import = new() { Content = "Import", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private CancellationTokenSource? running;
    private string? importedSong;

    internal TxImportWindow(StudioSession session, string? packagePath, Action<string> openSong)
    {
        this.session = session;
        this.openSong = openSong;
        Title = "Import an .ampletx package";
        Width = 760;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Import .ampletx");
        System.Windows.Automation.AutomationProperties.SetName(package, "Package");
        System.Windows.Automation.AutomationProperties.SetName(songName, "Song name");
        System.Windows.Automation.AutomationProperties.SetName(newFolder, "New project folder");
        System.Windows.Automation.AutomationProperties.SetName(report, "What the import does");
        package.Text = packagePath ?? string.Empty;
        StackPanel top = new() { Margin = new Thickness(12) };
        StackPanel pick = new() { Orientation = Orientation.Horizontal };
        pick.Children.Add(new TextBlock { Text = "Package:", VerticalAlignment = VerticalAlignment.Center });
        pick.Children.Add(package);
        Button browse = new() { Content = "Choose…", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(6, 0, 0, 0) };
        browse.Click += (_, _) => Browse();
        pick.Children.Add(browse);
        top.Children.Add(pick);
        foreach (UIElement e in (UIElement[])[anyway, convert, newProject]) top.Children.Add(e);
        top.Children.Add(Row("Song name (empty: from the package):", songName));
        top.Children.Add(Row("New project folder:", newFolder));
        top.Children.Add(embedded);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(check);
        buttons.Children.Add(import);
        Button openIt = new() { Content = "Open the song", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        openIt.Click += (_, _) => { if (importedSong is not null) openSong(importedSong); };
        buttons.Children.Add(openIt);
        top.Children.Add(buttons);
        check.Click += (_, _) => _ = RunAsync(false, openIt);
        import.Click += (_, _) => _ = RunAsync(true, openIt);
        foreach (RadioButton r in (RadioButton[])[anyway, convert, newProject]) r.Checked += (_, _) => import.IsEnabled = false;   // a new mode is checked again first
        package.TextChanged += (_, _) => import.IsEnabled = false;
        Closed += (_, _) => running?.Cancel();
        DockPanel root = new();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        report.Margin = new Thickness(12, 0, 12, 12);
        root.Children.Add(report);
        Content = root;
        report.Text = "Check shows what the import would do here (nothing is written); Import does it. A package from somebody else is read as untrusted: its paths never leave the project.";
    }

    private static StackPanel Row(string label, Control box)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(box);
        return row;
    }

    private void Browse()
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Title = "Choose an .ampletx package", Filter = "AMPLE packages (*.ampletx;*.ampletx.zip)|*.ampletx;*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) package.Text = dialog.FileName;
    }

    private TxImportRequest Request()
    {
        string mode = newProject.IsChecked == true ? "new-project" : convert.IsChecked == true ? "convert" : "anyway";
        string? folder = string.IsNullOrWhiteSpace(newFolder.Text) ? null : newFolder.Text.Trim();
        return new TxImportRequest(
            package.Text.Trim(),
            mode,
            null,
            mode == "new-project" ? folder : null,
            mode == "new-project" && folder is not null ? Path.GetFileName(folder) : null,
            string.IsNullOrWhiteSpace(songName.Text) ? null : songName.Text.Trim(),
            embedded.IsChecked == true,
            null);
    }

    private async Task RunAsync(bool apply, Button openIt)
    {
        if (running is not null) return;
        if (package.Text.Trim().Length == 0)
        {
            report.Text = "Choose a package first.";
            return;
        }

        TxImportRequest request = Request();
        if (request.Mode == "new-project" && request.NewFolder is null)
        {
            report.Text = "Give the folder of the new project (it must not exist yet, or be empty).";
            return;
        }

        using CancellationTokenSource cts = new();
        running = cts;
        check.IsEnabled = import.IsEnabled = false;
        report.Text = apply ? "Importing…" : "Reading the package…";
        try
        {
            if (apply)
            {
                JsonObject result = await Task.Run(() => session.TxImportAsync(request, cts.Token), cts.Token);
                report.Text = string.Join(Environment.NewLine, TxText.Imported(result));
                bool here = result["newProject"]?.GetValue<bool>() != true;
                importedSong = here && result["song"]?.ToString() is { } song ? Path.Combine(session.ProjectRoot, song) : null;
                openIt.IsEnabled = importedSong is not null;
            }
            else
            {
                JsonObject plan = await Task.Run(() => session.TxImportPlanAsync(request, cts.Token), cts.Token);
                report.Text = string.Join(Environment.NewLine, TxText.Plan(plan));
                (bool a, bool c, bool n) = TxText.Options(plan);
                import.IsEnabled = request.Mode switch { "anyway" => a, "convert" => c, _ => n };
                if (!import.IsEnabled) report.Text += Environment.NewLine + "This mode is not possible for this package here; choose another and Check again.";
            }
        }
        catch (OperationCanceledException)
        {
            report.Text = "Stopped.";
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            report.Text = (apply ? "Not imported: " : "Cannot read the package: ") + ex.Message;
        }
        finally
        {
            running = null;
            check.IsEnabled = true;
        }
    }
}
