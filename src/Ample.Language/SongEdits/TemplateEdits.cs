using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>A setting of a project template: a <c>{{name}}</c> in its source and the value it has when nothing is chosen.</summary>
/// <param name="Name">The name.</param>
/// <param name="Label">What it is called.</param>
/// <param name="Default">Its value; of a switch <c>disabled</c> when the block is off, else nothing.</param>
/// <param name="Off">Of a switch: what its place holds when the block is off. Null for a setting that is a value.</param>
public sealed record TemplateSetting(string Name, string Label, string Default, string? Off = null)
{
    /// <summary>What the place of a switch holds when the block is off.</summary>
    public const string OffText = " disabled";

    /// <summary>Gets a value indicating whether the setting switches a block on or off.</summary>
    public bool IsSwitch => Off is not null;

    /// <summary>Gets a value indicating whether a switch is on when nothing is chosen.</summary>
    public bool OnByDefault => !IsOff(Default);

    /// <summary>What a chosen value writes in the place of the setting: a switch is on or off, with the text for off that its template gives.</summary>
    /// <param name="value">The value; of a switch <c>on</c>, <c>off</c> or the text that a template writes.</param>
    /// <returns>The text.</returns>
    internal string Written(string value) => Off is null ? value : IsOff(value) ? Off : string.Empty;

    private bool IsOff(string value) => value.Trim() is "off" or "disabled" || (Off is not null && value.Trim().Length > 0 && value.Trim() == Off.Trim());
}

/// <summary>What happens with the master of a template that goes into a song with a master.</summary>
public enum TemplateMaster
{
    /// <summary>Nothing was chosen: the edit is refused, so that the person is asked.</summary>
    Ask,

    /// <summary>What it was fed with goes into the master of the song.</summary>
    Link,

    /// <summary>It comes in too: the song has two masters then.</summary>
    Add,
}

/// <summary>
/// Project templates: blocks of a song as a source of their own (<c>template.extract</c>), values of them as settings (<c>template.settings</c>), the settings filled in
/// (<c>template.fill</c>), and the blocks in another song, under free names and at another bar (<c>template.insert</c>). The file of a template is made and read by the editors.
/// </summary>
public static partial class TemplateEdits
{
    /// <summary>The longest source a template may give, in characters.</summary>
    public const int MaxLength = 8_000_000;

    private const int MaxBar = 1_000_000;

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("template.append", (text, op, _) => Append(text, op.Text("source"))),
        new("template.extract", (text, op, ctx) => Extract(text, ctx, op.Texts("blocks"))),
        new("template.settings", (text, op, _) => MakeSettings(
            text,
            [.. Listed(op, "values").Select(v => (v.Text("block"), v.Text("param"), v.Text("name")))],
            [.. op.Objects("switches").Select(v => (v.Text("block"), v.Text("name")))])),
        new("template.fill", (text, op, _) => SongLineEnds.Keep(
            text, plain => Fill(plain, Settings(op), Values(op)) is { } filled ? SongEditResult.Of(InSong(op.TextOrNull("song"), filled)) : TooLong())),
        new("template.insert", (text, op, ctx) => Insert(text, ctx, SpreadText.Of(op.Text("source"), ctx.Spec)?.Text ?? op.Text("source"), Settings(op), Values(op), op.Whole("at"), Master(op))),
    ];

    /// <summary>The blocks of a text: type, name, first and last line (0 first; a block ends where its braces close). The source of a template is no whole song, so this is no parse.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The blocks, in the order of the text.</returns>
    public static IReadOnlyList<(string Type, string Name, int Start, int End)> Blocks(string? text)
    {
        string[] lines = (text ?? string.Empty).Split('\n');
        List<(string, string, int, int)> found = [];
        for (int i = 0; i < lines.Length; i++)
        {
            Match header = Header().Match(lines[i]);
            if (!header.Success) continue;
            int depth = Depth(lines[i]), end = i;
            while (depth > 0 && end + 1 < lines.Length) depth += Depth(lines[++end]);
            found.Add((header.Groups[1].Value, header.Groups[2].Value, i, end));
            i = end;
        }

        return found;
    }

    /// <summary>The settings that a source asks for: the names between <c>{{</c> and <c>}}</c>.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The names, each once.</returns>
    public static IReadOnlyList<string> SettingsIn(string source) => [.. Placeholder().Matches(source ?? string.Empty).Select(m => m.Groups[1].Value).Distinct()];

    /// <summary>The links of some blocks to blocks that are not taken along: these cannot work in another song.</summary>
    /// <param name="document">The song.</param>
    /// <param name="blocks">The blocks that are taken along.</param>
    /// <returns>The block and the block it reads from.</returns>
    public static IReadOnlyList<(string Block, string From)> LeftOut(AmpleDocument document, IEnumerable<string> blocks)
    {
        HashSet<string> wanted = new(blocks, StringComparer.Ordinal);
        return [.. Chosen(document, wanted).SelectMany(b => b.Froms.Where(f => !wanted.Contains(f.Block)).Select(f => (b.Name, f.Block)))];
    }

    /// <summary>The bar where the first block of a source starts, 1 when nothing is placed: the bar a template goes to is where this one comes.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The bar.</returns>
    public static int FirstBar(string source) =>
        SongLineEnds.Plain(source).Split('\n').Select(line => Header().Match(line) is { Success: true } h ? FirstPart().Match(line, h.Length) : Match.Empty)
            .Where(m => m.Success).Select(m => Number(m.Groups[1].Value)).DefaultIfEmpty(1).Min();

    /// <summary>The values of a source that can become settings, each parameter of a block once: no links, no notes, no section.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The block, the parameter and what is written for it.</returns>
    public static IReadOnlyList<(string Block, string Parameter, string Value)> Values(string source)
    {
        string text = OverLines(SongLineEnds.Plain(source));
        string[] lines = text.Split('\n');
        List<(string Block, string Parameter, string Value)> found = [];
        foreach (var (_, name, start, end) in Blocks(text))
        {
            for (int i = start + 1; i < end; i++)
            {
                Match m = SettableLine().Match(lines[i]);
                if (!m.Success || NoSetting().IsMatch(m.Groups[1].Value) || m.Groups[2].Value.Contains('{')) continue;
                if (!found.Any(f => f.Block == name && f.Parameter == m.Groups[1].Value)) found.Add((name, m.Groups[1].Value, m.Groups[2].Value.Trim()));
            }
        }

        return found;
    }

    /// <summary>The blocks of a source that can be switched on or off (the header ends with its brace) and whether each is on now.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<(string Block, bool On)> Switches(string source)
    {
        string text = OverLines(SongLineEnds.Plain(source));
        string[] lines = text.Split('\n');
        return [.. Blocks(text).Select(b => (b.Name, Head: lines[b.Start].TrimEnd())).Where(b => b.Head.EndsWith('{')).Select(b => (b.Name, !DisabledFlag().IsMatch(b.Head[..^1])))];
    }

    /// <summary>Whether a song and a template both have a master, so that the person is asked what happens with the one of the template.</summary>
    /// <param name="song">The song.</param>
    /// <param name="source">The source of the template.</param>
    /// <returns>True when both have one.</returns>
    public static bool HasTwoMasters(string song, string source) => HasMaster(song) && HasMaster(source);

    /// <summary>The source of some blocks as they are written, in the order of the song, a blank line between, without the links to other blocks and without spaces at the end of a line.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The source.</returns>
    public static SongEditResult Extract(string text, SongEditContext context, IReadOnlyList<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(context);
        // the cables that lead out are left out by their lines: a block on one line is written over several lines for that, and one that keeps all it has stays on its line
        return SongLineEnds.Keep(text, song => SpreadText.Around(song, context.Spec, lines => Taken(lines, context, blocks)));
    }

    private static SongEditResult Taken(string song, SongEditContext context, IReadOnlyList<string> blocks)
    {
        string[] lines = song.Split('\n');
        HashSet<string> wanted = new(blocks, StringComparer.Ordinal);
        List<string> parts = [];
        foreach (BlockNode b in Chosen(context.Parse(song), wanted))
        {
            HashSet<int> left = [.. b.Froms.Where(f => !wanted.Contains(f.Block)).Select(f => f.Line)];
            parts.Add(string.Join('\n', Enumerable.Range(b.Line, b.CloseLine - b.Line + 1).Where(i => !left.Contains(i)).Select(i => lines[i].TrimEnd())));
        }

        return parts.Count > 0 ? SongEditResult.Of(string.Join("\n\n", parts)) : SongEditResult.Refuse("Choose the blocks first: a template is made from the chosen blocks.");
    }

    /// <summary>Makes values of the source settings: <c>{{name}}</c> in the place of a value, or behind the header of a block that people may switch on or off.</summary>
    /// <param name="source">The source.</param>
    /// <param name="values">The block, the parameter and the name of the setting.</param>
    /// <param name="switches">The block and the name of the setting; it holds the flag <c>disabled</c> or nothing.</param>
    /// <returns>The source. A value or block that is not there is left out.</returns>
    public static SongEditResult MakeSettings(
        string source, IReadOnlyList<(string Block, string Parameter, string Name)> values, IReadOnlyList<(string Block, string Name)> switches)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(switches);
        if (values.Select(v => v.Name).Concat(switches.Select(s => s.Name)).Any(n => !SettingName().IsMatch(n)))
        {
            return SongEditResult.Refuse("The name of a setting has letters, digits, _ and - only.");
        }

        return SongLineEnds.Keep(source, text =>
        {
            SpreadText? spread = SpreadText.Of(text);   // a block on one line that gets no setting stays on its line
            string made = WithSettings(spread?.Text ?? text, values, switches);
            return SongEditResult.Of(spread?.Back(made) ?? made);
        });
    }

    // a source is read line by line: its blocks on one line are written over several lines first
    private static string OverLines(string text) => SpreadText.Of(text)?.Text ?? text;

    private static string WithSettings(
        string text, IReadOnlyList<(string Block, string Parameter, string Name)> values, IReadOnlyList<(string Block, string Name)> switches)
    {
        string[] lines = text.Split('\n');
        ILookup<string, (string Type, string Name, int Start, int End)> blocks = Blocks(text).ToLookup(b => b.Name, StringComparer.Ordinal);
        foreach (var (block, parameter, name) in values)
        {
            foreach (var (_, _, start, end) in blocks[block].Take(1))
            {
                for (int i = start + 1; i < end; i++)
                {
                    Match m = ValueLine().Match(lines[i]);
                    if (!m.Success || m.Groups[2].Value != parameter) continue;
                    lines[i] = m.Groups[1].Value + parameter + m.Groups[3].Value + "{{" + name + "}}";
                    break;
                }
            }
        }

        foreach (var (block, name) in switches)
        {
            foreach (var (_, _, start, _) in blocks[block].Take(1))
            {
                string head = lines[start].TrimEnd();
                if (!head.EndsWith('{')) continue;
                lines[start] = DisabledFlag().Replace(head[..^1], string.Empty, 1).TrimEnd() + "{{" + name + "}} {";
            }
        }

        return string.Join('\n', lines);
    }

    /// <summary>The source with the settings filled in; a setting without a value keeps its default.</summary>
    /// <param name="source">The source.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="values">The chosen values.</param>
    /// <returns>The source, or null when it would be longer than <see cref="MaxLength"/>.</returns>
    public static string? Fill(string source, IReadOnlyList<TemplateSetting> settings, IReadOnlyDictionary<string, string>? values = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(settings);
        Dictionary<string, string> chosen = new(StringComparer.Ordinal);
        Dictionary<string, TemplateSetting> known = new(StringComparer.Ordinal);
        foreach (TemplateSetting s in settings.Where(s => known.TryAdd(s.Name, s))) chosen[s.Name] = s.Written(s.Default);
        foreach ((string name, string value) in values ?? new Dictionary<string, string>()) chosen[name] = known.TryGetValue(name, out TemplateSetting? s) ? s.Written(value) : value;
        // counted before it is made: a short source with many places and a long value would give a text without end
        long length = source.Length;
        foreach (Match m in Placeholder().Matches(source)) length += chosen.GetValueOrDefault(m.Groups[1].Value, string.Empty).Length;
        return length > MaxLength ? null : Placeholder().Replace(source, m => chosen.GetValueOrDefault(m.Groups[1].Value, string.Empty));
    }

    /// <summary>A template as a song of its own, to listen to it: its settings at their defaults, in the tempo, the meter and the language version of a song.</summary>
    /// <param name="song">The open song, or null.</param>
    /// <param name="source">The source of the template.</param>
    /// <param name="settings">Its settings.</param>
    /// <returns>The text, or null when it would be longer than <see cref="MaxLength"/>.</returns>
    public static string? Listen(string? song, string source, IReadOnlyList<TemplateSetting> settings) =>
        Fill(SongLineEnds.Plain(source), settings) is { } filled ? InSong(song, filled) : null;

    private static string InSong(string? song, string source) =>
        SongLine().Match(SongLineEnds.Plain(song ?? string.Empty)) is { Success: true } head ? head.Value + "\n" + source : source;

    /// <summary>The song with blocks added at its end, a blank line between.</summary>
    /// <param name="text">The song.</param>
    /// <param name="source">The blocks.</param>
    /// <returns>The result; the new blocks are chosen.</returns>
    public static SongEditResult Append(string text, string source)
    {
        string blocks = SongLineEnds.Plain(source);
        return blocks.Trim().Length == 0
            ? SongEditResult.Refuse("There is nothing to add.")
            : SongLineEnds.Keep(text, song => SongEditResult.Of(Join(song, blocks), SongSelection.Blocks(Blocks(blocks).Select(b => b.Name))));
    }

    /// <summary>Puts a template in a song: the settings filled in, the bars moved, the blocks under names that are free, behind the blocks of the song.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="source">The source of the template.</param>
    /// <param name="settings">Its settings.</param>
    /// <param name="values">The chosen values.</param>
    /// <param name="at">The bar where the first block of the template starts.</param>
    /// <param name="master">What happens with its master when the song has one.</param>
    /// <returns>The result; the blocks that came in are chosen.</returns>
    public static SongEditResult Insert(
        string text,
        SongEditContext context,
        string source,
        IReadOnlyList<TemplateSetting> settings,
        IReadOnlyDictionary<string, string>? values,
        int at,
        TemplateMaster master = TemplateMaster.Ask)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (at > MaxBar) return SongEditResult.Refuse($"A template starts at bar {MaxBar} at the latest.");
        string written = SongLineEnds.Plain(source);
        if (Fill(written, settings, values) is not { } filled) return TooLong();
        string body = ShiftBars(filled, Math.Max(1, at) - FirstBar(filled));
        return SongLineEnds.Keep(text, song => PutIn(song, context, body, master));
    }

    private static SongEditResult PutIn(string song, SongEditContext context, string body, TemplateMaster master)
    {
        HashSet<string> taken = [.. Blocks(song).Select(b => b.Name), .. context.Parse(song).Uses.Select(u => u.Instance)];
        bool twoMasters = HasTwoMasters(song, body);
        if (twoMasters && master == TemplateMaster.Ask) return SongEditResult.Refuse("The song has a master already: link the template to it, or add its own master.");
        string renamed = RenameBlocks(body, taken, context.Spec);
        return twoMasters && master == TemplateMaster.Link ? Link(song, context, renamed) : Append(song, renamed);
    }

    // what fed the master of the template goes into a free input of the mixer in front of the master of the song, or into a new mixer there
    private static SongEditResult Link(string song, SongEditContext context, string source)
    {
        string rest = WithoutMasters(source);
        HashSet<string> own = [.. Blocks(source).Where(b => b.Type == "master").Select(b => b.Name)];
        AmpleDocument both = context.Parse(Join(song, source));
        List<(string Block, string Output)> feeds = [.. both.Blocks.Where(b => own.Contains(b.Name)).SelectMany(b => b.Froms)
            .Where(f => f.Input == MasterInput && !f.Disabled).Select(f => (f.Block, f.Output))];
        SongSelection came = SongSelection.Blocks(Blocks(rest).Select(b => b.Name));
        EditSteps steps = new(rest.Length > 0 ? Join(song, rest) : song, context);
        if (feeds.Count == 0) return steps.Result(came);
        if (steps.Doc.Blocks.FirstOrDefault(b => b.Type == "master") is not { } mine) return SongEditResult.Refuse("The master of the song has an error. Repair it first.");
        FromLine? old = mine.Froms.FirstOrDefault(f => f.Input == MasterInput);
        BlockNode? mixer = MixerLane.End(steps.Doc, steps.Spec)?.Sum;
        if (mixer is not null && SendEdits.MostInputs - mixer.Froms.Select(f => f.Input).Distinct().Count() >= feeds.Count)
        {
            Feed(steps, mixer.Name, feeds);
            return steps.Result(came);
        }

        string name = LineEdits.FreshName(steps.Doc, mine.Name + "-mix");
        steps = new(Join(Join(song, $"mixer {name} {{\n}}"), rest), context);
        if (old is not null) steps.Do(d => Edits.Disconnect(d, mine.Name, MasterInput));
        Feed(steps, name, old is null ? feeds : [(old.Block, old.Output), .. feeds]);
        steps.Do(d => Edits.Connect(d, steps.Spec, name, "audio", mine.Name, MasterInput));
        return steps.Result(came);
    }

    private const string MasterInput = "mix";

    private static void Feed(EditSteps steps, string mixer, List<(string Block, string Output)> feeds)
    {
        foreach (var (block, output) in feeds)
        {
            int slot = SendEdits.FreeInput(steps.Doc.Blocks.First(b => b.Name == mixer));
            SendEdits.Grow(steps, mixer, slot + 1);
            steps.Do(d => Edits.Connect(d, steps.Spec, block, output, mixer, SendEdits.Input(slot)));
        }
    }

    // "at 1 for 8" in a header with all its parts, and the bars of a curve auto(1:-8, 9:-5): these are bars of the song; points in seconds (0.5s:-60) stay
    internal static string ShiftBars(string source, int offset)
    {
        if (offset == 0) return source;
        return string.Join('\n', source.Split('\n').Select(line => Header().IsMatch(line)
            ? PartBar().Replace(line, m => m.Groups[1].Value + (Number(m.Groups[2].Value) + offset).ToString(CultureInfo.InvariantCulture))
            : AutoCurve().Replace(line, m => "auto(" + FromBarOne(CurveBar().Replace(m.Groups[1].Value, p => p.Groups[1].Value + Moved(p.Groups[2].Value, offset))) + ")")));
    }

    // a curve that came before bar 1 starts at bar 1, with the value it has there (between two plain numbers that is on the line, else the value of the last point before it)
    private static string FromBarOne(string points)
    {
        List<(string Text, double Bar, string Value)> all = [.. points.Split(',').Select(p => (Text: p, At: BarPoint().Match(p)))
            .Select(p => (p.Text, Bar: p.At.Success ? Decimal(p.At.Groups[1].Value) : double.NaN, Value: p.At.Groups[2].Value))];
        if (!all.Any(p => p.Bar < 1)) return points;
        (_, double lastBar, string last) = all.Where(p => p.Bar < 1).MaxBy(p => p.Bar);
        List<string> kept = [.. all.Where(p => !(p.Bar < 1)).Select(p => p.Text.Trim())];
        if (all.All(p => p.Bar != 1))
        {
            (_, double nextBar, string next) = all.Where(p => p.Bar > 1).DefaultIfEmpty((Text: string.Empty, Bar: double.NaN, Value: string.Empty)).MinBy(p => p.Bar);
            Match a = PlainValue().Match(last), b = PlainValue().Match(next);
            if (a.Success && b.Success && a.Groups[2].Value == b.Groups[2].Value)
            {
                double from = Decimal(a.Groups[1].Value), to = Decimal(b.Groups[1].Value);
                last = WebRounding.HalfUp(from + ((to - from) * (1 - lastBar) / (nextBar - lastBar)), 2).ToString(CultureInfo.InvariantCulture) + a.Groups[2].Value;
            }

            kept.Insert(0, "1:" + last.Trim());
        }

        return string.Join(", ", kept);
    }

    private static string Moved(string bar, int offset) =>
        WebRounding.HalfUp(Decimal(bar) + offset, 6).ToString(CultureInfo.InvariantCulture);

    // a name that is taken gets -2, -3 and so on; the links inside the source follow, and so does a value that reads a block (env.level, synth:snap)
    private static string RenameBlocks(string source, IEnumerable<string> taken, SpecData spec)
    {
        HashSet<string> used = new(taken, StringComparer.Ordinal);
        Dictionary<string, string> map = new(StringComparer.Ordinal);
        string[] lines = source.Split('\n');
        foreach (var (_, name, start, _) in Blocks(source))
        {
            string free = BlockMentions.FreeName(name, used);
            map[name] = free;
            Group at = Header().Match(lines[start]).Groups[2];
            lines[start] = lines[start][..at.Index] + free + lines[start][(at.Index + at.Length)..];
        }

        Dictionary<string, HashSet<string>> outputs = [];
        foreach (var (type, name, _, _) in Blocks(source))
        {
            if (map[name] != name) outputs[name] = spec.Templates.TryGetValue(type, out TemplateSpec? kind) ? [.. kind.Outputs.Select(o => o.Name)] : [];
        }

        if (outputs.Count == 0) return string.Join('\n', lines);
        bool Reads(string block, string output) => outputs.TryGetValue(block, out HashSet<string>? own) && (output.Length == 0 || own.Contains(output));
        foreach (var (type, _, start, end) in Blocks(source))
        {
            foreach (int i in BlockMentions.Lines(lines, type, start, Math.Min(end, lines.Length - 1)))
            {
                lines[i] = BlockMentions.Rename(lines[i], BlockMentions.InLine(lines[i], Reads), map);
            }
        }

        return string.Join('\n', lines);
    }

    private static string WithoutMasters(string source)
    {
        List<string> lines = [.. source.Split('\n')];
        foreach (var (type, _, start, end) in Blocks(source).Reverse())
        {
            if (type == "master") lines.RemoveRange(start, end - start + 1);
        }

        return BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
    }

    private static IEnumerable<BlockNode> Chosen(AmpleDocument document, HashSet<string> wanted)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Blocks.Where(b => wanted.Contains(b.Name) && b.CloseLine >= 0).OrderBy(b => b.Line);
    }

    private static string Join(string text, string source) => text.TrimEnd() + "\n\n" + source.Trim() + "\n";

    private static bool HasMaster(string text) => Blocks(text).Any(b => b.Type == "master");

    private static int Depth(string line) => line.Count(c => c == '{') - line.Count(c => c == '}');

    private static int Number(string digits) => int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);

    // the patterns take a few digits only, so this is never out of range
    private static double Decimal(string digits) => double.Parse(digits, NumberStyles.Float, CultureInfo.InvariantCulture);

    private static SongEditResult TooLong() => SongEditResult.Refuse("The template is too long with these values.");

    // a list that may be empty but not left out
    private static IReadOnlyList<SongEditOp> Listed(SongEditOp op, string name) => op.Has(name) ? op.Objects(name) : throw new SongEditFieldException(name, "a list of objects");

    private static List<TemplateSetting> Settings(SongEditOp op) =>
        [.. Listed(op, "settings").Select(s => new TemplateSetting(
            s.Text("name"), s.TextOrNull("label") ?? s.Text("name"), s.TextOrNull("default") ?? string.Empty, Off(s.TextOrNull("kind"), s.TextOrNull("off"))))];

    /// <summary>What a switch of a template writes when its block is off.</summary>
    /// <param name="kind">The kind of the setting; a switch is <c>switch</c>.</param>
    /// <param name="off">The text the template gives; empty or null when the file does not say.</param>
    /// <returns>The text, or null for a setting that is a value.</returns>
    public static string? Off(string? kind, string? off) => kind == "switch" ? off is { Length: > 0 } ? off : TemplateSetting.OffText : null;

    private static Dictionary<string, string> Values(SongEditOp op)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);
        if (op.ObjectOrNull("values") is not { } given) return values;
        foreach (JsonProperty p in given.Json.EnumerateObject().Take(SongEditOp.MaxItems)) values[p.Name] = given.TextOrNull(p.Name) ?? string.Empty;
        return values;
    }

    private static TemplateMaster Master(SongEditOp op) => op.TextOrNull("master") switch
    {
        null => TemplateMaster.Ask,
        "link" => TemplateMaster.Link,
        "add" => TemplateMaster.Add,
        _ => throw new SongEditFieldException("master", "link or add, or left out"),
    };

    // the header of a block: type, name, an optional class word of before v1, then a placement, a flag, a freeze or the brace (web/lib/block-header.mjs reads the same)
    [GeneratedRegex(
        @"^([A-Za-z][\w-]*)\s+([A-Za-z][\w-]*)(?:\s+(?:stable|pinned|live)(?:@[\d.]+)?)?(?=\s+(?:at|bake|lock|refresh|disabled|freeze)(?![\w-])|\s*\{)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex Header();

    [GeneratedRegex(@"\G[^{]*?\bat\s+(\d{1,6})", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FirstPart();

    [GeneratedRegex(@"(\bat\s+|,\s*)(\d{1,6})(?=\s+for\b)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PartBar();

    [GeneratedRegex(@"\bauto\(([^)]*)\)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex AutoCurve();

    [GeneratedRegex(@"(^|,\s*)(\d{1,6}(?:\.\d{1,9})?)(?=\s*:)", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex CurveBar();

    [GeneratedRegex(@"^\s*(-?\d{1,7}(?:\.\d{1,9})?)\s*:(.*)$", RegexOptions.Singleline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BarPoint();

    [GeneratedRegex(@"^\s*(-?\d{1,9}(?:\.\d{1,9})?)(\s*[A-Za-z%]*)\s*$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PlainValue();

    // the web reads the same lines (web/lib/template-model.mjs, spec-tests/template-sources)
    [GeneratedRegex(@"^\s+([A-Za-z_][A-Za-z0-9_-]*)\s+(\S.*)$", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SettableLine();

    [GeneratedRegex(@"^(?:from|notes|note|melody)(?![A-Za-z0-9_])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NoSetting();

    [GeneratedRegex(@"\{\{([\w-]+)\}\}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\A[\w-]+\z", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SettingName();

    [GeneratedRegex(@"^(\s+)([A-Za-z_][\w-]*)(\s+)\S", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ValueLine();

    [GeneratedRegex(@"\s+disabled\b", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DisabledFlag();

    // the line that starts a song: its name in quotes and its settings between braces
    [GeneratedRegex(
        "^[ \\t]*composition(?:[ \\t]+\"(?:[^\"\\\\\\n]|\\\\.)*\")?\\s*\\{(?:\"[^\"\\n]*\"|[^}\"])*\\}", RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex SongLine();

    [GeneratedRegex(@"\n{3,}", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex BlankLines();
}
