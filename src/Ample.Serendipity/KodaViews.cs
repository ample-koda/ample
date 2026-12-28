using System.Globalization;
using System.Windows;

namespace Ample.Serendipity;

// What the views that draw their own things tell Koda about a point of them (KodaTargets finds them by going up the tree from the pointer).
// Each gives the thing itself and where it is drawn, so the line of Koda ends on it and the question names exactly it.

/// <content>The board: a block, a group, a port, a wire.</content>
public sealed partial class BlockGraphView : IKodaTarget
{
    /// <summary>Gets or sets the type of a block of the song by its name (the blocks inside a closed group are not on the board).</summary>
    public Func<string, string?>? KodaTypeOf { get; set; }

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (PortHit(at, outputs: true, inputs: true) is { } port && graph.Nodes.FirstOrDefault(n => n.Name == port.Block) is { IsGroupPart: false } owner)
        {
            string kind = port.Output ? owner.OutputType(port.Port) : owner.InputType(port.Port);
            return new KodaPick(KodaItems.Port(port.Block, port.Output, port.Port, kind), this, () => PortBox(port.Block, port.Port, port.Output)) { Alive = () => KodaHas(port.Block) };
        }

        if (HitTest(at) is { } node)
        {
            string name = node.Name;
            KodaItem item = node.Type == BlockGraph.GroupCardType
                ? KodaItems.Group(name, node.Title, [.. node.GroupMembers.Select(m => (m, KodaTypeOf?.Invoke(m) ?? "block"))])
                : KodaItems.Block(name, node.Type);
            return new KodaPick(item, this, () => CardRectInView(name)) { Choose = () => SelectBlock(name), Alive = () => KodaHas(name), Now = () => KodaItems.Also(item, KodaMeter(name)) };
        }

        if (LinkHit(at) is { } link)
        {
            Point on = ToBoard(at);   // the place on the wire the person pointed at, kept on the board so it follows a pan and a zoom
            return new KodaPick(KodaItems.Wire(link.From, link.Output, link.To, link.Input), this, () => graph.Links.Contains(link) ? Around(ToScreen(on), 6) : null)
            {
                Alive = () => graph.Links.Contains(link),
            };
        }

        return null;
    }

    // what the meter on the card shows, while the block plays live
    private string KodaMeter(string name) => CardMeterStatus?.Invoke(name) is { Length: > 0 } shows ? $"Its meter now: {shows}." : string.Empty;

    // a block (or a group) that is gone from the song is no longer looked at
    private bool KodaHas(string name) => graph.Nodes.Any(n => n.Name == name);

    internal Rect? PortBox(string block, string port, bool output)
    {
        if (graph.Nodes.FirstOrDefault(n => n.Name == block) is not { } node) return null;
        Point p = Where(node);
        return (output ? node.OutputAt(port, p.X, p.Y) : node.InputAt(port, p.X, p.Y)) is { } c ? Around(ToScreen(new Point(c.X, c.Y)), PortRadius * zoom) : null;
    }

    private Rect? Around(Point middle, double half)
    {
        Rect box = new(middle.X - half, middle.Y - half, half * 2, half * 2);
        return box.IntersectsWith(new Rect(0, 0, ActualWidth, ActualHeight)) ? box : null;
    }
}

/// <content>The arrangement: a part of a block on its bars, or the timeline at a bar.</content>
public sealed partial class PlaylistView : IKodaTarget
{
    /// <summary>Gets or sets what tells Koda about a stretch of bars, or null.</summary>
    public Func<LoopRange, KodaItem?>? KodaBars { get; set; }

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (ClipAt(at) is { } hit)
        {
            PlaylistClip clip = hit.Clip;
            return new KodaPick(KodaItems.Bar(clip.Block, clip.Start, clip.Span, clip.Name), this, () => KodaClipBox(clip.Block, clip.Index));
        }

        // the name of a lane, and its bars where nothing is placed: the whole lane
        if (RowAt(at.Y) is { } row)
        {
            KodaItem? lane = KodaLane(row);
            return lane is null ? null : new KodaPick(lane, this, () => rows.FirstOrDefault(r => KodaLane(r)?.Key == lane.Key) is { } now ? KodaLaneBox(now) : null);
        }

        if (at.X < HeaderWidth) return null;

        int bar = Math.Max(1, (int)Math.Floor(BarAt(at.X)) + 1);
        if (at.Y < RulerHeight && loop is { } l && bar >= l.Start && bar <= l.End && KodaBars?.Invoke(l) is { } bars)
        {
            return new KodaPick(bars, this, () => new Rect(BarX(l.Start - 1), 0, Math.Max(2, BarX(l.End) - BarX(l.Start - 1)), RulerHeight));
        }

        return new KodaPick(KodaBars?.Invoke(new LoopRange(bar, bar)) ?? KodaItems.Arrangement(bar), this, () => new Rect(BarX(bar - 1), 0, Math.Max(2, BarX(bar) - BarX(bar - 1)), RulerHeight));
    }

    private KodaItem? KodaLane(Row row) => row switch
    {
        { Kind: RowKind.Line, Line: { } line } => KodaLane(line),
        { Kind: RowKind.Group, Members.Count: > 0 } => KodaItems.Lane(row.Key ?? row.Text, [.. row.Members.Select(m => m.Name)], group: true),
        { Kind: RowKind.Group, Line: { } part } => KodaLane(part),
        { Kind: RowKind.Master } => KodaItems.Lane("Master", row.Text.Split(" → ", StringSplitOptions.RemoveEmptyEntries), source: row.Block ?? string.Empty),
        { Block: { Length: > 0 } block } => KodaItems.Block(block, "block"),
        _ => null,
    };

    private static KodaItem KodaLane(PlaylistLine line)
    {
        string[] order =
        [
            .. line.NoteSides.SelectMany(n => n.Steps), .. line.Sources.Select(s => s.Block).OfType<string>(),
            .. line.Sources.SelectMany(s => s.Pre), .. line.Chain,
        ];
        string placed = string.Join(", ", line.Clips.Take(24).Select(c => $"{c.Block} bars {c.At} to {c.At + c.Length - 1}"));
        string source = line.Sources.Select(s => s.Block).OfType<string>().FirstOrDefault() ?? string.Empty;
        return KodaItems.Lane(line.Name, [.. order.Distinct(StringComparer.Ordinal)], placed, line.Terminal ?? string.Empty, source);
    }

    // a lane is its name: the line of Koda ends there, and not where the row ends
    private Rect? KodaLaneBox(Row row)
    {
        Rect box = Rect.Intersect(new Rect(0, RowTop(row), HeaderWidth, row.Height), new Rect(0, RulerHeight, HeaderWidth, Math.Max(0, ActualHeight - RulerHeight)));
        return box.IsEmpty || box.Height < 1 ? null : box;
    }

    // where a clip is drawn now (it can have moved, or be scrolled out of sight)
    private Rect? KodaClipBox(string block, int index)
    {
        foreach (Row row in rows)
        {
            if (row.Line?.Clips.FirstOrDefault(c => c.Block == block && c.Index == index) is not { } clip || !ShowsClip(row, clip)) continue;
            (double start, double length) = Placement(clip);
            Rect box = ClipRect(row, start, length);
            return box.IntersectsWith(new Rect(0, 0, ActualWidth, ActualHeight)) ? box : null;
        }

        return null;
    }
}

/// <content>The piano roll: a note.</content>
public sealed partial class PianoRollView : IKodaTarget
{
    /// <summary>Gets or sets what tells the block whose notes the roll shows now (for Koda), or null.</summary>
    public Func<string?>? KodaBlock { get; set; }

    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (HitNote(at) is not { } note) return null;
        string start = (note.Start + 1).ToString("0.###", CultureInfo.InvariantCulture), length = note.Length.ToString("0.###", CultureInfo.InvariantCulture);
        KodaItem item = KodaItems.Part(
            "the piano roll",
            "the note " + PitchNames.Shown(note.Pitch),
            "A note of the clip: drag it to another beat or pitch, drag its end for its length.",
            $"it starts at beat {start} of the clip, is {length} beats long and has velocity {note.Velocity}",
            block: KodaBlock?.Invoke() ?? string.Empty,
            id: $"{start}|{note.Pitch}");
        return new KodaPick(item, this, () => notes.Contains(note) && NoteRect(note) is var box && box.IntersectsWith(new Rect(0, 0, ActualWidth, ActualHeight)) ? box : null)
        {
            Alive = () => notes.Contains(note),
        };
    }
}

/// <content>The mixer: a strip (the block it is of).</content>
public sealed partial class MixerView : IKodaTarget
{
    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        if (StripAt(at) is not { } hit) return null;
        Strip strip = hit.Strip;
        return new KodaPick(KodaStrip(strip), this, () => strips.IndexOf(strip) is >= 0 and var i ? new Rect(StripLeft(i), 0, StripWidth, ActualHeight) : null)
        {
            Alive = () => strips.Contains(strip),
            Now = () => KodaStrip(strip),
        };
    }

    // the levels are the ones the meters show at this moment: nothing is measured or waited for
    private KodaItem KodaStrip(Strip strip)
    {
        string title = strip.Title.Length > 0 ? strip.Title : strip.Block;
        string level = strip.Kind switch
        {
            StripKind.Master => $", level now {KodaLevels.Say(masterPeak)}, highest {KodaLevels.Say(masterHold)}"
                + (masterMeasure is { } m ? $"; the last build: {m.LufsText}, {m.TruePeakText}" : string.Empty),
            StripKind.Lane when strip.Index >= 0 => $", level now {KodaLevels.Say(laneLevels.GetValueOrDefault((strip.Block, strip.Index)))}",
            _ => string.Empty,
        };
        string value = $"gain {strip.Gain.ToString("0.##", CultureInfo.InvariantCulture)} dB, pan {strip.Pan}{(strip.Mute ? ", muted" : string.Empty)}{(strip.Solo ? ", solo" : string.Empty)}{level}";
        string what = strip.Kind switch { StripKind.Lane => "an input of the mixer", StripKind.Master => "the master", _ => "a bus or a mixer" };
        string hint = strip.Kind switch
        {
            StripKind.Lane => "One input of the mixer: its gain, pan, mute and solo work on this sound alone, before it joins the others.",
            StripKind.Master => "The last strip: everything you hear goes through it, so its gain works on the whole song.",
            _ => "All sounds that go into this block together: its gain and pan work on their sum.",
        };
        return KodaItems.Part("the mixer", "the strip " + title, hint, value, context: what, block: strip.Block, id: strip.Index.ToString(CultureInfo.InvariantCulture));
    }
}

/// <content>The Source view: exactly the characters that are selected, or the line under the pointer.</content>
public sealed partial class CodeEditor
{
    /// <summary>Where a piece of the text is drawn in this editor (from its first line to its last line in view), or null while it is scrolled out of sight.</summary>
    /// <param name="from">The first character.</param>
    /// <param name="to">The end (exclusive).</param>
    public Rect? RangeRect(int from, int to)
    {
        if (!editor.IsVisible || from < 0 || to < from || to > editor.Document.TextLength) return null;
        ICSharpCode.AvalonEdit.Rendering.TextView view = editor.TextArea.TextView;
        view.EnsureVisualLines();
        ICSharpCode.AvalonEdit.TextViewPosition first = new(editor.Document.GetLocation(from)), last = new(editor.Document.GetLocation(Math.Max(from, to - 1)));
        Point top = view.GetVisualPosition(first, ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineTop) - view.ScrollOffset;
        Point bottom = view.GetVisualPosition(last, ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineBottom) - view.ScrollOffset;
        if (bottom.Y < 0 || top.Y > view.ActualHeight) return null;
        double left = Math.Max(0, Math.Min(top.X, first.Line == last.Line ? top.X : 0));
        Point a = view.TranslatePoint(new Point(left, Math.Max(0, top.Y)), this);
        Point b = view.TranslatePoint(new Point(left + 60, Math.Min(view.ActualHeight, bottom.Y)), this);
        return new Rect(a, b);
    }
}

/// <content>A song: its board, its source and what is chosen in them.</content>
public sealed partial class SongDocument : IKodaTarget
{
    /// <inheritdoc/>
    public KodaPick? KodaAt(Point at)
    {
        ICSharpCode.AvalonEdit.TextEditor text = editor.Editor;
        if (views.SelectedIndex == 1 && text.IsVisible)
        {
            Point inText = TranslatePoint(at, text);
            if (!new Rect(text.RenderSize).Contains(inText)) return null;
            if (text.SelectionLength > 0 && editor.SelectionRect() is not null && text.GetPositionFromPoint(inText) is { } on
                && text.Document.GetOffset(on.Location) is var offset && offset >= text.SelectionStart && offset <= text.SelectionStart + text.SelectionLength)
            {
                return KodaCode(text.SelectionStart, text.SelectionStart + text.SelectionLength, select: false);
            }

            if (text.GetPositionFromPoint(inText) is not { } position) return null;
            ICSharpCode.AvalonEdit.Document.DocumentLine line = text.Document.GetLineByNumber(position.Line);
            return line.Length == 0 ? null : KodaCode(line.Offset, line.EndOffset, select: true);
        }

        if (views.SelectedIndex == 0 && board.IsVisible && new Rect(board.RenderSize).Contains(TranslatePoint(at, board))) return KodaSong(board);
        return null;
    }

    /// <summary>What is chosen in the view of the song now, for a question without pointing: the text selected in the Source view first, else the blocks chosen on the board.</summary>
    public IReadOnlyList<KodaPick> KodaChosen()
    {
        ICSharpCode.AvalonEdit.TextEditor text = editor.Editor;
        // the Source view is in front and holds a selection: that is what the person looks at, whatever block is still chosen on the board
        if (KodaItems.Chosen(views.SelectedIndex == 1, views.SelectedIndex == 0, text.SelectionLength, board.SelectedBlocks, ChosenBlock) is not { } blocks)
        {
            return [KodaCode(text.SelectionStart, text.SelectionStart + text.SelectionLength, select: false)];
        }

        List<KodaPick> picks = [];
        foreach (string name in blocks)
        {
            if (Parsed?.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            picks.Add(new KodaPick(KodaItems.Block(name, node.Type), board, () => views.SelectedIndex == 0 ? board.CardRectInView(name) : null) { Alive = KodaAlive });
        }

        return picks;
    }

    private bool KodaAlive() => PresentationSource.FromVisual(this) is not null;

    private KodaPick KodaSong(UIElement on) =>
        new(KodaItems.Song(System.IO.Path.GetFileNameWithoutExtension(Path), relativePath), on, () => new Rect(8, 8, 1, 1)) { Alive = KodaAlive };

    // a piece of the source as the editor holds it now: the block around it is the one whose lines hold its first character
    private KodaPick KodaCode(int from, int to, bool select)
    {
        ICSharpCode.AvalonEdit.TextEditor text = editor.Editor;
        string all = text.Text;
        int line = all.AsSpan(0, Math.Clamp(from, 0, all.Length)).Count('\n');
        string block = Parsed is { } song ? KodaExplain.BlockAtLine(song, line)?.Name ?? string.Empty : string.Empty;
        ICSharpCode.AvalonEdit.Document.ITextSourceVersion? version = text.Document.Version;
        return new KodaPick(KodaItems.Code(relativePath, all, from, to, block), editor, () => views.SelectedIndex == 1 ? editor.RangeRect(from, to) : null)
        {
            // a piece of text is its characters at their place: once the text changes it is no longer that piece
            Alive = () => KodaAlive() && (version is null || (text.Document.Version is { } now && version.BelongsToSameDocumentAs(now) && version.CompareAge(now) == 0)),
            Choose = select ? () => text.Select(from, to - from) : null,
        };
    }
}
