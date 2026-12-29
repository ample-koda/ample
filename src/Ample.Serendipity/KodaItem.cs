using System.Globalization;

namespace Ample.Serendipity;

/// <summary>
/// One thing Koda looks at: a block, a group, a field, a port, a piece of code, a file, a part of a window. It follows the subjects of the web Studio
/// (<c>web/lib/koda-context.mjs</c>): the same kinds, the same name in the bubble and the same sentence in the question. Made by <see cref="KodaItems"/>.
/// </summary>
/// <param name="Kind">The kind, as the web names it (block, group, part, field, type, template, port, file, tab, bar, song, arrangement, code).</param>
/// <param name="Key">What makes this thing this thing: two picks of the same thing have the same key, two things never share one.</param>
/// <param name="Name">The name for the bubble ("piano", "gain of piano", "lines 12 to 14").</param>
/// <param name="Says">The sentence that tells the model what the person looks at.</param>
public sealed record KodaItem(string Kind, string Key, string Name, string Says)
{
    /// <summary>Gets the block this is, or is a part of (empty when none).</summary>
    public string Block { get; init; } = string.Empty;

    /// <summary>Gets the block type (of a block, a field or a block type of the library), or empty.</summary>
    public string Type { get; init; } = string.Empty;

    /// <summary>Gets the field of a block this is, or empty.</summary>
    public string Field { get; init; } = string.Empty;

    /// <summary>Gets what the thing says about itself (the tip of a control, the words of a template card), or empty.</summary>
    public string Hint { get; init; } = string.Empty;

    /// <summary>Gets the value it has now ("on", "gain 0 dB"), or empty.</summary>
    public string Value { get; init; } = string.Empty;

    /// <summary>Gets the text that goes along (the selected code), or empty.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the first character of a piece of code in its file, or -1.</summary>
    public int From { get; init; } = -1;

    /// <summary>Gets the end of a piece of code in its file (exclusive), or -1.</summary>
    public int To { get; init; } = -1;
}

/// <summary>Makes the things Koda looks at, with the words of the web Studio, and says several of them together.</summary>
public static class KodaItems
{
    /// <summary>The most things Koda looks at together.</summary>
    public const int Most = 12;

    private const int MaxCode = 2000;

    private static string Clip(string? text, int max) => text is null ? string.Empty : text.Length > max ? text[..max] + "…" : text;

    private static string Number(double n) => n.ToString("0.###", CultureInfo.InvariantCulture);

    private static string Leaf(string path) => path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? path;

    /// <summary>A block of the song.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="type">Its type.</param>
    public static KodaItem Block(string name, string type) =>
        new("block", "block " + name, name, $"The user is looking at the block {name} (a {type}).") { Block = name, Type = type };

    /// <summary>A group on the board: a box around some blocks.</summary>
    /// <param name="id">The id of the group.</param>
    /// <param name="title">Its title.</param>
    /// <param name="members">The blocks in it, each with its type.</param>
    public static KodaItem Group(string id, string title, IReadOnlyList<(string Block, string Type)> members)
    {
        ArgumentNullException.ThrowIfNull(members);
        string shown = title.Length > 0 ? title : id;
        string list = string.Join(", ", members.Take(40).Select(m => $"{m.Block} (a {m.Type})"));
        return new("group", "group " + id, "the group " + shown,
            $"The user is looking at the group {shown}, a box around {members.Count} block{(members.Count == 1 ? string.Empty : "s")}: {list}.");
    }

    /// <summary>A part of a window (a button, a strip, a note, a row, a ruler): where it is, its name, what its tip says and its value.</summary>
    /// <param name="area">The window or panel it is in ("the mixer").</param>
    /// <param name="label">Its name.</param>
    /// <param name="hint">What its tip says, or empty.</param>
    /// <param name="value">Its value now, or empty.</param>
    /// <param name="context">The thing it sits in (a channel, a strip), or empty.</param>
    /// <param name="block">The block the window shows, or empty.</param>
    /// <param name="id">What tells it apart from a part with the same name in the same place (a position, a row), or empty.</param>
    public static KodaItem Part(string area, string label, string hint = "", string value = "", string context = "", string block = "", string id = "")
    {
        label = Clip(label, 80);
        string says = $"The user is looking at \"{label}\" in {area}{(block.Length > 0 ? $" of the block {block}" : string.Empty)}"
            + (context.Length > 0 ? $", a part of {Clip(context, 120)}" : string.Empty) + "."
            + (hint.Length > 0 ? $" Its tip says: {Clip(hint, 300)}" : string.Empty)
            + (value.Length > 0 ? $" Its value now: {Clip(value, 240)}." : string.Empty);
        string name = $"{label}{(context.Length > 0 ? " of " + context : string.Empty)} ({area}{(block.Length > 0 ? " of " + block : string.Empty)})";
        return new("part", $"part {area}|{block}|{context}|{label}|{id}", name, says) { Block = block, Hint = hint, Value = value };
    }

    /// <summary>A field of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="type">The type of the block.</param>
    /// <param name="parameter">The name of the field (with its section, as the song writes it).</param>
    /// <param name="value">Its value now.</param>
    public static KodaItem Field(string block, string type, string parameter, string value) =>
        new("field", $"field {block}|{parameter}", $"{parameter} of {block}",
            $"The user is looking at the field {parameter} (now: {(value.Length > 0 ? Clip(value, 300) : "empty")}) of the block {block}{(type.Length > 0 ? $" (a {type})" : string.Empty)}.")
        { Block = block, Type = type, Field = parameter, Value = value };

    /// <summary>A block type of the library.</summary>
    /// <param name="type">The type.</param>
    /// <param name="title">Its title.</param>
    public static KodaItem Type(string type, string title) =>
        new("type", "type " + type, $"the {(title.Length > 0 ? title : type)} block",
            $"The user is looking at the block type {(title.Length > 0 ? title : type)} ({type}) in the block library.")
        { Type = type };

    /// <summary>A template card (a beat, a template of the project).</summary>
    /// <param name="name">Its name.</param>
    /// <param name="say">What it says about itself.</param>
    /// <param name="project">Whether it is a template of the project.</param>
    public static KodaItem Template(string name, string say = "", bool project = false) =>
        new("template", "template " + name, Clip(name, 120),
            $"The user is looking at the {(project ? "project " : string.Empty)}template \"{Clip(name, 120)}\"{(say.Length > 0 ? ": " + Clip(say, 400) : string.Empty)}.")
        { Hint = Clip(say, 400) };

    /// <summary>A port of a block.</summary>
    /// <param name="block">The block.</param>
    /// <param name="output">Whether it is an output.</param>
    /// <param name="name">The name of the port as the song writes it.</param>
    /// <param name="type">The kind of stream it carries (empty when the template does not say).</param>
    public static KodaItem Port(string block, bool output, string name, string type = "")
    {
        string dir = output ? "output" : "input";
        return new("port", $"port {block}|{dir}|{name}", $"the {name} {dir} of {block}",
            $"The user is looking at the {dir} port \"{name}\" of the block {block}{(type.Length > 0 ? $"; it carries {type}" : string.Empty)}.")
        {
            Block = block,
            Hint = output ? $"Here the {(type.Length > 0 ? type : "signal")} of {block} comes out."
                : $"Here {(type.Length > 0 ? type : "a signal")} of another block goes into {block}.",
        };
    }

    /// <summary>A wire between two blocks (the web has no word for it: it is the two ports it joins).</summary>
    /// <param name="from">The block it comes from.</param>
    /// <param name="output">The output it leaves.</param>
    /// <param name="to">The block it goes to.</param>
    /// <param name="input">The input it enters.</param>
    public static KodaItem Wire(string from, string output, string to, string input) =>
        new("port", $"wire {from}|{output}|{to}|{input}", $"the wire from {from} to {to}",
            $"The user is looking at the wire from the output \"{output}\" of the block {from} to the input \"{input}\" of the block {to} "
            + $"(in the song: `from {from}{(output.Length > 0 ? "." + output : string.Empty)}` in {to}, or `-> {to}` in {from}).")
        { Block = to, Hint = $"It takes the {(output.Length > 0 ? output : "output")} of {from} to {to}. Without it {to} does not get {from}." };

    /// <summary>A file or folder of the project.</summary>
    /// <param name="path">The path in the project.</param>
    /// <param name="folder">Whether it is a folder.</param>
    public static KodaItem File(string path, bool folder = false) =>
        new("file", "file " + path, Leaf(path), $"The user is looking at the {(folder ? "folder" : "file")} {path} of the project.");

    /// <summary>The tab of an open file.</summary>
    /// <param name="path">The path in the project.</param>
    public static KodaItem Tab(string path) =>
        new("tab", "tab " + path, "the tab " + Leaf(path), $"The user is looking at the tab {path}: a file that is open in the studio's tab row.");

    /// <summary>A part of a block as it is placed in the arrangement.</summary>
    /// <param name="block">The block.</param>
    /// <param name="at">Its first bar.</param>
    /// <param name="length">Its bars.</param>
    /// <param name="name">The name of the part, or empty.</param>
    public static KodaItem Bar(string block, double at, double length, string name = "") =>
        new("bar", $"bar {block}|{Number(at)}|{Number(length)}", $"{block} at bar {Number(at)}",
            $"The user is looking at the part of the block {block} that is placed in the arrangement at bar {Number(at)} for {Number(length)} bars"
            + $"{(name.Length > 0 ? $" ({name})" : string.Empty)}. In the song it is the `at {Number(at)} for {Number(length)}` of that block.")
        {
            Block = block,
            Hint = $"This part plays from bar {Number(at)} to {Number(at + length - 1)} ({Number(length)} {(length == 1 ? "bar" : "bars")})"
                + $"{(name.Length > 0 ? $" and is called {name}" : string.Empty)}.",
        };

    /// <summary>A whole lane of the arrangement: one sound with everything it goes through, or a group of them.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="blocks">Its blocks, in the order of the sound.</param>
    /// <param name="parts">What is placed on it, in words, or empty.</param>
    /// <param name="into">The block it plays into, or empty.</param>
    /// <param name="source">The block that makes the sound, or empty.</param>
    /// <param name="group">Whether it is a group of lanes.</param>
    public static KodaItem Lane(string name, IReadOnlyList<string> blocks, string parts = "", string into = "", string source = "", bool group = false)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        string shown = (group ? "the group " : "the lane ") + name;
        string holds = string.Join(group ? ", " : " → ", blocks.Take(40));
        string says = $"{(group ? $"{blocks.Count} {(blocks.Count == 1 ? "lane" : "lanes")}" : "The sound goes")}: {holds}{(into.Length > 0 ? " → " + into : string.Empty)}."
            + (parts.Length > 0 ? $" Placed: {parts}." : string.Empty);
        return new("bar", $"{(group ? "lanes" : "lane")} {name}|{(blocks.Count > 0 ? blocks[0] : string.Empty)}", shown, $"The user is looking at {shown} of the arrangement. {says}")
        { Block = source, Hint = says };
    }

    /// <summary>The whole song.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="path">Its file.</param>
    public static KodaItem Song(string name, string path) =>
        new("song", "song " + path, name.Length > 0 ? "the song " + name : "the song",
            $"The user is looking at the whole song{(name.Length > 0 ? " " + name : string.Empty)}{(path.Length > 0 ? $" (file {path})" : string.Empty)}: "
            + "every block in it and how they work together, not one block.");

    /// <summary>The arrangement, optionally at a bar.</summary>
    /// <param name="bar">The bar the person points at, or 0.</param>
    public static KodaItem Arrangement(int bar = 0) =>
        new("arrangement", "arrangement " + bar.ToString(CultureInfo.InvariantCulture), bar > 0 ? $"the arrangement at bar {bar}" : "the arrangement",
            $"The user is looking at the arrangement (the timeline of the song with the bars of every block){(bar > 0 ? $", around bar {bar}" : string.Empty)}.");

    /// <summary>A stretch of bars of the arrangement: what is placed there. What is not known is left out.</summary>
    /// <param name="from">The first bar.</param>
    /// <param name="to">The last bar.</param>
    /// <param name="placed">The clips in it, in words, or empty for none.</param>
    /// <param name="sections">The sections in it, or empty.</param>
    /// <param name="markers">The markers in it, or empty.</param>
    /// <param name="clock">The tempo and the meter, as a sentence, or empty.</param>
    public static KodaItem Span(int from, int to, string placed, string sections = "", string markers = "", string clock = "")
    {
        string bars = from == to ? $"bar {from}" : $"bars {from} to {to}";
        string says = string.Join(" ", new[]
        {
            placed.Length > 0 ? $"Placed there: {placed}." : "Nothing is placed there.",
            sections.Length > 0 ? $"Sections there: {sections}." : string.Empty,
            markers.Length > 0 ? $"Markers there: {markers}." : string.Empty,
            clock,
        }.Where(s => s.Length > 0));
        return new("arrangement", $"arrangement {from}-{to}", bars, $"The user is looking at {bars} of the arrangement (the timeline of the song). {says}") { Hint = says };
    }

    /// <summary>A revision (a saved point) of the project history.</summary>
    /// <param name="id">The start of its id.</param>
    /// <param name="message">Its message.</param>
    /// <param name="branch">The branch it is on.</param>
    /// <param name="reference">The name of its AMPLE Redux record, or empty.</param>
    /// <param name="at">When it was made, or empty.</param>
    public static KodaItem Revision(string id, string message, string branch, string reference = "", string at = "") =>
        new("revision", "checkpoint " + id, "the checkpoint " + (reference.Length > 0 ? reference : id),
            $"The user points at one checkpoint (a saved point) of the project history{(reference.Length > 0 ? ", " + reference : string.Empty)} (id {id}), message \"{Clip(message, 200)}\", "
            + $"on the branch \"{branch}\"{(at.Length > 0 ? ", made " + at : string.Empty)}. The branch name is not a block of the song. To see what that checkpoint changed use "
            + $"ample_revision with id={id} (add path=<file> for a file's diff); ample_history is only the list of earlier AI requests.")
        { Hint = $"\"{Clip(message, 200)}\"{(branch.Length > 0 ? ", on the branch " + branch : string.Empty)}{(at.Length > 0 ? ", made " + at : string.Empty)}." };

    /// <summary>A branch of the project.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="current">Whether it is the one the person is on.</param>
    /// <param name="main">Whether it is the main branch.</param>
    public static KodaItem Branch(string name, bool current = false, bool main = false) =>
        new("branch", "branch " + name, "the branch " + name,
            $"The user is looking at the branch {name}{(current ? " (the one they are on)" : string.Empty)}{(main ? " (the main branch)" : string.Empty)}. ample_history can tell more about it.")
        { Hint = main ? "The main branch of the project." : current ? "The branch you are on." : "A branch of the project." };

    /// <summary>The same thing with a sentence more (what a meter shows at this moment); it stays the same thing.</summary>
    /// <param name="item">The thing.</param>
    /// <param name="more">The sentence, or empty.</param>
    public static KodaItem Also(KodaItem item, string more)
    {
        ArgumentNullException.ThrowIfNull(item);
        return string.IsNullOrEmpty(more) ? item : item with { Says = $"{item.Says} {more}" };
    }

    /// <summary>A piece of code: exactly these characters of the file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="all">The whole text of the file.</param>
    /// <param name="from">The first character.</param>
    /// <param name="to">The end (exclusive).</param>
    /// <param name="block">The block the piece starts in, or empty.</param>
    public static KodaItem Code(string file, string all, int from, int to, string block = "")
    {
        ArgumentNullException.ThrowIfNull(all);
        from = Math.Clamp(from, 0, all.Length);
        to = Math.Clamp(to, from, all.Length);
        int first = 1 + all.AsSpan(0, from).Count('\n');
        int last = first + all.AsSpan(from, to - from).TrimEnd("\r\n").Count('\n');
        string name = first == last ? $"line {first}" : $"lines {first} to {last}";
        return new("code", $"code {file}|{from}|{to}", name, $"The user selected {name}{(block.Length > 0 ? $", inside the block {block}" : string.Empty)}:")
        {
            Block = block,
            Text = Clip(all[from..to], MaxCode),
            From = from,
            To = to,
        };
    }

    /// <summary>The name of some things for the bubble: one, "a and b", or the first three "and N more".</summary>
    /// <param name="items">The things.</param>
    public static string Name(IReadOnlyList<KodaItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return items.Count > 3 ? $"{string.Join(", ", items.Take(3).Select(i => i.Name))} and {items.Count - 3} more" : string.Join(" and ", items.Select(i => i.Name));
    }

    private static string Whole(KodaItem item) => item.Text.Length > 0 ? item.Says + "\n" + item.Text : item.Says;

    /// <summary>The lines that tell the model what the person looks at: one thing, or all of them, numbered, as the web says several things.</summary>
    /// <param name="items">The things.</param>
    public static string Describe(IReadOnlyList<KodaItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0) return string.Empty;
        if (items.Count == 1) return Whole(items[0]);
        return $"The user is looking at {items.Count} things together, and the request is about how they relate:\n"
            + string.Join("\n", items.Select((item, i) => $"{i + 1}. {Whole(item)}"));
    }

    /// <summary>Adds a thing to what Koda looks at, or starts again with only it; the same thing is never there twice and there are never more than <see cref="Most"/>.</summary>
    /// <param name="now">What Koda looks at now.</param>
    /// <param name="item">The thing.</param>
    /// <param name="add">Whether it comes next to the others (Ctrl+Shift).</param>
    public static IReadOnlyList<KodaItem> With(IReadOnlyList<KodaItem> now, KodaItem item, bool add)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(item);
        if (!add) return [item];
        if (now.Any(i => i.Key == item.Key)) return now;
        return now.Count >= Most ? now : [.. now, item];
    }

    /// <summary>
    /// What is chosen in a song for a question without pointing. The text selected in the Source view wins while that view is in front, whatever block is still
    /// chosen on the board; else the blocks chosen on the board (all of them); else the one chosen block.
    /// </summary>
    /// <param name="sourceInFront">Whether the Source view shows.</param>
    /// <param name="boardInFront">Whether the Blocks view shows.</param>
    /// <param name="selected">How many characters are selected in the source.</param>
    /// <param name="onBoard">The blocks chosen on the board.</param>
    /// <param name="chosen">The block the song holds as chosen, or null.</param>
    /// <returns>Null for the selected text; else the blocks (none: the file itself).</returns>
    public static IReadOnlyList<string>? Chosen(bool sourceInFront, bool boardInFront, int selected, IReadOnlyList<string> onBoard, string? chosen)
    {
        ArgumentNullException.ThrowIfNull(onBoard);
        if (sourceInFront && selected > 0) return null;
        if (boardInFront && onBoard.Count > 0) return [.. onBoard.Take(Most)];
        return chosen is { Length: > 0 } ? [chosen] : [];
    }

    /// <summary>
    /// Whether the value of a named control may go into a question. A box that holds something secret (a password, a token, a key of a service) never gives its
    /// value: a question goes to the assistant's provider.
    /// </summary>
    /// <param name="name">The name of the control.</param>
    public static bool MayTellValue(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string[] secret = ["password", "passphrase", "token", "secret", "api key", "apikey", "licence key", "license key", "credential"];
        return !secret.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Takes a thing away from what Koda looks at.</summary>
    /// <param name="now">What Koda looks at now.</param>
    /// <param name="key">The key of the thing.</param>
    public static IReadOnlyList<KodaItem> Without(IReadOnlyList<KodaItem> now, string key)
    {
        ArgumentNullException.ThrowIfNull(now);
        return [.. now.Where(i => i.Key != key)];
    }
}
