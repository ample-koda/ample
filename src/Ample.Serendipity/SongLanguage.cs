using System.Text;
using Ample.Language;
using LangDiagnostic = Ample.Language.Diagnostic;

namespace Ample.Serendipity;

/// <summary>A place to jump to: a line and columns (1-based, UTF-16 as the editor counts), and the project file it is in when it is not this one.</summary>
/// <param name="Line">The line.</param>
/// <param name="Col">The first column.</param>
/// <param name="EndCol">The column after the end.</param>
/// <param name="File">The project-relative file (an imported component), or null for this text.</param>
public sealed record CodeTarget(int Line, int Col, int EndCol, string? File = null);

/// <summary>A proposal of the completion list.</summary>
/// <param name="Label">What the list shows (and what is typed to find it).</param>
/// <param name="Kind">block-type, parameter, block, output, input, lane, keyword, class.</param>
/// <param name="Detail">One line about it.</param>
/// <param name="Insert">What a choice puts in the text.</param>
public sealed record CodeCompletion(string Label, string Kind, string Detail, string Insert);

/// <summary>A change the editor can make: a quick fix, "fix all", a refactor.</summary>
/// <param name="Title">The menu text.</param>
/// <param name="NewText">The whole text after the change.</param>
/// <param name="Preferred">Whether it is the safe first choice.</param>
public sealed record CodeAction(string Title, string NewText, bool Preferred)
{
    /// <summary>Gets the id of a line action (<c>notes.expand</c>, <see cref="LineAction.Id"/>), or null for a fix or a refactor.</summary>
    public string? Id { get; init; }

    /// <summary>Gets how many items a line action writes one to a line (the editor asks first above its limit).</summary>
    public int Items { get; init; }

    /// <summary>Gets the question the editor asks above its limit (<c>Expand 480 notes into 480 lines?</c>), or null.</summary>
    public string? Question { get; init; }

    /// <summary>Gets whether it is an autofix: a safe fix of a problem (not a suggestion that changes what the song means, not "fix all" or a refactor).
    /// The menus list more than one autofix under "Auto fixes available (N)".</summary>
    public bool AutoFix { get; init; }

    /// <summary>
    /// Gets the check a migration needs before it is made (the parse of the migrated song, left out while typing): it gives the fix to apply to the text as it is
    /// then, or why there is none. Null: <see cref="NewText"/> is the change.
    /// </summary>
    public Func<(Fix? Fix, string? Reason)>? Check { get; init; }
}

/// <summary>
/// The language help of the source editor (IntelliSense, hover, go to definition, find references, rename, quick fixes, format), answered in-process by the same
/// <see cref="Queries"/> and <see cref="Edits"/> the language server of the browser uses, so the native Studio and the web give the same answers.
/// Every call takes the text it is about; the parse is the caller's (the last checked model when the text did not change).
/// </summary>
/// <param name="spec">The spec of the project.</param>
/// <param name="parse">Parses a text the way the song is parsed (with the components it can see).</param>
/// <param name="projectFiles">The files of the project (relative, '/'), for file and sample-set values; null when not known.</param>
/// <param name="special">Proposals that come before the language's own at a place (the attributes of a component file), or null.</param>
public sealed partial class SongLanguage(
    SpecData spec, Func<string, AmpleDocument> parse, Func<ParseOptions> noteOptions, Func<IReadOnlyList<string>>? projectFiles = null,
    Func<string, int, int, (IReadOnlyList<CodeCompletion> Items, int WordStart)?>? special = null)
{
    private readonly object gate = new();   // the editor asks from the thread pool while the check of the song tells a model from the UI thread
    private string? lastText;
    private AmpleDocument? lastModel;

    /// <summary>Gives the parsed model of a text (the last one is kept, so several questions about one text parse it once).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The model.</returns>
    public AmpleDocument Model(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (gate)
        {
            if (lastModel is not null && string.Equals(lastText, text, StringComparison.Ordinal)) return lastModel;
        }

        AmpleDocument model = parse(text);   // outside the lock: a parse can take a while
        lock (gate) (lastText, lastModel) = (text, model);
        return model;
    }

    /// <summary>Parses a text that is not the editor's (a text with a suggestion in it) without keeping it, so the kept model stays the editor's.</summary>
    /// <param name="text">The text.</param>
    /// <returns>Its model.</returns>
    internal AmpleDocument ModelOfOther(string text) => parse(text);

    /// <summary>Tells the service a model that is already known for a text (the last check), so it is not parsed again.</summary>
    /// <param name="text">The text.</param>
    /// <param name="model">Its model.</param>
    public void Know(string text, AmpleDocument model)
    {
        lock (gate) (lastText, lastModel) = (text, model);
    }

    /// <summary>Lists what can be typed at a place, with the column where the word being typed starts (the list replaces it).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column of the caret.</param>
    /// <returns>The proposals and the start column of the word.</returns>
    public (IReadOnlyList<CodeCompletion> Items, int WordStart) Complete(string text, int line, int col)
    {
        if (special?.Invoke(text, line, col) is { } first) return first;
        if (TrackerFile is not null) return TrackerCompletions(TrackerLanguage.InFileAt(text, line, col), col);
        AmpleDocument doc = Model(text);
        if (TrackerLanguage.CompletionAt(doc, line, col) is { } inTracker) return TrackerCompletions(inTracker, col);
        string raw = LineOf(text, line);
        int start = Math.Clamp(col - 1, 0, raw.Length);
        // I12: inside a call of the note language the values of the argument's type come first (the scales of walk(C, …), durations, note names)
        if (NoteTypedCompletion.At(raw[..start]) is { Items.Count: > 0 } typed)
        {
            return ([.. typed.Items.Select(i => new CodeCompletion(i.Label, "value", i.Detail, i.Label))], start - typed.Word.Length + 1);
        }

        while (start > 0 && IsWordChar(raw[start - 1])) start--;
        BlockNode? around = doc.Blocks.LastOrDefault(b => b.Line <= line - 1 && (b.CloseLine < 0 || b.CloseLine >= line - 1));
        IReadOnlyList<CompletionItem> items = Queries.CompletionAt(doc, StudioPlugins.SpecFor(spec, around, AmpleVersions.Of(doc)), line, col, SettingHints?.Invoke(), projectFiles?.Invoke());
        List<CodeCompletion> result = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (CompletionItem item in items)
        {
            if (!seen.Add(item.Kind + "\u0001" + item.Label)) continue;
            result.Add(new CodeCompletion(item.Label, item.Kind, item.Detail, InsertOf(item, raw[..start])));
        }

        return (result, start + 1);
    }

    /// <summary>Gives the help for the word at a place (a block type, a parameter, a block, a helper, a word of the language), as plain text; null when there is none.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The help.</returns>
    public string? Hover(string text, int line, int col) => HoverMarkdown(text, line, col) is { } markdown ? Plain(markdown) : null;

    /// <summary>Gives the help for the word at a place as the markdown of the language library (the tooltip draws it with its code, lists and kind badge, A10).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The markdown, or null.</returns>
    public string? HoverMarkdown(string text, int line, int col) =>
        TrackerFile is not null ? TrackerLanguage.HoverInFile(text, line, col) : Queries.HoverAt(Model(text), spec, line, col, SettingHints?.Invoke());

    /// <summary>Gets or sets what the installed plugins accept in a <c>settings</c> line (completion and tooltip); null: none known.</summary>
    public Func<IReadOnlyList<SettingHint>>? SettingHints { get; init; }

    /// <summary>Gets the check of a migration fix that a parse made without it (<see cref="Fix.Unchecked"/>), or null when every fix is checked already.</summary>
    public Func<string, (Fix? Fix, string? Reason)>? MigrationFix { get; init; }

    /// <summary>Gives the help for the word at a place as a tooltip: a block type or block gets a title, a badge and rows for its ports and parameters.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The tooltip, or null.</returns>
    public DocTipContent? HoverTip(string text, int line, int col)
    {
        if (TrackerFile is not null) return TrackerLanguage.HoverInFile(text, line, col) is { } help ? DocTip.Read(help) : null;
        AmpleDocument doc = Model(text);
        if (Queries.HoverAt(doc, spec, line, col, SettingHints?.Invoke()) is not { } markdown) return null;
        return DocTip.ForBlockType(markdown, (doc.Spec ?? spec).Templates) ?? DocTip.Read(markdown);
    }

    /// <summary>Gives the details of the value at a place (title, rows and what Play plays), or null (<see cref="Queries.ValueDetailAt"/>).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The details, or null.</returns>
    public ValueDetail? ValueDetail(string text, int line, int col) => TrackerFile is not null ? null : Queries.ValueDetailAt(Model(text), spec, line, col);

    /// <summary>Gives the call being typed and the parameter the caret is in (for the parameter help of a helper call).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The signature and the active parameter, or null.</returns>
    public (string Label, IReadOnlyList<string> Parameters, int Active, string Documentation)? Signature(string text, int line, int col)
    {
        string[] lines = LineDiff.Lines(text);
        if (TrackerFile is not null || line < 1 || line > lines.Length) return null;
        string current = lines[line - 1];
        string before = string.Join('\n', lines.Take(line - 1)) + (line > 1 ? "\n" : string.Empty) + current[..Math.Clamp(col - 1, 0, current.Length)];
        return Queries.SignatureAt(Model(text), before);
    }

    /// <summary>Finds where the name at a place is defined: a block, a helper, a component (in this song or in the file it is imported from).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The place, or null.</returns>
    public CodeTarget? Definition(string text, int line, int col)
    {
        if (TrackerDefinition(text, line, col) is { } inModule) return inModule;
        if (TrackerFile is not null) return null;
        AmpleDocument doc = Model(text);
        if (Queries.FindDefinition(doc, line, col) is { } at) return new CodeTarget(at.Line, at.Col, at.EndCol);
        if (Queries.HelperAt(doc, line, col) is { } helper)
        {
            Location declared = Queries.HelperDeclaration(doc, helper);
            return new CodeTarget(declared.Line, declared.Col, declared.EndCol);
        }

        if (Queries.ComponentTypeAt(doc, line, col) is { } component)
        {
            string? file = doc.ImportedComponents.Contains(component) ? component.Origin : null;
            return new CodeTarget(component.HeaderLine + 1, 1, 1 + component.DeclaredName.Length, file);
        }

        return null;
    }

    /// <summary>Lists every use of the name at a place in this text, the declaration first (blocks and helpers).</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The places, in the order of the text with the declaration first; empty when the place is not a name.</returns>
    public IReadOnlyList<CodeTarget> References(string text, int line, int col)
    {
        if (TrackerFile is not null) return [];
        AmpleDocument doc = Model(text);
        if (Queries.HelperAt(doc, line, col) is { } helper)
        {
            Location declared = Queries.HelperDeclaration(doc, helper);
            return [.. new[] { declared }.Concat(Queries.HelperOccurrences(doc, helper).Where(l => l != declared)).Select(l => new CodeTarget(l.Line, l.Col, l.EndCol))];
        }

        return [.. Queries.FindReferences(doc, line, col).Select(l => new CodeTarget(l.Line, l.Col, l.EndCol))];
    }

    /// <summary>
    /// The names a Ctrl+click can follow, as the web underlines them while Ctrl is held: every use of a block name (its header and the links and references to it) and every use of a
    /// helper. Kind is "block" (a click shows the block on the board) or "helper" (a click goes to its declaration).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The places, in the order of the text.</returns>
    public IReadOnlyList<(CodeTarget At, string Kind, string Name)> ClickableNames(string text)
    {
        if (TrackerFile is not null) return [];
        AmpleDocument doc = Model(text);
        List<(CodeTarget, string, string)> found = [];
        HashSet<(int, int)> seen = [];
        foreach (DocumentSymbol symbol in Queries.DocumentSymbols(doc))
        {
            foreach (Location l in Queries.FindReferences(doc, symbol.Header.Line, symbol.Header.Col))
            {
                if (seen.Add((l.Line, l.Col))) found.Add((new CodeTarget(l.Line, l.Col, l.EndCol), "block", symbol.Name));
            }
        }

        foreach (HelperInfo helper in doc.Helpers)
        {
            foreach (Location l in Queries.HelperOccurrences(doc, helper))
            {
                if (seen.Add((l.Line, l.Col))) found.Add((new CodeTarget(l.Line, l.Col, l.EndCol), "helper", helper.Name));
            }
        }

        return [.. found.OrderBy(f => f.Item1.Line).ThenBy(f => f.Item1.Col)];
    }

    /// <summary>Finds the name that a rename at a place would change, and where it is on that line.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <returns>The name, or null when the place cannot be renamed.</returns>
    public (string Name, CodeTarget At)? RenameTarget(string text, int line, int col)
    {
        if (TrackerName(text, line, col) is { } inModule) return inModule;
        if (TrackerFile is not null) return null;
        AmpleDocument doc = Model(text);
        if (Queries.HelperAt(doc, line, col) is { } helper)
        {
            Location word = Queries.HelperOccurrences(doc, helper).FirstOrDefault(l => l.Line == line && col >= l.Col && col <= l.EndCol) ?? Queries.HelperDeclaration(doc, helper);
            return (helper.Name, new CodeTarget(word.Line, word.Col, word.EndCol));
        }

        IReadOnlyList<Location> refs = Queries.FindReferences(doc, line, col);
        Location? here = refs.FirstOrDefault(r => r.Line == line && col >= r.Col && col <= r.EndCol);
        if (here is null || Queries.FindDefinition(doc, line, col) is not { } def) return null;
        DocumentSymbol? symbol = Queries.DocumentSymbols(doc).FirstOrDefault(s => s.Header == def);
        return symbol is null ? null : (symbol.Name, new CodeTarget(here.Line, here.Col, here.EndCol));
    }

    /// <summary>Renames the block or helper at a place everywhere in this text.</summary>
    /// <param name="text">The text.</param>
    /// <param name="line">The line.</param>
    /// <param name="col">The column.</param>
    /// <param name="newName">The new name.</param>
    /// <returns>The new text, or the reason it cannot be done.</returns>
    public (string? NewText, string? Error) Rename(string text, int line, int col, string newName)
    {
        if (TrackerName(text, line, col) is not null) return RenameTracker(text, line, col, newName ?? string.Empty);
        if (TrackerFile is not null) return (null, "There is no name here.");
        AmpleDocument doc = Model(text);
        if (RenameTarget(text, line, col) is not { } target) return (null, "There is no block or helper name here.");
        string name = newName ?? string.Empty;
        EditResult result = Queries.HelperAt(doc, line, col) is { } helper ? Edits.RenameHelper(doc, helper.Name, name) : Edits.RenameBlock(doc, target.Name, name, doc.Spec ?? spec);
        return result.Ok ? (Edits.Apply(text, result.Edits), null) : (null, result.Error ?? "The name cannot be used.");
    }

    /// <summary>Lists the quick fixes for the problems on some lines, "fix all" for the safe ones of the whole text, and the refactors of the block there.</summary>
    /// <param name="text">The text.</param>
    /// <param name="firstLine">The first line.</param>
    /// <param name="lastLine">The last line.</param>
    /// <returns>The actions, quick fixes first.</returns>
    /// <param name="caretCol">The column of the caret on the first line (0: not known), for "Bake this call".</param>
    public IReadOnlyList<CodeAction> Actions(string text, int firstLine, int lastLine, int caretCol = 0)
    {
        if (TrackerFile is not null) return [];
        AmpleDocument doc = Model(text);
        string[] lines = LineDiff.Lines(text);
        List<CodeAction> actions = [];
        List<LangDiagnostic> fixable = [.. doc.Diagnostics.Where(d => d.Fix is not null)];
        // a migration that was made without its check is checked when it is chosen
        Func<(Fix? Fix, string? Reason)>? CheckOf(Fix fix) => fix.Unchecked && MigrationFix is { } migrate ? () => migrate(text) : null;
        foreach (LangDiagnostic d in fixable.Where(d => d.Line >= firstLine && d.Line <= lastLine))
        {
            if (Apply(text, lines, [d.Fix!]) is { } fixedText)
            {
                actions.Add(new CodeAction(d.Fix!.Label, fixedText, !d.Fix.Risky) { AutoFix = !d.Fix.Risky, Check = CheckOf(d.Fix) });
            }

            // the other fixes of the same problem, each with its own edit (the language server lists them the same way)
            foreach (Fix other in d.Alternatives ?? [])
            {
                if (Apply(text, lines, [other]) is { } otherText) actions.Add(new CodeAction(other.Label, otherText, false) { AutoFix = !other.Risky, Check = CheckOf(other) });
            }
        }

        // "Fix all" leaves an unchecked migration out: it is chosen on its own, where it is checked
        List<Fix> safe = [.. fixable.Where(d => !d.Fix!.Risky && !d.Fix.Unchecked).Select(d => d.Fix!).OrderBy(f => f.Line).ThenBy(f => f.Col)];
        List<Fix> chosen = [];
        foreach (Fix f in safe.Where(f => !chosen.Any(c => c.Line == f.Line && f.Col < c.EndCol && c.Col < f.EndCol))) chosen.Add(f);
        if (chosen.Count > 1 && Apply(text, lines, chosen) is { } all) actions.Add(new CodeAction($"Fix all ({chosen.Count})", all, false));
        if (caretCol > 0)
        {
            // a call of a dynamic helper (a clock, a random choice) under the caret is written down as its value now, as the language server offers it
            EditResult callBake = Edits.BakeCallSite(doc, firstLine, caretCol, doc.ParsedAt);
            if (callBake.Ok && callBake.Edits.Count > 0) actions.Add(new CodeAction("Bake this call (" + callBake.Edits[0].NewText + ")", Edits.Apply(text, callBake.Edits), false));
        }

        // the line actions of the first line (expand or collapse notes, split a line): the same list as the language server (LineActions)
        foreach (LineAction a in LineActions.At(text, firstLine - 1))
        {
            actions.Add(new CodeAction(a.Title, LineActions.Apply(text, a), false) { Id = a.Id, Items = a.Items, Question = a.Question });
        }

        BlockNode? block = doc.Blocks.FirstOrDefault(b => b.Line + 1 >= firstLine && b.Line + 1 <= lastLine && !b.Skipped);
        if (block is not null)
        {
            if (SynthSectionEdits.Action(text, new SongEditContext(spec, t => string.Equals(t, text, StringComparison.Ordinal) ? doc : parse(t), noteOptions), doc, block) is { } sections)
            {
                actions.Add(new CodeAction(sections.Title, LineActions.Apply(text, sections), false) { Id = sections.Id, Items = sections.Items, Question = sections.Question });
            }

            bool dynamic = spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) && template.Dynamic;
            foreach ((string flag, string title, bool dynamicOnly) in new[]
            {
                ("bake", $"Bake \"{block.Name}\" (freeze the result into the project)", true),
                ("lock", $"Lock \"{block.Name}\" (freeze its parameters)", false),
            })
            {
                EditResult r = Edits.AddFlag(doc, block.Name, flag);
                if (r.Ok && r.Edits.Count > 0 && (!dynamicOnly || dynamic)) actions.Add(new CodeAction(title, Edits.Apply(text, r.Edits), false));
            }
        }

        return actions;
    }

    /// <summary>Applies the fix of one problem (its columns count code points).</summary>
    /// <param name="text">The text.</param>
    /// <param name="fix">The fix.</param>
    /// <returns>The new text, or null when the fix does not fit the text.</returns>
    public static string? ApplyFix(string text, Fix fix)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(fix);
        return Apply(text, LineDiff.Lines(text), [fix]);
    }

    /// <summary>Formats the whole text the way <c>ample format</c> does.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The formatted text (the same text when nothing changes).</returns>
    public string Format(string text) => TrackerFile is not null ? Formatter.FormatTracker(text) : Formatter.Format(text, spec);

    /// <summary>Lists the blocks of the text as an outline (name, type, line).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The blocks in the order of the text.</returns>
    public IReadOnlyList<(string Name, string Type, int Line)> Outline(string text) =>
        TrackerFile is not null
            ? [.. TrackerLanguage.Outline(text).Select(s => (s.Name, s.Kind, s.At.Line))]
            : [.. Queries.DocumentSymbols(Model(text)).Select(s => (s.Name, s.Type, s.Header.Line))];

    /// <summary>Turns the markdown of a help text into plain text for a tooltip (no stars, no backticks, code fences dropped).</summary>
    /// <param name="markdown">The markdown.</param>
    /// <returns>The text.</returns>
    public static string Plain(string markdown)
    {
        StringBuilder sb = new();
        foreach (string line in LineDiff.Lines(markdown ?? string.Empty))
        {
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal)) continue;
            sb.AppendLine(line.Replace("**", string.Empty, StringComparison.Ordinal).Replace("`", string.Empty, StringComparison.Ordinal));
        }

        return sb.ToString().Trim();
    }

    // a block type is put in as a whole block with its required parameters; anything else as the label (or its own insert text)
    private string InsertOf(CompletionItem item, string lineBefore)
    {
        if (item.Kind != "block-type" || !spec.Templates.TryGetValue(item.Label, out TemplateSpec? template) || lineBefore.Trim().Length > 0) return item.Insert ?? item.Label;
        string indent = lineBefore;
        StringBuilder sb = new();
        sb.Append(item.Label).Append(' ').Append(item.Label).Append(" {\n");
        foreach (KeyValuePair<string, string> parameter in template.NewLines)
        {
            sb.Append(indent).Append("  ").Append(parameter.Key).Append(' ').Append(parameter.Value).Append('\n');
        }

        sb.Append(indent).Append('}');
        return sb.ToString();
    }

    // a fix counts columns in code points; the editor and TextEdit count UTF-16 units
    private static string? Apply(string text, string[] lines, IReadOnlyList<Fix> fixes)
    {
        List<TextEdit> edits = [];
        foreach (Fix f in fixes)
        {
            if (f.Line < 1 || f.Line > lines.Length) return null;
            int endLine = f.EndLine > f.Line ? f.EndLine : f.Line;
            if (endLine > lines.Length) return null;
            edits.Add(new TextEdit(f.Line, Utf16(lines[f.Line - 1], f.Col - 1) + 1, endLine, Utf16(lines[endLine - 1], f.EndCol - 1) + 1, f.Text));
        }

        return Edits.Apply(text, edits);
    }

    private static int Utf16(string line, int codePoints)
    {
        int units = 0, cps = 0;
        while (cps < codePoints && units < line.Length)
        {
            units += char.IsHighSurrogate(line[units]) && units + 1 < line.Length ? 2 : 1;
            cps++;
        }

        return units;
    }

    private static string LineOf(string text, int line)
    {
        string[] lines = LineDiff.Lines(text);
        return line >= 1 && line <= lines.Length ? lines[line - 1] : string.Empty;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '.';
}

/// <summary>One entry of the quick actions of the source editor (Alt+Enter, Ctrl+., the top of the right-click menu).</summary>
/// <param name="Title">The menu text.</param>
/// <param name="Run">What a choice does (its own edit).</param>
/// <param name="Preferred">Whether it is the safe first choice (shown in bold).</param>
/// <param name="AutoFix">Whether it is an autofix (see <see cref="CodeAction.AutoFix"/>).</param>
public sealed record QuickItem(string Title, Action Run, bool Preferred, bool AutoFix)
{
    /// <summary>The number of autofixes in a list; more than one go into a submenu.</summary>
    /// <param name="items">The list.</param>
    /// <returns>The count.</returns>
    public static int AutoFixCount(IEnumerable<QuickItem> items) => items.Count(i => i.AutoFix);

    /// <summary>The title of the submenu that holds the autofixes when there are more than one.</summary>
    /// <param name="count">How many.</param>
    /// <returns>The title, <c>Auto fixes available (2)</c>.</returns>
    public static string GroupTitle(int count) => "Auto fixes available (" + count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ")";
}
