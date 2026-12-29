using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Tracker;
using Microsoft.Win32;

namespace Ample.Serendipity.Tracker;

/// <summary>Every command: from a key, from a menu, and with a question first.</summary>
public sealed partial class TrackerView
{
    // commands that are a gesture in a panel, or that another window asks for: they stand in no menu
    private static readonly HashSet<string> NoMenu =
        ["set-many", "type-note", "envelope-point", "draw", "instrument-set", "sample-set", "song-set", "opl-set", "find-replace", "paste"];

    /// <summary>Gets or sets what gives the values of a command instead of a window. For tests.</summary>
    internal Func<TrackerCommandInfo, IReadOnlyDictionary<string, string>, IReadOnlyDictionary<string, string>?>? Answered { get; set; }

    /// <summary>Does a command of the key table.</summary>
    /// <param name="command">Its id.</param>
    public void Do(string command)
    {
        switch (command)
        {
            case "copy": Copy(); break;
            case "cut":
                Copy();
                if (Allowed()) Controller.Do((g, m) => TrackerActions.Do("clear", g.Selection is null ? g with { Selection = g.Range() } : g, m));
                break;
            case "paste": Paste("overwrite"); break;
            case "paste-mix": Paste("mix"); break;
            case "paste-insert": Paste("insert"); break;
            case "paste-overflow":
                if (Allowed() && ClipboardText() is { } text) Controller.Do((g, m) => TrackerClipboard.PasteOverflow(g, m, text));
                break;
            case "amplify": _ = AskAsync("amplify"); break;
            case "play-row" or "play-row-note": Start(PlayRowAsync()); break;
            case "play-here": Start(PlayHereAsync()); break;
            case "play-pattern": Start(PlayPatternAsync()); break;
            case "stop": Stop(); break;
            case "mute": _ = MuteAsync(Controller.Grid.Channel); break;
            case "solo": Solo(Controller.Grid.Channel); break;
            case "go-to": GoToAsked(); break;
            case "find": new TrackerFindWindow(this) { Owner = Window.GetWindow(this) }.Show(); break;
            case "effect-help": EffectHelp(); break;
            case "area-next": NextArea(1); break;
            case "area-previous": NextArea(-1); break;
            default:
                Controller.Do((g, m) =>
                {
                    TrackerGridStep? made = TrackerActions.Do(command, g, m);
                    // the question about a module file belongs to a change, not to a move of the cursor
                    return made?.Command is null || Allowed() ? made : null;
                });
                break;
        }
    }

    /// <summary>Runs a command of the menus; one with values asks for them first.</summary>
    /// <param name="op">The operation.</param>
    /// <param name="start">Values to begin with.</param>
    /// <param name="order">The order it is about, or null for the one of the cursor.</param>
    /// <param name="channel">The channel it is about, or null for the one of the cursor.</param>
    /// <returns>Whether the text changed.</returns>
    public async Task<bool> AskAsync(string op, IReadOnlyDictionary<string, string>? start = null, int? order = null, int? channel = null)
    {
        if (TrackerCommandTable.Find(op) is not { } info || Controller.Module is not { } module || !Allowed()) return false;
        // where the command goes to is fixed now: the cursor can be somewhere else when the window closes
        TrackerCommandContext context = Controller.Context with { Grid = Controller.Grid with { Order = order ?? Controller.Grid.Order, Channel = channel ?? Controller.Grid.Channel } };
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        foreach (TrackerField field in info.Fields.Where(f => f.Kind != "context")) values[field.Name] = start?.GetValueOrDefault(field.Name) ?? field.Default;
        Dictionary<string, string> before = new(values, StringComparer.Ordinal);
        if (info.Title.EndsWith("...", StringComparison.Ordinal))
        {
            UIElement? extra = op == "clean-up" ? UnusedList(module) : null;
            IReadOnlyDictionary<string, string>? given = Answered is { } test ? test(info, values) : TrackerCommandDialog.Ask(Window.GetWindow(this), info, values, BrowseSampleAsync, extra);
            if (given is null) return false;
            foreach ((string name, string value) in given) values[name] = value;
        }

        if (op == "pattern-resize" && int.TryParse(values["rows"], out int rows)
            && TrackerCommands.ResizeQuestion(module, context.Grid.Pattern, rows, values["where"]) is { } question
            && Ask("Change the length", question, ["Change the length", "Cancel"]) != 0) return false;
        if (op == "convert-format" && !await LossesAcceptedAsync(module, values["to"])) return false;
        TrackerEditCommand? command = TrackerCommands.Make(op, context, values, out string? problem, before);
        if (command is not null) return await Controller.Run(command, info.Title.TrimEnd('.'));
        if (problem is not null) Say(problem);
        return false;
    }

    // what the other format cannot hold is named before the change, as in the window of the export
    private async Task<bool> LossesAcceptedAsync(TrackerModule module, string to)
    {
        if (!Enum.TryParse(to, ignoreCase: true, out TrackerFormat target) || target == module.Profile.Format) return true;
        TrackerWritePlan plan = await Task.Run(() => TrackerFormats.PlanWrite(module, new TrackerWriteOptions(target), CancellationToken.None));
        if (plan.Losses.Count == 0) return true;
        string lost = string.Join("\n", plan.Losses.Select(l =>
            l.What + (l.Count > 1 ? $" ({TrackerCells.Number(l.Count)} times)" : string.Empty) + (l.ChangesSound ? ": can be heard" : string.Empty)));
        return Ask("Change the format", $"This gets lost in {TrackerCells.FormatNames[(int)target]}:\n{lost}", ["Change the format", "Cancel"]) == 0;
    }

    /// <summary>Asks for a sound file, and copies one from outside the project next to the module's own.</summary>
    /// <returns>The path as the text of the module writes it, or null.</returns>
    internal async Task<string?> BrowseSampleAsync()
    {
        OpenFileDialog dialog = new() { Title = "Choose a sound", Filter = "Sounds|*.wav;*.flac;*.mp3;*.ogg;*.aif;*.aiff|WAV files|*.wav", InitialDirectory = Host.ProjectRoot };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? await TakeAsync(dialog.FileName) : null;
    }

    /// <summary>Puts a sound file of the machine in the project.</summary>
    /// <param name="file">The file.</param>
    /// <returns>The path as the text writes it, or null when it cannot be read.</returns>
    internal async Task<string?> TakeAsync(string file)
    {
        string root = Host.ProjectRoot, folder = Host.SampleFolder();
        try
        {
            return Host.AsWritten(await Task.Run(() => TrackerTakenFile.Take(root, folder, file)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Ample.Core.Abstractions.AmpleException or ArgumentException)
        {
            Say(ex.Message);
            return null;
        }
    }

    private static TextBlock UnusedList(TrackerModule module)
    {
        TrackerUnused u = TrackerCommands.Unused(module);
        string Line(string what, IReadOnlyCollection<int> numbers) => numbers.Count == 0 ? $"{what}: all are used."
            : $"{what} that nothing uses: {string.Join(", ", numbers.Take(40))}{(numbers.Count > 40 ? "…" : string.Empty)}.";
        return new TextBlock
        {
            Text = string.Join("\n", Line("Patterns", u.Patterns), Line("Samples", u.Samples), Line("Instruments", u.Instruments), $"Orders behind the end: {u.Orders}."),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        };
    }

    private void OpenMenu(Point? at)
    {
        ContextMenu menu = new() { PlacementTarget = Grid, Placement = PlacementMode.RelativePoint };
        if (at is { } point)
        {
            menu.HorizontalOffset = point.X;
            menu.VerticalOffset = point.Y;
        }

        string scheme = TrackerEditorSettings.Shared.Scheme;
        string? Keys(string id) => TrackerKeys.Rows.FirstOrDefault(r => r.Id == id) is { } row ? TrackerKeys.KeysOf(row, scheme, TrackerEditorSettings.Shared.Keys).Split(' ')[0] : null;
        foreach (string id in new[] { "cut", "copy", "paste", "paste-mix", "paste-overflow", "paste-insert" })
        {
            TrackerKeyRow row = TrackerKeys.Rows.First(r => r.Id == id);
            menu.Items.Add(Item(row.Title, () => Do(id), keys: Keys(id)));
        }

        menu.Items.Add(Item("Copy for OpenMPT", () =>
        {
            if (Controller.Module is { } module) ToClipboard(TrackerClipboard.CopyForOpenMpt(Controller.Grid, module));
        }));
        menu.Items.Add(Item("Find and replace...", () => Do("find"), keys: Keys("find")));
        menu.Items.Add(Item("Help on this effect", EffectHelp, keys: Keys("effect-help")));
        menu.Items.Add(new Separator());
        foreach (string name in new[] { "Cell", "Selection", "Rows", "Pattern", "Channel", "Instrument", "Envelope", "Tuning", "Sample", "Sound", "Plugins", "Song" })
        {
            MenuItem sub = new() { Header = name };
            AddCommands(sub.Items, name, null);
            if (name == "Pattern") AddPatternItems(sub.Items);
            menu.Items.Add(sub);
        }

        if (Host.Koda is { } koda && Controller.Module is { } shown && Controller.Grid.Pattern < shown.Patterns.Length)
        {
            MenuItem ask = new() { Header = "Koda" };
            foreach (TrackerKodaPhrase phrase in TrackerKoda.Phrases)
            {
                KodaSubject about = TrackerKoda.Subject(phrase.Id, Host.Path, Host.Block, shown, Controller.Grid);
                ask.Items.Add(Item(phrase.Label, () => koda(about, phrase.Label, phrase.Changes), "Asks Koda about " + about.Place, !phrase.Changes || Controller.Editable));
            }

            menu.Items.Add(ask);
        }

        ThingMenu.Open(menu, "plain");
    }

    private void AddPatternItems(ItemCollection items)
    {
        if (Controller.Document is not { IsText: true } document) return;
        TrackerGridModel g = Controller.Grid;
        TrackerSelection s = g.Range();
        IReadOnlySet<int> touched = Ample.Language.TrackerFill.Touching(document.Text, g.Pattern, (s.Row1, s.Row2), (s.Channel1, s.Channel2));
        items.Add(new Separator());
        items.Add(Item("Bake the fill lines here", () => Controller.Bake(touched), "Writes out the notes that a formula makes, so they can be changed by hand", Controller.Editable
            && touched.Count > 0));
        items.Add(Item("Bake every fill line", () => Controller.Bake(null), null, Controller.Editable && Ample.Language.TrackerFill.Has(document.Text)));
        items.Add(Item("Take from another module...", () => _ = TakeFromAsync(), "Patterns and instruments of another file, with new numbers", Controller.Editable));
        items.Add(Item("Paste the notes of a clip...", () => _ = PasteNotesAsync(), "Notes as a midi-clip writes them, from the cursor on", Controller.Editable));
    }

    /// <summary>Puts the commands of one menu in a list.</summary>
    /// <param name="items">The list.</param>
    /// <param name="menu">The name of the menu.</param>
    /// <param name="start">Values that a question begins with.</param>
    /// <param name="order">The order it is about.</param>
    /// <param name="channel">The channel it is about.</param>
    internal void AddCommands(ItemCollection items, string menu, IReadOnlyDictionary<string, string>? start, int? order = null, int? channel = null)
    {
        foreach (TrackerCommandInfo info in TrackerCommandTable.Commands.Where(c => c.Menu == menu && !NoMenu.Contains(c.Op)))
        {
            items.Add(Item(info.Title, () => _ = AskAsync(info.Op, start ?? StartOf(info.Op), order, channel), info.Help, Controller.Editable || Host.MakeEditable is not null));
        }
    }

    // a settings window begins with what is there now
    /// <summary>What a command begins with: the values of what it is about, or the part of the wave that is selected.</summary>
    /// <param name="op">The command.</param>
    /// <returns>The values, or null for the defaults of its fields.</returns>
    internal IReadOnlyDictionary<string, string>? StartOf(string op)
    {
        if (Controller.Module is not { } module) return null;
        TrackerCommandContext c = Controller.Context;
        return op switch
        {
            "pattern-set" => TrackerPanelValues.Of(module, "pattern", c.Grid.Pattern),
            "sequence-set" => TrackerPanelValues.Of(module, "sequence", c.Grid.Sequence),
            "channel-set" => TrackerPanelValues.Of(module, "channel", c.Grid.Channel),
            "tuning-set" => TrackerPanelValues.Of(module, "tuning", c.Tuning),
            "plugin-set" => TrackerPanelValues.Of(module, "plugin", c.Slot),
            "pattern-resize" => new Dictionary<string, string>(StringComparer.Ordinal) { ["rows"] = TrackerCells.Number(c.Grid.Rows(module)) },
            "message-set" => new Dictionary<string, string>(StringComparer.Ordinal) { ["text"] = module.Message },
            "crop" or "cut-range" or "silence" or "fade" or "amplify-sample" or "normalize-sample" or "reverse-sample" or "invert" or "remove-dc" => PanelOf<TrackerSamplePanel>().RangeValues(),
            _ => null,
        };
    }

    private void Copy()
    {
        if (Controller.Module is { } module) ToClipboard(TrackerClipboard.Copy(Controller.Grid, module));
    }

    private void Paste(string mode)
    {
        if (Allowed() && ClipboardText() is { } text) Controller.Do((g, m) => TrackerClipboard.Paste(g, m, text, mode));
    }

    /// <summary>Gets or sets what takes a copied text instead of the clipboard of the person. For tests.</summary>
    internal Action<string>? ClipboardWritten { get; set; }

    /// <summary>Gets or sets what gives the text to paste instead of the clipboard of the person. For tests.</summary>
    internal Func<string?>? ClipboardGiven { get; set; }

    // another program can hold the clipboard for a moment
    private void ToClipboard(string text)
    {
        try
        {
            if (ClipboardWritten is { } test) test(text);
            else Clipboard.SetText(text);
            Say("Copied.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Say("Another program holds the clipboard. Copy again.");
        }
    }

    private string? ClipboardText()
    {
        if (ClipboardGiven is { } test) return test();
        try
        {
            if (Clipboard.ContainsText()) return Clipboard.GetText();
            Say("There is no text on the clipboard.");
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Say("Another program holds the clipboard. Paste again.");
        }

        return null;
    }

    private void GoToAsked()
    {
        if (Controller.Module is not { } module) return;
        string? text = PromptDialog.Ask(Window.GetWindow(this), "Go to", "A row (12), a pattern and a row (p3:12), or an order and a row (o5:0).",
            TrackerCells.Number(Controller.Grid.Row), t => Place(module, t) is null ? "Write 12, p3, p3:12 or o5:0, inside the song." : null);
        if (text is not null && Place(module, text) is { } go) Controller.Do((g, m) => new TrackerGridStep(go(g, m)));
        Grid.Focus();
    }

    /// <summary>What a person types in "Go to".</summary>
    /// <param name="module">The module.</param>
    /// <param name="text">The text.</param>
    /// <returns>The move, or null when it is no place in the song.</returns>
    internal static Func<TrackerGridModel, TrackerModule, TrackerGridModel>? Place(TrackerModule module, string? text)
    {
        string t = (text ?? string.Empty).Trim().ToLowerInvariant();
        char kind = t.Length > 0 && t[0] is 'p' or 'o' ? t[0] : ' ';
        string[] parts = (kind == ' ' ? t : t[1..]).Split(':');
        if (parts.Length > 2 || !int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int first)) return null;
        int row = 0;
        if (parts.Length == 2 && !int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out row)) return null;
        return kind switch
        {
            'p' when first < module.Patterns.Length => (g, m) => Shown(g, m, first).Click(m, new TrackerGridPlace(row, g.Channel, g.Column)),
            'o' when module.Sequences.Any(s => first < s.Orders.Length) => (g, m) => g.GoTo(m, first, row),
            ' ' when parts.Length == 1 => (g, m) => g.Click(m, new TrackerGridPlace(first, g.Channel, g.Column)),
            _ => null,
        };
    }

    private void EffectHelp()
    {
        if (Controller.Module is not { } module) return;
        TrackerCell cell = Controller.Grid.Cell(module);
        TrackerFormat format = module.Profile.Format;
        System.Text.StringBuilder all = new();
        if (cell.Effect != TrackerEffect.None) all.AppendLine("Under the cursor: " + TrackerCells.EffectLine(cell, format)).AppendLine();
        foreach (TrackerEffectInfo info in TrackerEffects.For(format)) all.Append(info.Letter).Append("  ").Append(info.Name).Append(". ").Append(info.Help).Append(
            info.Range.Length > 0 ? " " + info.Range : string.Empty).AppendLine(info.Memory.Length > 0 ? " " + info.Memory : string.Empty);
        new TextDialog("Effects of " + TrackerCells.FormatNames[(int)format], "The effects that this module knows. The status line says what the one under the cursor does.", all.ToString())
        {
            Owner = Window.GetWindow(this),
        }.ShowDialog();
    }

    // Ctrl+F6 goes round the areas, so nobody is caught in the pattern, where Tab goes to the next channel
    private void NextArea(int by)
    {
        FrameworkElement[] areas = [Grid, side, sequences, orders, octave!];
        int now = Array.FindIndex(areas, a => a.IsKeyboardFocusWithin);
        for (int i = 1; i <= areas.Length; i++)
        {
            FrameworkElement next = areas[(((now < 0 ? 0 : now) + (by * i)) + (areas.Length * 2)) % areas.Length];
            if (!next.IsVisible) continue;
            if (next.Focusable ? next.Focus() : next.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First))) return;
        }
    }

    // the envelope that is open follows the notes that sound
    private void PlayingRow(TrackerRowTime? row, long frames) => PanelOf<TrackerEnvelopePanel>().Playing(row, frames, sound?.Rate ?? 44100);

    // patterns and instruments of another file of the project, or of this computer
    private async Task TakeFromAsync()
    {
        if (!Allowed()) return;
        OpenFileDialog dialog = new()
        {
            Title = "Take from another module",
            InitialDirectory = Host.ProjectRoot,
            Filter = "Modules|*.ampletracker;" + string.Join(';', TrackerFormats.Extensions.Select(x => "*" + x)) + "|All files|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await TakeFromAsync(dialog.FileName);
    }

    /// <summary>Puts patterns and instruments of another module behind those of this one.</summary>
    /// <param name="file">The other module.</param>
    /// <returns>Whether something was added.</returns>
    internal async Task<bool> TakeFromAsync(string file)
    {
        TrackerLimits limits = TrackerLimits.Default;
        TrackerModule? other;
        try
        {
            other = await Task.Run(() =>
            {
                if (new FileInfo(file).Length > limits.MaxFileBytes) throw new IOException("The file is too large.");
                if (!file.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase)) return TrackerFormats.Read(File.ReadAllBytes(file), limits, CancellationToken.None).Module;
                TrackerSampleSource samples = Ample.Audio.Tracker.TrackerFiles.SampleSource(Path.GetDirectoryName(file)!, string.Empty);
                return TrackerText.Parse(File.ReadAllText(file), samples, limits, CancellationToken.None).Module;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            Say(ex.Message);
            return false;
        }

        if (other is null || Controller.Module is not { } module)
        {
            Say("This file is no module that can be read.");
            return false;
        }

        string all = $"0..{TrackerCells.Number(Math.Max(0, other.Patterns.Length - 1))}";
        TrackerCommandInfo ask = new("take", "Pattern", "Take from another module...",
            $"{Path.GetFileName(file)}: patterns 0 to {other.Patterns.Length - 1}. What they play comes along and gets new numbers.", [
            new("patterns", "Patterns (0+2..4, empty: none)", "text", Default: all),
            new("instruments", "Also these instruments (1+3)", "text"),
        ]);
        Dictionary<string, string> start = ask.Fields.ToDictionary(f => f.Name, f => f.Default, StringComparer.Ordinal);
        IReadOnlyDictionary<string, string>? given = Answered is { } test ? test(ask, start) : TrackerCommandDialog.Ask(Window.GetWindow(this), ask, start);
        if (given is null) return false;
        if (Numbers(given["patterns"], 0, other.Patterns.Length - 1) is not { } patterns
            || Numbers(given["instruments"], 1, other.ByInstruments ? other.Instruments.Length : other.Samples.Length) is not { } instruments)
        {
            Say("Write numbers of the other module, as 0+2..4.");
            return false;
        }

        string folder = Host.SampleFolder();
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        // the files are not there yet while they get their names, so a name that was given counts too
        string? Free(string wanted)
        {
            string? path = Host.FreePath(wanted);
            for (int i = 2; path is not null && !names.Add(path); i++) path = i > 99 ? null : Host.FreePath($"{wanted[..^4]}-{TrackerCells.Number(i)}.wav");
            return path;
        }

        TrackerTake take = await Task.Run(() => TrackerTake.Plan(module, other, patterns, instruments, folder, Free, Host.AsWritten));
        if (take.Commands.Count == 0) return false;
        if (!await Controller.RunAll(take.Commands, "Took patterns and instruments from " + Path.GetFileName(file), take.Files)) return false;
        if (take.Notes.Count > 0) Ask("What does not come along", string.Join("\n", take.Notes), ["OK"]);
        return true;
    }

    /// <summary>Reads a list of numbers.</summary>
    /// <param name="text">For example <c>0+2..4</c>; empty is none.</param>
    /// <param name="low">The lowest.</param>
    /// <param name="high">The highest.</param>
    /// <returns>The numbers, or null when it is no such list.</returns>
    internal static IReadOnlyList<int>? Numbers(string text, int low, int high)
    {
        SortedSet<int> all = [];
        foreach (string part in text.Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] ends = part.Split("..");
            if (ends.Length > 2 || !int.TryParse(ends[0], out int a) || !int.TryParse(ends[^1], out int b) || a < low || b > high || a > b) return null;
            for (int i = a; i <= b; i++) all.Add(i);
        }

        return [.. all];
    }

    // notes as AMPLE writes them, from the cursor to the end of the pattern: a fill line, so they can be changed as notes later, or baked
    private async Task PasteNotesAsync()
    {
        if (!Allowed() || Controller.Module is not { } module) return;
        TrackerGridModel g = Controller.Grid;
        TrackerCommandInfo ask = new("fill", "Pattern", "Notes from a clip or a formula...",
            "Notes as a midi-clip writes them, or a formula, from the cursor to the end of the pattern. \"Bake\" writes them out as cells.", [
            new("notes", "Notes", "lines", Default: "\"c4:1/4 e4:1/4 g4:1/4 c5:1/4\""),
            new("instrument", "Instrument", "int", 1, 255, TrackerCells.Number(Math.Max(1, g.Instrument))),
        ]);
        Dictionary<string, string> start = ask.Fields.ToDictionary(f => f.Name, f => f.Default, StringComparer.Ordinal);
        IReadOnlyDictionary<string, string>? given = Answered is { } test ? test(ask, start) : TrackerCommandDialog.Ask(Window.GetWindow(this), ask, start);
        if (given is null || string.IsNullOrWhiteSpace(given["notes"])) return;
        string place = $"pattern {TrackerCells.Number(g.Pattern)} channel {TrackerCells.Number(g.Channel)}";
        string rows = $"rows {TrackerCells.Number(g.Row)}..{TrackerCells.Number(g.Rows(module) - 1)}";
        Controller.AddFill($"fill {place} {rows} instrument {given["instrument"]} = {given["notes"]}");
        await Controller.Idle;
    }
}
