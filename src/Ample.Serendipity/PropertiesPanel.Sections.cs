using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The sections of a block in the Properties panel (plan instrument-depth D1): a category per section, a row per option (<see cref="SectionRows"/>).</summary>
public sealed partial class PropertiesPanel
{
    /// <summary>Shows the editor button of the header for a block that has an editor window (drum voice, synth, sampler), else hides it.</summary>
    private void ShowEditorButton(SongDocument? song, string name, string? templateId)
    {
        (string Name, string Text, Action<SongDocument, string>? Open) kind = templateId switch
        {
            "drum-voice" => ("Drum voice editor", "Drum voice…", (d, n) => d.OpenDrumVoiceEditor(n)),
            "synth" => ("Synth editor", "Editor…", (d, n) => d.OpenSynthEditor(n)),
            "sampler" => ("Sampler editor", "Editor…", (d, n) => d.OpenSamplerEditor(n)),
            "opl" => ("OPL sound", "OPL…", (d, n) => d.OpenOplEditor(n)),
            "tracker" => ("Tracker", "Tracker…", (d, n) => d.OpenTracker(n)),
            _ => (string.Empty, string.Empty, null),
        };
        // every synth block gets the button: the parsed model may not be ready yet, and the editor says when the block has no sections (a 1.x synth)
        if (song is null || kind.Open is null)
        {
            editorButton.Visibility = Visibility.Collapsed;
            return;
        }

        editorButton.Content = kind.Text;
        editorButton.ToolTip = kind.Name;
        System.Windows.Automation.AutomationProperties.SetName(editorButton, kind.Name);
        editorButton.Tag = (song, name, kind.Open);
        editorButton.Visibility = Visibility.Visible;
    }

    // the search text of the last render: while it is not empty, the section cards show only the options that match, open
    private string sectionSearch = string.Empty;

    /// <summary>Gets or sets the text of the search box (for the tests).</summary>
    internal string SearchText
    {
        get => search.Text;
        set => search.Text = value;
    }

    // whether a search finds an option in the sections of the shown block
    private bool SectionsMatch(string filter) =>
        template is not null && block is not null && (SectionsOverride ?? owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block)) is { Sections.Count: > 0 } node
        && SectionRows.Matching(SectionRows.Of(node, template), filter).Count > 0;

    /// <summary>Adds the rows of the sections of the shown block under its own rows; gives the next row.</summary>
    private int AddSectionRows(Grid table, int row)
    {
        if (template is null || block is null || (SectionsOverride ?? owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block)) is not { Sections.Count: > 0 } node) return row;
        IReadOnlyList<SectionGroup> groups = SectionRows.Matching(SectionRows.Of(node, template), sectionSearch);
        for (int i = 0; i < groups.Count; i++)
        {
            // the sections inside a section (zone > loop) follow it in the list: they are parts of its card, not cards of their own
            int end = i + 1;
            while (end < groups.Count && groups[end].Depth > groups[i].Depth) end++;
            row = AddSectionCard(table, row, groups[i], [.. groups.Skip(i + 1).Take(end - i - 1)]);
            i = end - 1;
        }

        return row;
    }

    /// <summary>The flat options of a block with sections as one card of knobs and lit buttons.</summary>
    private int AddMainCard(Grid table, int row, IReadOnlyList<TemplateParameterSpec> parameters)
    {
        // an option the sections replace (the file of a sampler that has zones) is not shown while it is unset
        bool zones = (SectionsOverride ?? owner?.Parsed?.Blocks.FirstOrDefault(b => b.Name == block))?.Sections.Any(s => s.Kind == "zone") ?? false;
        List<SectionRow> rows = [.. parameters.Where(p => !(zones && p.Name == "file" && !written.ContainsKey(p.Name))).OrderBy(p => Category(p) == "Choices" ? 1 : 0).Select(p => new SectionRow(
            p.Name, p.Name, written.TryGetValue(p.Name, out string? v) ? v : string.Empty, written.ContainsKey(p.Name),
            p.Options is { Count: > 0 } ? p.Options : null, p.Documentation ?? string.Empty, p.Unit, p.Min, p.Max, p.Default)
        {
            Kind = p.Kind,
            Step = p.Step is > 0 ? p.Step : null,
            Whole = WholeParameters.Is(blockType, p.Name),
            Units = p.Units,
        })];
        SectionGroup group = new("main", 0, rows);
        return AddSectionCard(table, row, group, []);
    }

    /// <summary>Gets or sets the block whose sections are shown instead of the one of the open song (the shot tests have no song document).</summary>
    internal Ample.Language.BlockNode? SectionsOverride { get; set; }

    private readonly HashSet<string> partOpen = [];
    private readonly Dictionary<string, HashSet<string>> cardAdded = [];
    private readonly HashSet<string> cardRaw = [];

    /// <summary>One raised card per section: knobs, lit buttons and a picker for the options (the same cells as the Synth editor). Sections inside it are parts of the card.</summary>
    private int AddSectionCard(Grid table, int row, SectionGroup group, IReadOnlyList<SectionGroup> inner)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Color theme = Skin.ThemeAccent(this);
        Color accent = Skin.Accent(KindOf(group), theme);
        string blockName = block ?? string.Empty;
        SongDocument? song = owner;
        PanelStamp made = stamp;
        OptionTwins twins = new(AddTwin, RowTurned);
        // one commit per row, made with the row: Enter followed by the loss of the focus is one edit and one step of Undo
        Dictionary<string, SectionCommit> commits = [];
        void Send(string path, string text)
        {
            if (!commits.TryGetValue(path, out SectionCommit? commit))
            {
                commits[path] = commit = new(song, () => made.Revision, blockName, path, string.Empty,
                    edit => Write(edit.Owner, made, () => ParameterChanged?.Invoke(edit with { Revision = edit.Owner.Revision })));   // a second turn is written too
            }

            commit.Commit(text);
        }

        void Act(string id, string path)
        {
            if (id is "remove" or "reset") song?.RemoveParameter(blockName, path);
            else if (id == "raw")
            {
                string target = group.Path;
                foreach (string p in new[] { group.Path }.Concat(inner.Select(g => g.Path)))
                {
                    if (path.StartsWith(p + ".", StringComparison.Ordinal) && p.Length >= target.Length) target = p;
                }

                if (!cardRaw.Add(target)) cardRaw.Remove(target);
                Render();
            }
        }

        // the "enabled" switch of a section, shown as a power key in the card's header
        static SectionRow? PowerRow(SectionGroup g) => g.Rows.FirstOrDefault(r => r.Name == "enabled" && OptionCardLogic.KindOf(r) == OptionControlKind.Toggle);

        // the options of one section as cells; the picker and the add buttons of a part sit in its own body
        StackPanel Body(SectionGroup g, bool header)
        {
            if (!cardAdded.TryGetValue(g.Path, out HashSet<string>? extra)) cardAdded[g.Path] = extra = [];
            bool raw = cardRaw.Contains(g.Path);
            bool searching = sectionSearch.Length > 0;   // a search shows every option that matches, also one the song does not write
            IReadOnlyList<SectionRow> shown = KindOf(g) == "main" || searching ? g.Rows : OptionCardLogic.Shown(KindOf(g), g.Rows, extra, raw);
            if (header && !raw && PowerRow(g) is { } power) shown = [.. shown.Where(r => r != power)];   // on the power key in the header
            WrapPanel knobs = new(), others = new();
            foreach (SectionRow r in shown)
            {
                if (raw)
                {
                    others.Children.Add(OptionCard.RawCell(r, Send, twins));
                    continue;
                }

                // an option with no effect with the other options as they are is greyed and kept in its place
                FrameworkElement cell = OptionCard.Cell(
                    r, Send, Act, false, accent, OptionCard.Hear(blockName, FuseChainHost.Preview), SongLearn.For(song, blockName), song, blockName, twins);
                if (!r.Enabled)
                {
                    cell.IsEnabled = false;
                    cell.Opacity = 0.45;
                }

                (OptionCardLogic.KindOf(r) == OptionControlKind.Slider ? knobs : others).Children.Add(cell);
            }

            StackPanel body = new();
            if (!header)
            {
                StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
                bar.Children.Add(OptionCard.Picker([.. g.Rows.Where(r => shown.All(x => x.Name != r.Name))], name => { extra.Add(name); Render(); }));
                body.Children.Add(bar);
            }

            body.Children.Add(others);
            body.Children.Add(knobs);
            IEnumerable<SectionGroup> parts = inner.Where(p => p.Depth == g.Depth + 1 && p.Path.StartsWith(g.Path + ".", StringComparison.Ordinal));
            foreach (SectionGroup part in parts) body.Children.Add(Part(part));
            foreach (string nested in g.Addable ?? [])
            {
                string add = nested;
                Button nestedButton = new() { Content = "+ " + add, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 4, 6, 0), HorizontalAlignment = HorizontalAlignment.Left };
                System.Windows.Automation.AutomationProperties.SetName(nestedButton, "Add " + add + " to " + g.Path);
                nestedButton.Click += (_, _) => song?.AddNestedSection(blockName, g.Path, add);
                body.Children.Add(nestedButton);
            }

            return body;
        }

        // a section inside a section: a header row with a short summary of what is written, open on a click, at the full width of the card
        FrameworkElement Part(SectionGroup part)
        {
            string summary = string.Join(" ", part.Rows.Where(r => r.Written).Select(r => r.Value));
            TextBlock title = new() { Text = Capitalized(KindOf(part)), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock sum = new() { Text = summary, TextTrimming = TextTrimming.CharacterEllipsis, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
            DockPanel head = new() { LastChildFill = true };
            head.Children.Add(title);
            head.Children.Add(sum);
            Expander ex = new() { Header = head, Content = Body(part, false), IsExpanded = sectionSearch.Length > 0 || partOpen.Contains(part.Path), Margin = new Thickness(0, 6, 0, 0) };
            ex.Expanded += (_, _) => partOpen.Add(part.Path);
            ex.Collapsed += (_, _) => partOpen.Remove(part.Path);
            System.Windows.Automation.AutomationProperties.SetName(ex, "Section " + part.Path);
            return ex;
        }

        StackPanel actions = new();
        StackPanel body = Body(group, true);
        UIElement content = body;
        string key = "section:" + group.Path;
        if (group.Absent && absentSeen.Add(key)) collapsed.Add(key);   // a band the song leaves flat starts closed
        else if (!group.Absent && absentSeen.Remove(key)) collapsed.Remove(key);   // and opens when an edit wrote its section
        if (group.Absent)
        {
            TextBlock flat = new() { Text = "Not written", Opacity = 0.7 };
            Expander closed = new() { Header = flat, Content = body, IsExpanded = sectionSearch.Length > 0 || !collapsed.Contains(key) };
            closed.Expanded += (_, _) => collapsed.Remove(key);
            closed.Collapsed += (_, _) => collapsed.Add(key);
            System.Windows.Automation.AutomationProperties.SetName(closed, "Section " + group.Path + " (not written)");
            content = closed;
        }

        bool raw = cardRaw.Contains(group.Path);
        IReadOnlyList<SectionRow> shown = KindOf(group) == "main" || sectionSearch.Length > 0
            ? group.Rows : OptionCardLogic.Shown(KindOf(group), group.Rows, cardAdded[group.Path], raw);
        HashSet<string> extra = cardAdded[group.Path];
        actions.Children.Add(OptionCard.Picker([.. group.Rows.Where(r => shown.All(x => x.Name != r.Name))], name => { extra.Add(name); Render(); }));

        if (!raw && PowerRow(group) is { } powerRow) actions.Children.Add(OptionCard.PowerKey(powerRow, Send, SongLearn.For(song, blockName)));
        Border card = Skin.Card(KindOf(group), group.Path, actions, content, accent);
        System.Windows.Automation.AutomationProperties.SetName(card, "Section " + group.Path);
        card.Margin = new Thickness(4, 4, 4, 6);
        Grid.SetRow(card, row);
        Grid.SetColumnSpan(card, 2);
        table.Children.Add(card);
        return row + 1;
    }

    private static string KindOf(SectionGroup g)
    {
        string last = g.Path[(g.Path.LastIndexOf('.') + 1)..];
        return last.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
    }

    private static string Capitalized(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
