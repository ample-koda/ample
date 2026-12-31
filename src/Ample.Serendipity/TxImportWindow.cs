using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Core.Abstractions;
using Ample.Plugins.Package;

namespace Ample.Serendipity;

/// <summary>
/// M3: File &gt; Import &gt; Shared song (.ampletx): what the package would do here (tiles, differences, the changed song lines, a table of the files),
/// then import into this project or as a new one. Laid out after the package dialog of the web Studio; both show the one plan of <c>TxImport</c>.
/// </summary>
public sealed class TxImportWindow : Window
{
    private readonly StudioSession session;
    private readonly Action<string> openSong;
    private readonly TextBox package = new() { Margin = new Thickness(8, 0, 0, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock intro = TxLook.Hint(string.Empty);
    private readonly RadioButton anyway = TxLook.Option(new RadioButton { IsChecked = true }, "Import as it is", "Use this project as it is and keep a record of the differences.");
    private readonly RadioButton convert = TxLook.Option(new RadioButton(), "Try to convert", "The song's references follow the files; only the lines listed below change.");
    private readonly RadioButton newProject = TxLook.Option(new RadioButton(), "Create a new project from the package", "A new project with its own identity; this project is not changed.");
    private readonly TextBox songName = new();
    private readonly TextBox newFolder = new();
    private readonly StackPanel newFolderRow = new() { Visibility = Visibility.Collapsed };
    private readonly CheckBox embedded = TxLook.Option(new CheckBox(), "Use the files in the package", "Even when an installed pack has the same content.");
    private readonly StackPanel samples = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock question = TxLook.Hint(string.Empty);
    private readonly RadioButton asPackage = TxLook.Option(
        new RadioButton { GroupName = "samples", IsChecked = true }, "The same folders as in the package", "The song stays as it is when those places are free.");
    private readonly RadioButton inFolder = TxLook.Option(new RadioButton { GroupName = "samples" }, "A folder in this project", "The song is changed to read its samples there.");
    private readonly TextBox samplesFolder = new() { FontFamily = TxLook.Mono, Margin = new Thickness(22, 2, 0, 0) };
    private readonly StackPanel plan = new();
    private readonly StackPanel changes = new();
    private readonly StackPanel done = new();
    private readonly Controls.PathTextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Button check = new() { Content = "Check", Padding = new Thickness(14, 4, 14, 4) };
    private readonly Button import = new() { Content = "Import", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Button openIt = new() { Content = "Open the song", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
    private readonly Dictionary<string, string> overrides = new(StringComparer.Ordinal);
    private bool bySelf;   // the window sets the way of importing itself, after a plan
    private int places;   // goes up when another plan is shown, the places are forgotten or the window closes: the boxes of before are not read any more
    private readonly List<Action> typed = [];   // reads the box of each place of the plan that is shown
    private readonly Dictionary<string, string> standard = new(StringComparer.Ordinal);   // the place a plan gave a file when no other was asked for
    private readonly StackPanel body = new() { Margin = new Thickness(18, 14, 18, 8) };
    private CancellationTokenSource? running;
    private string? shown;   // the fingerprint of the plan on the screen; null when a choice changed since, and then there is nothing to import
    private string? importedSong;
    private int choices;   // counts the changes of what the person chose

    internal TxImportWindow(StudioSession session, string? packagePath, Action<string> openSong)
    {
        this.session = session;
        this.openSong = openSong;
        Title = "Import a package";
        Width = 900;
        Height = 840;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Import .ampletx");
        System.Windows.Automation.AutomationProperties.SetName(package, "Package");
        System.Windows.Automation.AutomationProperties.SetName(songName, "Song name");
        System.Windows.Automation.AutomationProperties.SetName(newFolder, "New project folder");
        System.Windows.Automation.AutomationProperties.SetName(status, "What the import does");
        System.Windows.Automation.AutomationProperties.SetName(samplesFolder, "Folder for the samples");
        package.Text = UserFolderText.Shown(packagePath);
        Content = Layout();
        Wire();
        ShowIntro();
    }

    private static Grid Field(string label, TextBox box)
    {
        Grid row = new() { Margin = new Thickness(0, 6, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock text = new() { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 10, 0) };
        Grid.SetColumn(box, 1);
        row.Children.Add(text);
        row.Children.Add(box);
        return row;
    }

    private static string Action(JsonNode? a) => a?["action"]?.ToString() switch
    {
        "same" => "identical file already there",
        "relink" => "relinked (same SHA-256 elsewhere)",
        "pack-installed" => "relinked to the installed pack",
        "extract" => "extracted",
        "relocate" => "extracted elsewhere (place taken)",
        "kept" => "not used: the project keeps its own",
        var other => other ?? string.Empty,
    };

    private static string Short(string? sha) => sha is { Length: > 8 } ? sha[..8] : sha ?? string.Empty;

    private DockPanel Layout()
    {
        foreach (JsonNode? stopped in session.TxStoppedImports()) body.Children.Add(Stopped(stopped!.AsObject()));
        Grid pick = new();
        pick.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pick.ColumnDefinitions.Add(new ColumnDefinition());
        pick.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Button browse = new() { Content = "Choose…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        browse.Click += (_, _) => Browse();
        Grid.SetColumn(package, 1);
        Grid.SetColumn(browse, 2);
        pick.Children.Add(new TextBlock { Text = "Package", VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold });
        pick.Children.Add(package);
        pick.Children.Add(browse);
        body.Children.Add(pick);
        intro.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(intro);
        body.Children.Add(TxLook.Heading("How to import"));
        foreach (UIElement e in (UIElement[])[anyway, convert, newProject]) body.Children.Add(e);
        newFolderRow.Margin = new Thickness(22, 0, 0, 4);
        newFolderRow.Children.Add(Field("New project folder", newFolder));
        body.Children.Add(newFolderRow);
        body.Children.Add(Field("Song name (empty: from the package)", songName));
        embedded.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(embedded);
        samples.Children.Add(TxLook.Heading("Where do the samples go?"));
        foreach (UIElement e in (UIElement[])[question, asPackage, inFolder, samplesFolder]) samples.Children.Add(e);
        body.Children.Add(samples);
        body.Children.Add(plan);
        body.Children.Add(done);
        ScrollViewer scroll = new() { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Border bar = new() { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(18, 10, 18, 12) };
        bar.SetResourceReference(Border.BorderBrushProperty, "Line");
        bar.SetResourceReference(Border.BackgroundProperty, "Panel");
        DockPanel bottom = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (Button b in (Button[])[check, import, openIt]) buttons.Children.Add(b);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(status);
        bar.Child = bottom;
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(scroll);
        return root;
    }

    private void Wire()
    {
        check.Click += (_, _) => _ = RunAsync(false);
        import.Click += (_, _) => _ = RunAsync(true);
        openIt.Click += (_, _) => { if (importedSong is not null) openSong(importedSong); };
        foreach (RadioButton r in (RadioButton[])[anyway, convert, newProject])
        {
            r.Checked += (_, _) =>
            {
                CheckFirst();   // a new mode is checked again first
                if (!bySelf) standard.Clear();   // and may give a file another place; not when the window chose the way itself, with the plan that is shown next
                newFolderRow.Visibility = newProject.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
            };
        }

        package.TextChanged += (_, _) =>
        {
            CheckFirst();
            samples.Visibility = Visibility.Collapsed;   // another package: asked again when it has samples
            asPackage.IsChecked = true;
            ForgetPlaces();
            plan.Children.Clear();
            typed.Clear();
            ShowIntro();
        };
        foreach (RadioButton r in (RadioButton[])[asPackage, inFolder])
        {
            r.Click += (_, _) =>
            {
                ForgetPlaces();

                // fire-and-forget-ok: RunAsync catches its own failures and shows them in the status line; the song change is shown at once
                _ = RunAsync(false);
            };
        }

        samplesFolder.TextChanged += (_, _) =>
        {
            if (samples.Visibility != Visibility.Visible) return;
            CheckFirst();
            ForgetPlaces();
            inFolder.IsChecked = true;
        };
        songName.TextChanged += (_, _) => CheckFirst();
        newFolder.TextChanged += (_, _) =>
        {
            CheckFirst();
            standard.Clear();   // another project may give a file another place
        };
        embedded.Click += (_, _) => CheckFirst();
        Loaded += (_, _) => { if (package.Text.Length > 0) _ = RunAsync(false); };
        Closed += (_, _) =>
        {
            running?.Cancel();
            places++;   // no row is read after the window is closed
            typed.Clear();
        };
    }

    // another package, or another folder for the samples: the places that were asked for, and those the plan gave by itself, are of before
    private void ForgetPlaces()
    {
        overrides.Clear();
        standard.Clear();
        places++;
        CheckFirst();   // the plan on the screen was made with them
    }

    // a choice changed: the plan on the screen, and one that is still being made, are not what an import would do now
    private void CheckFirst()
    {
        shown = null;
        choices++;
        import.IsEnabled = false;
    }

    private void ShowIntro()
    {
        string name = package.Text.Trim().Length > 0 ? Path.GetFileName(UserFolderText.Real(package.Text)) : "The package";
        intro.Text = $"{name} is only read. Nothing is written until you choose Import, and nothing that exists is overwritten. "
            + "A package from somebody else is read as untrusted: its paths never leave the project.";
        Say("Check shows what the import would do here.");
    }

    private void Say(string text, bool error = false)
    {
        status.Text = text;
        status.SetResourceReference(TextBlock.ForegroundProperty, error ? "Error" : "Muted");
    }

    // an import that stopped halfway: nothing happens to it until the person chooses
    private Border Stopped(JsonObject stopped)
    {
        string id = stopped["id"]!.ToString();
        bool can = stopped["canFinish"]!.GetValue<bool>();
        Controls.PathTextBlock said = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
        said.Text = $"The import of {stopped["song"]} stopped halfway." + (can ? string.Empty : " It cannot be finished any more: a file of it is gone, or its place has another file now.");
        StackPanel inside = new();
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        Button finish = new() { Content = "Finish the import", Padding = new Thickness(12, 3, 12, 3), IsEnabled = can };
        Button back = new() { Content = "Take it back", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        finish.Click += (_, _) => Resolve(true);
        back.Click += (_, _) => Resolve(false);
        buttons.Children.Add(finish);
        buttons.Children.Add(back);
        inside.Children.Add(said);
        inside.Children.Add(buttons);
        Border box = new() { Child = inside, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 0, 0, 12) };
        box.SetResourceReference(Border.BorderBrushProperty, "Warning");
        return box;

        void Resolve(bool whole)
        {
            try
            {
                session.TxResolveImport(id, whole);
                said.Text = whole ? $"The import of {stopped["song"]} is finished." : $"The import of {stopped["song"]} was taken back.";
                buttons.Visibility = Visibility.Collapsed;
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                said.Text = ex.Message;
            }
        }
    }

    private void Browse()
    {
        Microsoft.Win32.OpenFileDialog dialog = new() { Title = "Choose an .ampletx package", Filter = "AMPLE packages (*.ampletx;*.ampletx.zip)|*.ampletx;*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) package.Text = UserFolderText.Shown(dialog.FileName);
    }

    private TxImportRequest Request()
    {
        string mode = newProject.IsChecked == true ? "new-project" : convert.IsChecked == true ? "convert" : "anyway";
        string? folder = string.IsNullOrWhiteSpace(newFolder.Text) ? null : UserFolderText.Real(newFolder.Text);
        return new TxImportRequest(
            UserFolderText.Real(package.Text),
            mode,
            null,
            mode == "new-project" ? folder : null,
            mode == "new-project" && folder is not null ? Path.GetFileName(folder) : null,
            string.IsNullOrWhiteSpace(songName.Text) ? null : songName.Text.Trim(),
            embedded.IsChecked == true,
            overrides.Count > 0 ? new Dictionary<string, string>(overrides, StringComparer.Ordinal) : null)
        {
            SamplesFolder = samples.Visibility == Visibility.Visible && inFolder.IsChecked == true ? samplesFolder.Text : null,
        };
    }

    private async Task RunAsync(bool apply)
    {
        if (running is not null) return;
        if (package.Text.Trim().Length == 0)
        {
            Say("Choose a package first.", true);
            return;
        }

        // A place that was typed and whose box still has the focus (Enter, an access key, automation) is a choice too: it is taken now, and an import waits for a new check
        foreach (Action take in typed.ToArray()) take();
        if (apply && shown is null) return;
        TxImportRequest request = Request() with { Shown = apply ? shown : null };
        if (request.Mode == "new-project" && request.NewFolder is null)
        {
            Say("Give the folder of the new project (it must not exist yet, or be empty).", true);
            return;
        }

        if (request.SamplesFolder is { } into && string.IsNullOrWhiteSpace(into))
        {
            Say("Give the folder for the samples, for example samples/song.", true);
            return;
        }

        using CancellationTokenSource cts = new();
        running = cts;
        check.IsEnabled = import.IsEnabled = body.IsEnabled = false;   // nothing is chosen while it works
        shown = null;
        Say(apply ? "Importing…" : "Reading the package…");
        try
        {
            if (apply) await ApplyAsync(request, cts.Token);
            else await CheckAsync(request, cts.Token);
        }
        catch (AmpleException ex) when (apply && ex.DiagnosticCode == "AMP5447")
        {
            Say(ex.Message + " Press Check.", true);
        }
        catch (OperationCanceledException)
        {
            Say("Stopped.");
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            Say((apply ? "Not imported: " : "Cannot read the package: ") + ex.Message, true);
        }
        finally
        {
            running = null;
            check.IsEnabled = body.IsEnabled = true;
        }
    }

    private async Task ApplyAsync(TxImportRequest request, CancellationToken token)
    {
        JsonObject result = await Task.Run(() => session.TxImportAsync(request, token), token);
        IReadOnlyList<string> lines = TxText.Imported(result);
        Say(lines[0]);
        status.SetResourceReference(TextBlock.ForegroundProperty, "StatusGood");
        done.Children.Clear();
        done.Children.Add(TxLook.Heading("Imported"));
        foreach (string line in lines) done.Children.Add(new TextBlock { Text = line.Trim(), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });
        bool here = result["newProject"]?.GetValue<bool>() != true;
        importedSong = here && result["song"]?.ToString() is { } song ? Path.Combine(session.ProjectRoot, song) : null;
        openIt.IsEnabled = importedSong is not null;
    }

    private async Task CheckAsync(TxImportRequest request, CancellationToken token)
    {
        int asked = choices;
        JsonObject result = await Task.Run(() => session.TxImportPlanAsync(request, token), token);
        if (asked != choices)
        {
            Say("What you chose changed while the package was read. Press Check again.", true);
            return;
        }

        if (samples.Visibility != Visibility.Visible && TxText.Samples(result) is { } ask)
        {
            question.Text = ask.Question;
            samplesFolder.Text = ask.Suggested;
            samples.Visibility = Visibility.Visible;
        }

        string said = string.Empty;
        (bool a, bool c, bool n) = TxText.Options(result);
        if (request.Mode == "convert" && !c && a)
        {
            (bySelf, anyway.IsChecked, bySelf) = (true, true, false);
            request = request with { Mode = "anyway" };
            said = "Nothing changes in the song, so Import as it is is chosen.";
        }
        else if (request.Mode == "anyway" && !a && c)
        {
            (bySelf, convert.IsChecked, bySelf) = (true, true, false);
            request = request with { Mode = "convert" };
            said = "The song has to change to find its files, so Try to convert is chosen.";
        }

        Show(result);
        done.Children.Clear();
        import.IsEnabled = request.Mode switch { "anyway" => a, "convert" => c, _ => n };
        shown = import.IsEnabled ? result["fingerprint"]?.ToString() : null;
        if (result["compatible"]?.GetValue<bool>() == false) Say("This package cannot be imported with this AMPLE, also not as a new project: see the errors.", true);
        else if (!import.IsEnabled) Say("This way is not possible for this package here; choose another and Check again.", true);
        else Say((said + " Import does what is shown.").Trim());
    }

    // the plan, as the web dialog shows it: tiles, the differences, the changed song lines and the files
    private void Show(JsonObject result)
    {
        // The rows of the plan before this one are of before: a box that had the focus, a late event or automation that kept the element can still
        // raise an event on one, and it would put an older place back or ask for a check of a plan that was just made
        places++;
        typed.Clear();
        plan.Children.Clear();
        JsonObject? s = result["summary"] as JsonObject;
        UniformGrid tiles = new() { Columns = 4, Margin = new Thickness(0, 18, -8, 0) };
        tiles.Children.Add(TxLook.Tile("Package", result["kind"]?.ToString() == "derived" ? "Derived" : "Full", Path.GetFileName($"{result["package"]}")));
        tiles.Children.Add(TxLook.Tile("Identical already", $"{s?["same"]}", "same SHA-256 at the same place"));
        tiles.Children.Add(TxLook.Tile("Relinked", $"{s?["relink"]}", "same SHA-256 elsewhere or in an installed pack"));
        tiles.Children.Add(TxLook.Tile("Extracted", $"{s?["extract"]}", TxOverview.Size(s?["extractBytes"]?.GetValue<long>() ?? 0)));
        plan.Children.Add(tiles);
        ShowChanges(result);
        plan.Children.Add(TxLook.Heading("Compared with this AMPLE"));
        JsonArray differences = result["differences"] as JsonArray ?? [];
        if (differences.Count == 0) plan.Children.Add(TxLook.Hint("No differences found: the formats, block versions, renderers and plugins of the package are the ones of this AMPLE."));
        foreach (JsonNode? d in differences) plan.Children.Add(Difference(d));
        JsonArray assets = result["assets"] as JsonArray ?? [];
        plan.Children.Add(TxLook.Heading($"Files ({assets.Count})"));
        (string, GridLength)[] columns =
        [
            ("File in the package", new GridLength(1.2, GridUnitType.Star)), ("Stored original", new GridLength(1.2, GridUnitType.Star)),
            ("What happens", new GridLength(1.3, GridUnitType.Star)), ("Where it will be", new GridLength(1.4, GridUnitType.Star)),
            ("SHA-256", new GridLength(76)), ("Size", new GridLength(64)),
        ];
        plan.Children.Add(TxLook.Table(columns, [.. assets.Select(FileRow)]));
    }

    private static DockPanel Difference(JsonNode? d)
    {
        DockPanel row = new() { Margin = new Thickness(0, 2, 0, 4) };
        Border chip = TxLook.Chip(d?["severity"]?.ToString() ?? "note");
        DockPanel.SetDock(chip, Dock.Left);
        StackPanel text = new();
        text.Children.Add(new TextBlock { Text = $"{d?["message"]}", TextWrapping = TextWrapping.Wrap });
        if (d?["impact"]?.ToString() is { Length: > 0 } impact) text.Children.Add(TxLook.Hint(impact));
        row.Children.Add(chip);
        row.Children.Add(text);
        return row;
    }

    private void ShowChanges(JsonObject result)
    {
        changes.Children.Clear();
        JsonArray files = result["changes"] as JsonArray ?? [];
        JsonArray conversions = result["conversions"] as JsonArray ?? [];
        if (files.Count == 0 && conversions.Count == 0) return;
        plan.Children.Add(TxLook.Heading("What would change in the song (Try to convert)"));
        foreach (JsonNode? file in files)
        {
            JsonArray shown = file?["lines"] as JsonArray ?? [];
            int count = file?["count"]?.GetValue<int>() ?? shown.Count;
            string title = $"{file?["to"]}: {count} {(count == 1 ? "line changes" : "lines change")}";
            changes.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 4) });
            foreach (JsonNode? l in shown) changes.Children.Add(TxLook.Changed($"{l?["line"]}", $"{l?["before"]}", $"{l?["after"]}"));
            if (count > shown.Count) changes.Children.Add(TxLook.Hint($"And {count - shown.Count} more."));
        }

        if (files.Count == 0)
        {
            foreach (JsonNode? c in conversions) changes.Children.Add(new TextBlock { Text = $"{c?["description"]}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });
        }

        plan.Children.Add(changes);
    }

    private FrameworkElement[] FileRow(JsonNode? a)
    {
        string path = $"{a?["path"]}";
        string action = $"{a?["action"]}";
        string note = $"{a?["note"]}";
        FrameworkElement where;
        if (action is "extract" or "relocate")
        {
            TextBox box = new() { Text = $"{a?["destination"]}", FontFamily = TxLook.Mono, ToolTip = "The place can be changed before anything is written" };
            System.Windows.Automation.AutomationProperties.SetName(box, "Where to extract " + path);
            // Three places: the standard one (what the plan gives when nothing is asked), the one that was asked for, and the one this plan chose, which is in the box
            // and differs from what was asked when another file was there. The plan gives back only the last.
            string shownPlace = $"{a?["destination"]}";
            string? asked = overrides.GetValueOrDefault(path);   // nothing is chosen while a plan is made: this is what the plan was made with
            if (asked is null) standard[path] = shownPlace;
            int mine = places;
            void Take()
            {
                if (mine != places) return;   // a row of a plan whose places were forgotten
                string wanted = box.Text.Trim();
                // not known after another way of importing or another project folder, for a file with a change: only a new plan without the change says it
                string? first = standard.GetValueOrDefault(path) ?? (asked is null ? shownPlace : null);
                if (wanted.Length == 0 && first is not null) box.Text = wanted = first;   // an empty box is the standard place
                // the standard place asks for nothing; what this plan shows is what it was asked for; anything else is asked for as typed
                string? now = wanted.Length == 0 || wanted == first ? null : wanted == shownPlace ? asked : wanted;
                if (now == overrides.GetValueOrDefault(path)) return;   // a visit without a change
                if (now is null) overrides.Remove(path);
                else overrides[path] = now;
                CheckFirst();
                Say("The place of " + path + " changed: Check again to see what that does.");
            }

            box.LostFocus += (_, _) => Take();
            typed.Add(Take);
            where = box;
        }
        else
        {
            where = TxLook.Cell(action switch { "pack-installed" => $"{a?["originalPath"]}", "relink" => $"{a?["foundAt"]}", _ => $"{a?["destination"]}" }, true);
        }

        return
        [
            TxLook.Cell(path, true),
            TxLook.Cell($"{a?["originalName"]} · {a?["originalPath"]}"),
            TxLook.Cell(Action(a), tip: note.Length > 0 ? note : null),
            where,
            TxLook.Cell(Short(a?["sha256"]?.ToString()), true, $"{a?["sha256"]}"),
            new TextBlock { Text = TxOverview.Size(a?["size"]?.GetValue<long>() ?? 0), HorizontalAlignment = HorizontalAlignment.Right },
        ];
    }
}
