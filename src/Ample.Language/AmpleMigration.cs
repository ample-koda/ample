using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>What a migration would do to a song, worked out without writing anything (the impact the author sees before agreeing).</summary>
/// <param name="From">The version the song is written for (the current one when it says nothing).</param>
/// <param name="To">The version it is moved to.</param>
/// <param name="Steps">The upgrade steps that would run, in order.</param>
/// <param name="Text">The migrated text.</param>
/// <param name="Changes">The lines that differ, as before and after.</param>
public sealed record SongMigrationPlan(int From, int To, IReadOnlyList<UpgradeStep> Steps, string Text, IReadOnlyList<LineChange> Changes)
{
    /// <summary>Gets a value indicating whether the migration changes the text at all.</summary>
    public bool Changed => Changes.Count > 0;

    /// <summary>
    /// Gets the sound choices of the migration: each block that a step which is a sound choice (<see cref="UpgradeStep.Choice"/>) reaches, with that step and
    /// whether the author took the new sound for it. A kept block got the old word; a new one did not, and sounds as the new version plays it.
    /// </summary>
    public IReadOnlyList<SoundChoice> Choices { get; init; } = [];
}

/// <summary>One block a sound choice of a migration reaches.</summary>
/// <param name="Block">The name of the block.</param>
/// <param name="Step">The step (a sound choice).</param>
/// <param name="NewSound">True when the author took the new sound (no old word written).</param>
public sealed record SoundChoice(string Block, UpgradeStep Step, bool NewSound)
{
    /// <summary>Gets what the choice means for this block, with its own values (<see cref="UpgradeStep.Question"/>); empty when the title of the step says it all.</summary>
    public string Question { get; init; } = string.Empty;
}

/// <summary>
/// What one sound choice of a migration writes into one block, for both choices: the lines of the text that change when the block keeps its old sound and when it
/// takes the new one (exact: only this step, only the lines of this block).
/// </summary>
/// <param name="Block">The name of the block.</param>
/// <param name="Step">The step (a sound choice).</param>
/// <param name="Keep">The lines that change when the block keeps its old sound (<c>curve-calls ample-legacy-v0.3.0</c> is added).</param>
/// <param name="New">The lines that change when the block takes the new sound (empty when the new sound needs no text).</param>
public sealed record ChoiceDiff(string Block, UpgradeStep Step, IReadOnlyList<LineChange> Keep, IReadOnlyList<LineChange> New)
{
    /// <summary>The changed lines of one choice as text, a line each: <c>12 - old line</c> and <c>12 + new line</c> (what the CLI and the migration dialog show).</summary>
    /// <param name="takeNew">True for the new sound, false for keeping the old one.</param>
    /// <returns>The lines; one saying that the text stays when the choice changes none.</returns>
    public IReadOnlyList<string> Lines(bool takeNew)
    {
        List<string> lines = [];
        foreach (LineChange change in takeNew ? New : Keep)
        {
            if (change.HasBefore) lines.Add($"{change.Line.ToString(System.Globalization.CultureInfo.InvariantCulture),4} - {change.Before}");
            if (change.HasAfter) lines.Add($"{change.Line.ToString(System.Globalization.CultureInfo.InvariantCulture),4} + {change.After}");
        }

        return lines.Count == 0 ? ["the text stays as it is"] : lines;
    }
}

/// <summary>One line of a migration: 1-based line number of the old text, the old line and the new one (empty when the line is added or removed).</summary>
/// <param name="Line">1-based line in the old text.</param>
/// <param name="Before">The old line, or empty for an added line.</param>
/// <param name="After">The new line, or empty for a removed line.</param>
public sealed record LineChange(int Line, string Before, string After)
{
    /// <summary>Gets what kind of change the line is; <see cref="LineChangeKind.Unknown"/> (a change made by hand) is told by the text: an empty side is no line.</summary>
    public LineChangeKind Kind { get; init; }

    /// <summary>Gets a value indicating whether the old text had this line (an empty line is a line; an added line has no old one).</summary>
    public bool HasBefore => Kind switch { LineChangeKind.Changed or LineChangeKind.Removed => true, LineChangeKind.Added => false, _ => Before.Length > 0 };

    /// <summary>Gets a value indicating whether the new text has this line (an empty line is a line; a removed line has no new one).</summary>
    public bool HasAfter => Kind switch { LineChangeKind.Changed or LineChangeKind.Added => true, LineChangeKind.Removed => false, _ => After.Length > 0 };
}

/// <summary>What a <see cref="LineChange"/> does to the text.</summary>
public enum LineChangeKind
{
    /// <summary>Not said: an empty side is no line.</summary>
    Unknown,

    /// <summary>The line is in both texts, differently.</summary>
    Changed,

    /// <summary>The line is only in the new text (it can be empty).</summary>
    Added,

    /// <summary>The line is only in the old text (it can be empty).</summary>
    Removed,
}

/// <summary>
/// Moves a song to the current AMPLE version, on the author's initiative: the same steps as the in-memory upgrade, but the result is meant to be written.
/// <see cref="Plan"/> only works it out; the caller shows <see cref="SongMigrationPlan.Changes"/> and writes <see cref="SongMigrationPlan.Text"/> when the author agrees.
/// </summary>
public static partial class AmpleMigration
{
    /// <summary>Works out the migration of <paramref name="text"/> to the current version.</summary>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="steps">The steps to use (the registered ones when null).</param>
    /// <returns>The plan; nothing is written.</returns>
    /// <param name="components">The components the song imports, so the ports of component instances are renamed too (null: only what the song itself declares is seen).</param>
    /// <param name="to">The version to move to (the current one when null): a test of the steps of one version pins the version they lead to.</param>
    /// <param name="setShift">What a host that knows the project says about a set value (see <see cref="SongFacts.SetShift"/>).</param>
    /// <param name="newSound">The blocks whose author takes the new sound of a sound choice (<see cref="SongFacts.NewSound"/>); null keeps every sound.</param>
    /// <param name="sequenceBends">What a host that knows the project says about the notes of a sequencer (see <see cref="SongFacts.SequenceBends"/>).</param>
    /// <param name="sfzOffsets">What a host that knows the project says about the SFZ files of a block (see <see cref="SongFacts.SfzOffsets"/>).</param>
    public static SongMigrationPlan Plan(string text, SpecData spec, IReadOnlyList<UpgradeStep>? steps = null, IReadOnlyList<ComponentDefinition>? components = null, int? to = null,
        Func<string, int, int>? setShift = null, Func<BlockNode, bool>? newSound = null, SequenceAnswers? sequenceBends = null,
        Func<BlockNode, bool?>? sfzOffsets = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        int target = to ?? AmpleVersions.Current;
        if (!AmpleVersions.IsKnown(target)) throw new ArgumentOutOfRangeException(nameof(to), target, "not a version this AMPLE knows");
        if (ModuleDefinition.Is(text)) throw new InvalidOperationException(ModuleRefusal);
        using Inner inside = Inner.Enter();
        ParseOptions context = Context(components, setShift, sequenceBends, sfzOffsets);
        string normal = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        // the steps write the lines of a block: a block on one line goes in over several lines, and stays on its line when no step changes it
        if (SpreadText.Of(normal, spec) is { } spread)
        {
            SongMigrationPlan several;
            try
            {
                several = Plan(spread.Text, spec, steps, components, to, setShift, newSound, sequenceBends, sfzOffsets);
            }
            catch (CommentInValue at)
            {
                throw at.On(spread.WrittenLine(at.Line));
            }

            string back = spread.Back(several.Text);
            return several with { Text = back, Changes = Diff(normal, back) };
        }

        AmpleDocument doc = Parser.Parse(normal, spec, context);
        RefuseUnknownVersion(doc);
        int from = AmpleVersions.Of(doc.Project);
        List<UpgradeStep> applied = [.. (steps ?? AmpleVersions.Steps).Where(s => s.From >= from && s.From < target).OrderBy(s => s.From)];
        Migrated song = Migrate(doc, normal, from, target, applied, spec, context, newSound, quietFolders: false);
        if (applied.Count > 0) Verify(doc, song, spec, context, from);
        return new SongMigrationPlan(from, Math.Max(from, target), applied, song.Text, Diff(normal, song.Text)) { Choices = song.Choices };
    }

    // what the options of a parse say about the meaning of the song, for the parses of a migration (ParseOptions.ForMigration)
    private static ParseOptions Context(IReadOnlyList<ComponentDefinition>? components, Func<string, int, int>? setShift, SequenceAnswers? sequenceBends,
        Func<BlockNode, bool?>? sfzOffsets) =>
        new ParseOptions { Components = components, SetShift = setShift, SequenceBends = sequenceBends, SfzOffsets = sfzOffsets }.ForMigration();

    // a migrated song: its text, the song the steps were written into (Converted, read as Read), the choices, and the old words written into its own components
    private sealed record Migrated(string Text, string Converted, AmpleDocument Read, List<SoundChoice> Choices, IReadOnlySet<ComponentWord> Words)
    {
        /// <summary>Gets a value indicating whether the steps changed a line below the composition line: some blocks read differently (a conversion alone is no other reading).</summary>
        public bool Reads { get; init; }
    }

    // the one migration of a song, for every entry point: `ample migrate`, the dialog, the quick fix of the parser and its check. doc is normal as parsed with context
    // (or with the options of the host it was made from)
    private static Migrated Migrate(AmpleDocument doc, string normal, int from, int target, List<UpgradeStep> applied, SpecData spec, ParseOptions context,
        Func<BlockNode, bool>? newSound, bool quietFolders)
    {
        (string converted, AmpleDocument read) = Converted(doc, normal, spec, context, from, target);
        string text = converted;
        List<SoundChoice> choices = [];
        HashSet<ComponentWord> words = [];
        if (applied.Count > 0 || from < Statements.BraceEndsFrom)
        {
            SongFacts facts = SongFacts.Of(read) with
            {
                SetShift = context.SetShift,
                SequenceBends = context.SequenceBends,
                SfzOffsets = context.SfzOffsets,
                WritesText = true,
                QuietFolders = quietFolders,
            };
            choices = Choices(read.Blocks, from, applied, facts, newSound);
            HashSet<string> takenNew = [.. choices.Where(c => c.NewSound).Select(c => c.Block)];
            text = WriteComponents(converted, read, from, applied, spec, context, words);   // first: it moves no line
            text = Write(text, read.Blocks, from, applied, facts with { NewSound = newSound is null ? null : b => takenNew.Contains(b.Name) }, spec);
            text = RenameReserved(text, spec, from, context);   // last: it parses the text again
        }

        bool reads = Audible(converted.Split('\n'), text.Split('\n'), -1);
        // from ample 4 a backslash in a text takes the next character in every reader: what the old reading left out is written out, so the song reads the same
        if (from < AmpleVersions.QuoteRuleFrom && target >= AmpleVersions.QuoteRuleFrom) text = QuoteMigration.Rewrite(text);
        text = Stamp(text, Math.Max(from, target));
        if (from < AmpleVersions.FloatAllFrom && target >= AmpleVersions.FloatAllFrom) text = KeepThreeReading(text, NeedsPluginsOff(doc.Features, doc.Blocks));
        return new Migrated(text, converted, read, choices, words) { Reads = reads };
    }

    // whether the lines differ, but for the one at line. A migration that only adds math lines (#2515: the platform's maths and the engine's differ in the last bit, which
    // nobody hears) is no change of sound to tell about
    private static bool Audible(IReadOnlyList<string> was, IReadOnlyList<string> now, int line)
    {
        IReadOnlyList<string> heard = was.Any(IsMathLine) ? now : [.. now.Where(l => !IsMathLine(l))];
        return heard.Count != was.Count || Enumerable.Range(0, was.Count).Any(i => i != line && heard[i] != was[i]);
    }

    // the song text the steps are written into: a pre-release spelling converted, the variants block removed (ample 4), a caught fail written as a require (ample 4).
    // The song is parsed again only where it holds such a form
    private static (string Text, AmpleDocument Read) Converted(AmpleDocument doc, string normal, SpecData spec, ParseOptions context, int from, int target)
    {
        string converted = ConvertPreRelease(doc, normal, spec, context);
        AmpleDocument read = ReferenceEquals(converted, normal) || converted == normal ? doc : Parser.Parse(converted, spec, context);
        // ample 4 has no variants block (it built nothing): what read its pick reads what fed it, the same sound (VariantsBlockRemoval)
        if (from < VariantsGoneFrom && target >= VariantsGoneFrom && read.Blocks.Any(b => b.Type == VariantsType))
        {
            converted = VariantsBlockRemoval.RemoveVariantsBlocks(converted).Text;
            AmpleDocument without = Parser.Parse(converted, spec, context);
            RefuseNewErrors(read, without, spec, context, b => b.Type == VariantsType);   // a link that nothing feeds, a spelling the removal does not know
            read = without;
        }

        // from ample 4 a fail is not caught in the process of an audio component: a caught one is written as a require (the same sound)
        if (from < AmpleVersions.FailUncaughtFrom && target >= AmpleVersions.FailUncaughtFrom && read.Components.Count > 0)
        {
            string required = FailMigration.Rewrite(converted, spec);
            if (required != converted) (converted, read) = (required, Parser.Parse(required, spec, context));
        }

        return (converted, read);
    }

    private const string VariantsType = "variants";

    /// <summary>
    /// The text change of every sound choice of the migration of <paramref name="text"/>, per block and for both choices: each step is migrated alone, once keeping the
    /// old sound and once with the new sound, and the changed lines inside the block are kept.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="components">The components the song imports (see <see cref="Plan"/>).</param>
    /// <param name="setShift">What a host that knows the project says about a set value (see <see cref="Plan"/>).</param>
    /// <param name="sequenceBends">What a host that knows the project says about the notes of a sequencer (see <see cref="SongFacts.SequenceBends"/>).</param>
    /// <param name="sfzOffsets">What a host that knows the project says about the SFZ files of a block (see <see cref="SongFacts.SfzOffsets"/>).</param>
    /// <returns>One entry per block and sound choice; none when no block meets a sound choice.</returns>
    public static IReadOnlyList<ChoiceDiff> ChoiceDiffs(string text, SpecData spec, IReadOnlyList<ComponentDefinition>? components = null, Func<string, int, int>? setShift = null,
        SequenceAnswers? sequenceBends = null, Func<BlockNode, bool?>? sfzOffsets = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        SongMigrationPlan whole = Plan(text, spec, null, components, null, setShift, sequenceBends: sequenceBends, sfzOffsets: sfzOffsets);
        if (whole.Choices.Count == 0) return [];
        string normal = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        normal = SpreadText.Of(normal, spec)?.Text ?? normal;
        using Inner inside = Inner.Enter();
        ParseOptions context = Context(components, setShift, sequenceBends, sfzOffsets);
        AmpleDocument doc = Parser.Parse(normal, spec, context);
        int from = AmpleVersions.Of(doc.Project);
        // the steps are applied as Plan applies them, to the same blocks, in their order: a step reads the block as the steps before it left it. What a choice does to a block
        // is the difference between the block with the whole run and the block with the run without that step (the other steps as they are), so two steps on one block, and
        // a step that depends on an earlier one, show true. The lines are those Write writes (a value on its own line, a parameter after the header); the line numbers are
        // those of the text the steps are written into (the song as it is, unless a pre-release spelling, a variants block or a caught fail is converted first)
        (string converted, AmpleDocument read) = Converted(doc, normal, spec, context, from, whole.To);
        SongFacts facts = SongFacts.Of(read) with { SetShift = setShift, SequenceBends = sequenceBends, SfzOffsets = sfzOffsets, WritesText = true };
        List<string> lines = [.. converted.Split('\n')];
        IReadOnlyList<UpgradeStep> applied = whole.Steps;
        List<ChoiceDiff> diffs = [];
        foreach (IGrouping<UpgradeStep, SoundChoice> group in whole.Choices.GroupBy(c => c.Step))
        {
            // the new sound: the step does not write its word, and writes the text of its new sound when it has one
            UpgradeStep newSound = group.Key with { Choice = false, Song = group.Key.NewSoundSong, Block = group.Key.NewSoundBlock ?? (b => b), NewSoundBlock = null };
            List<UpgradeStep> without = [.. applied.Where(s => s != group.Key)], taken = [.. applied.Select(s => s == group.Key ? newSound : s)];
            foreach (SoundChoice choice in group)
            {
                if (read.Blocks.FirstOrDefault(b => b.Name == choice.Block) is not { } block) continue;
                BlockNode other = AmpleVersions.UpgradeBlock(block, from, without, facts);
                spec.Templates.TryGetValue(block.Type, out TemplateSpec? template);
                diffs.Add(new ChoiceDiff(choice.Block, group.Key, StepLines(block, lines, other, AmpleVersions.UpgradeBlock(block, from, applied, facts), template),
                    StepLines(block, lines, other, AmpleVersions.UpgradeBlock(block, from, taken, facts), template)));
            }
        }

        return diffs;
    }

    // the lines a step changes in a block: what the block with the step has over the block without it, as Write writes it (an added parameter on a line after the header, a
    // changed value on its own line)
    private static List<LineChange> StepLines(BlockNode block, List<string> lines, BlockNode without, BlockNode with, TemplateSpec? template)
    {
        List<LineChange> changes = [];
        Dictionary<int, string> now = [];   // a line can hold several changes: it is shown once, with all of them
        void Show(int row, string written)
        {
            now[row] = written;
            changes.RemoveAll(c => c.Kind == LineChangeKind.Changed && c.Line == row + 1);
            if (written != lines[row]) changes.Add(new LineChange(row + 1, lines[row], written) { Kind = LineChangeKind.Changed });
        }

        // the sections first, from the back: their options are found by their column, the block's own by their name
        HashSet<(Parameter, string)> others = [.. SectionChanges(block, without)];   // of the other steps: they are shown at those
        foreach ((Parameter old, string value) in SectionChanges(block, with).Where(c => !others.Contains(c) && c.Old.Line >= 0 && c.Old.Line < lines.Count))
        {
            if (WithOption(now.GetValueOrDefault(old.Line, lines[old.Line]), old, value) is { } written) Show(old.Line, written);
        }

        foreach (Parameter p in with.Parameters)
        {
            if (without.Parameters.FirstOrDefault(o => o.Name == p.Name) is { } same && string.Equals(same.Value, p.Value, StringComparison.Ordinal)) continue;
            Parameter? old = block.Parameters.FirstOrDefault(o => o.Name == p.Name);
            if (old is null)
            {
                changes.Add(new LineChange(block.Line + 2, string.Empty, IndentOf(block, lines) + p.Name + " " + p.Value) { Kind = LineChangeKind.Added });
                continue;
            }

            if (old.Line < 0 || old.Line >= lines.Count || old.EndLine != old.Line) continue;
            string line = now.GetValueOrDefault(old.Line, lines[old.Line]);
            (int Start, int End)? name = NameAt(line, p.Name, template);
            int at = name is null ? -1 : line.IndexOf(old.Value, name.Value.End, StringComparison.Ordinal);
            if (name is null || at < 0) continue;
            Show(old.Line, line[..name.Value.Start] + p.Name + line[name.Value.End..at] + p.Value + line[(at + old.Value.Length)..]);
        }

        return changes;
    }

    // the options in the sections of a block that a step changed, from the end of the song back, so the column of each still holds when it is written
    internal static IEnumerable<(Parameter Old, string Value)> SectionChanges(BlockNode was, BlockNode now)
    {
        if (ReferenceEquals(was.Sections, now.Sections)) return [];
        List<Parameter> before = Options(was), after = Options(now);
        // the options are paired by their place: a step may give one another value, never add, remove or move one
        if (!before.Select(p => (p.Name, p.Line)).SequenceEqual(after.Select(p => (p.Name, p.Line))))
        {
            throw new InvalidOperationException($"An upgrade step may not add, remove or move an option in a section of \"{was.Name}\".");
        }

        static List<Parameter> Options(BlockNode b) => [.. b.Sections.SelectMany(s => s.All().Prepend(s)).SelectMany(s => s.Parameters)];
        return before.Zip(after).Where(p => p.First.Value != p.Second.Value).Select(p => (p.First, p.Second.Value))
            .OrderByDescending(p => p.First.Line).ThenByDescending(p => p.First.ValueColumn);
    }

    // a line with another value for an option of a section on it, or null when the option is not found there
    private static string? WithOption(string line, Parameter old, string value)
    {
        int at = old.ValueColumn;
        if (at + old.Source.Length > line.Length || string.CompareOrdinal(line, at, old.Source, 0, old.Source.Length) != 0) return null;
        return line[..at] + value + line[(at + old.Source.Length)..];
    }

    /// <summary>The first version without the variants block: the migration to it deletes the block (<see cref="VariantsBlockRemoval"/>).</summary>
    public const int VariantsGoneFrom = 4;

    // the blocks each sound choice reaches (the step would write its old word), and whether the author takes the new sound there
    private static List<SoundChoice> Choices(IReadOnlyList<BlockNode> blocks, int from, IReadOnlyList<UpgradeStep> applied, SongFacts facts, Func<BlockNode, bool>? newSound)
    {
        List<SoundChoice> list = [];
        BlockNode newView(BlockNode b) => applied.Where(s => s.Choice && s.NewSoundBlock is not null && s.AppliesTo(b.Type)).Aggregate(b, (now, s) => s.NewSoundBlock!(now));
        foreach (UpgradeStep step in applied.Where(s => s.Choice))
        {
            foreach (BlockNode block in blocks)
            {
                if (AmpleVersions.OfBlock(block, from) > step.From) continue;
                // the old sound writes a word where the block reads differently; the new sound of another step (a spaced curve is a curve) can make this step matter too
                BlockNode seen = step.NewSoundBlock is null ? newView(block) : block;
                if (ReferenceEquals(AmpleVersions.UpgradeBlock(block, step.From, [step], facts), block) && ReferenceEquals(AmpleVersions.UpgradeBlock(seen, step.From, [step], facts), seen)) continue;
                list.Add(new SoundChoice(block.Name, step, newSound?.Invoke(block) == true) { Question = step.Question?.Invoke(block, facts) ?? string.Empty });
            }
        }

        return list;
    }

    // the old song with a block or section named default renamed as the migration renames it (only where the name is no part of the sound: RefuseNewSeed), so the two read alike
    private static (string Text, AmpleDocument Doc) Renamed(AmpleDocument doc, string text, SpecData spec, int from, ParseOptions context)
    {
        string renamed = RenameReserved(text, spec, from, context);
        return renamed == text ? (text, doc) : (renamed, Parser.Parse(renamed, spec, context));
    }

    // a version this AMPLE does not know (AMP1119) is never moved: a newer song would be stamped down to the current version
    private static void RefuseUnknownVersion(AmpleDocument doc)
    {
        if (doc.Diagnostics.FirstOrDefault(d => d.Code == "AMP1119") is { } unknown)
        {
            throw new InvalidOperationException($"Not migrated: {unknown.Message}");
        }
    }

    // the migrated text must parse without a new error and read as the build reads the old song (AmpleVersions.ForBuild): the song line, settings and uses,
    // every block in the same order with its flags, parts, parameters, links and sections; anything else is refused
    // a block whose author took the new sound of a sound choice reads without the old word that step adds (and only that differs)
    private static void Verify(AmpleDocument doc, Migrated song, SpecData spec, ParseOptions context, int from)
    {
        (string beforeText, AmpleDocument before) = Renamed(song.Read, song.Converted, spec, from, context);
        AmpleDocument after = Parser.Parse(song.Text, spec, context);
        if (after.Project is { Ample: null }) throw new InvalidOperationException("Not migrated: the version cannot be written into the composition line; write the line in full first.");
        RefuseNewErrors(before, after, spec, context);
        // a conversion may show an error that the song did not have; the variants block is looked at on its own (Converted)
        if (!ReferenceEquals(doc, song.Read) && doc.Blocks.All(b => b.Type != VariantsType)) RefuseNewErrors(doc, song.Read, spec, context);
        SameReading(before, after, spec, context, song.Choices);
        VerifyComponents(before, beforeText, after, song.Text, spec, context, song.Words);
    }

    // an error of the migrated song that the old one does not have at the same place refuses the migration. An error the song had stays allowed, also on another line:
    // the place is the block (or component) and the setting or link, not the line. gone: blocks that were removed, whose errors move to what read them
    private static void RefuseNewErrors(AmpleDocument before, AmpleDocument after, SpecData spec, ParseOptions context, Func<BlockNode, bool>? gone = null)
    {
        List<(string Code, string Place, string Message)> known = [.. Errors(before, spec, context).Select(d => (d.Code, Place(before, d.Line - 1), d.Message))];
        HashSet<string> removed = gone is null ? [] : [.. before.Blocks.Where(gone).Select(b => BlockPlace(b))];
        foreach (Diagnostic added in Errors(after, spec, context))
        {
            string place = Place(after, added.Line - 1);
            int same = known.FindIndex(k => k.Code == added.Code && k.Place == place);
            if (same < 0) same = known.FindIndex(k => k.Code == added.Code && k.Message == added.Message && removed.Any(r => k.Place.StartsWith(r, StringComparison.Ordinal)));
            if (same < 0) throw new InvalidOperationException($"Not migrated: the migrated song would have the error {added.Code} on line {added.Line}: {added.Message}");
            known.RemoveAt(same);
        }
    }

    // the errors as the check directives and strict of the song make them: the same on both sides, whichever parse made the document (they are left to this: ForMigration)
    private static IEnumerable<Diagnostic> Errors(AmpleDocument doc, SpecData spec, ParseOptions context) =>
        CheckDirectives.Apply(doc.Diagnostics, doc.Text, doc.Project?.Strict ?? context.ProjectStrict, doc.Spec ?? spec, doc.Lint).Where(d => d.Severity == Severity.Error);

    private static string BlockPlace(BlockNode b) => $"block {b.Name}\n";

    // what a 0-based line belongs to: its block and the settings or links on it, a component, or the song
    private static string Place(AmpleDocument doc, int line)
    {
        // a block that is never closed ends where the next one starts
        if (doc.Blocks.LastOrDefault(b => b.Line <= line) is { } block && (block.CloseLine < 0 || line <= block.CloseLine))
        {
            IEnumerable<string> settings = block.Parameters.Where(p => p.Line <= line && line <= p.EndLine).Select(p => p.Name);
            IEnumerable<string> links = block.Froms.Where(f => f.Line == line).Select(f => "-> " + f.Input);
            IEnumerable<string> sections = block.Sections.SelectMany(s => s.All().Prepend(s))
                .SelectMany(s => s.Parameters.Where(p => p.Line <= line && line <= p.EndLine).Select(p => s.Path + "." + p.Name));
            return BlockPlace(block) + string.Join(' ', settings.Concat(links).Concat(sections).Order(StringComparer.Ordinal));
        }

        return doc.Components.FirstOrDefault(c => c.StartLine <= line && line <= c.EndLine) is { } component ? $"component {component.Name} {component.Version}" : "the song";
    }

    private static void SameReading(AmpleDocument before, AmpleDocument after, SpecData spec, ParseOptions context, IReadOnlyList<SoundChoice> choices)
    {
        // the old song as the migration writes it: a block whose author took the new sound is carried by the steps in their order with the new sound (no old word,
        // and the text a step rewrites for it), so a step reads the block as the earlier steps left it, as the writer does
        HashSet<string> names = [.. choices.Where(c => c.NewSound).Select(c => c.Block)];
        Func<BlockNode, bool>? takesNew = names.Count == 0 ? null : b => names.Contains(b.Name);
        List<(string Where, string Line)> want = Reading(AmpleVersions.ForBuild(before, null, context.SetShift, takesNew, context.SequenceBends, context.SfzOffsets, asWritten: true), spec),
            // as written too: a song that goes to an older version than the current one gets the later words only where they are heard, on both sides
            got = Reading(AmpleVersions.ForBuild(after, null, context.SetShift, sequenceBends: context.SequenceBends, sfzOffsets: context.SfzOffsets, asWritten: true));
        for (int i = 0; i < Math.Max(want.Count, got.Count); i++)
        {
            if (i < want.Count && i < got.Count && want[i] == got[i]) continue;
            string where = i < got.Count ? got[i].Where : want[i].Where;   // the place in the migrated song
            string was = i < want.Count ? want[i].Line : "nothing", now = i < got.Count ? got[i].Line : "nothing";
            throw new InvalidOperationException($"Not migrated: {where} reads {now} instead of {was} after the migration; the song is left as it is.");
        }
    }

    // what the build reads from a song, one line per item, with the place it belongs to (the song or a block); with spec, a number with a unit its
    // parameter does not take reads as the number the build plays (UnitValues.Played: the old song of a migration)
    private static List<(string Where, string Line)> Reading(AmpleDocument d, SpecData? spec = null)
    {
        List<(string, string)> lines = [];
        ProjectInfo? p = d.Project;
        lines.Add(("the song", $"tempo {p?.Tempo}, seed {p?.MasterSeed}, meter {p?.MeterNumerator}/{p?.MeterDenominator}"));
        if (p?.Timeline is { Entries.Count: > 0 } timeline) lines.Add(("the song", $"timeline {timeline}"));
        foreach (KeyValuePair<string, bool> f in d.Features.Where(k => k.Key != "plugins").OrderBy(k => k.Key, StringComparer.Ordinal)) lines.Add(("the song", $"feature {f.Key} {f.Value}"));
        // the plugins switch changes what is heard only when the song has plugin blocks (the same rule as NeedsPluginsOff)
        string plugins = HasPluginBlocks(d.Blocks) ? $"plugins {AmpleVersions.PluginsOn(d)}, " : string.Empty;
        lines.Add(("the song", $"{plugins}takes float {p?.FloatTakes} all {p?.FloatAll}"));
        foreach (KeyValuePair<string, string> s in d.Settings.OrderBy(k => k.Key, StringComparer.Ordinal)) lines.Add(("the song", $"setting {s.Key} {s.Value.Trim()}"));
        foreach (UseNode u in d.Uses)
        {
            string where = $"use \"{u.Instance}\"";
            lines.Add((where, $"use {u.Module} {u.Version}"));
            foreach (Parameter x in Named(u.Parameters)) lines.Add((where, $"{x.Name} {Value(x)}"));
            foreach (FromLine f in u.Froms) lines.Add((where, From(f)));
        }

        foreach (BlockNode b in d.Blocks) lines.AddRange(BlockReading(b, spec));
        return lines;
    }

    // what the build reads from one block
    private static List<(string Where, string Line)> BlockReading(BlockNode b, SpecData? spec = null)
    {
        List<(string, string)> lines = [];
        string where = $"block \"{b.Name}\"";
        lines.Add((where, $"{b.Type} {b.Name} {b.Version}{(b.Skipped ? " skipped" : string.Empty)} {string.Join(' ', b.Flags)} {b.Freeze}".TrimEnd()));
        foreach (Part part in b.Parts) lines.Add((where, $"part at {part.At} for {part.Length} {part.Name} {part.Auto}".TrimEnd()));
        TemplateSpec? template = null;
        spec?.Templates.TryGetValue(b.Type, out template);
        foreach (Parameter x in Named(b.Parameters))
        {
            string? played = template is null ? null : PlayedNumber(template, x);
            lines.Add((where, $"{x.Name} {played ?? Value(x)}"));
        }

        foreach (FromLine f in b.Froms) lines.Add((where, From(f)));
        foreach (SectionNode s in b.Sections.SelectMany(s => s.All().Prepend(s)))
        {
            lines.Add((where, $"section {s.Path} {s.Kind} {s.Label}".TrimEnd()));
            foreach (Parameter x in Named(s.Parameters)) lines.Add((where, $"{s.Path}.{x.Name} {Value(x)}"));
        }

        return lines;
    }

    // the number the build played for a flat parameter written with a unit it does not take or with text after the number (UnitValues.Played);
    // null for anything else, also for a value that goes on with another setting (AMP2110 says that). An option of a section is not rewritten: the
    // readers of sections differ (drum-voice refuses such a value at build), so the migration stops at AMP2113 or AMP2114 and names the line
    // A comment at the end of the line is no text after the number: the number is read before it and the comment stays as written.
    private static string? PlayedNumber(TemplateSpec template, Parameter p)
    {
        string code = Comments.WithoutTrailing(p.Value);
        if (!template.ParameterSpecs.TryGetValue(p.Name, out TemplateParameterSpec? spec) || OneSettingRule.Split(code.Trim(), template.Parameters.Keys.ToList()) is not null)
        {
            return null;
        }

        return UnitValues.Played(code, spec) is { } played ? played + p.Value[code.Length..] : null;
    }

    // the parameters by name: where a line stands changes nothing the build reads (a step adds its line after the header)
    private static IEnumerable<Parameter> Named(IEnumerable<Parameter> ps) => ps.OrderBy(p => p.Name, StringComparer.Ordinal);

    // a value as the build reads it: an ample 1 block keeps the quotes that only group words, and the build takes them off (Statements.Unquoted)
    // the notes of a clip with a note over its bar line are compared as they are written: an older version refuses that text (AMP2012), so there is no old sound, and the tied pieces are
    // only how ample 4 reads it. Tied pieces that an older song wrote itself are another text, since not every reader joins them
    private static string Value(Parameter x) => Statements.Unquoted(x with { Value = (x.Untied ?? x.Value).Trim() }).Value;

    private static string From(FromLine f) => $"from {f.Block}.{f.Output} -> {f.Input}{(f.Disabled ? " off" : string.Empty)}";

    /// <summary>
    /// Writes what the upgrade steps change in the blocks into the text: a changed value replaces the old one on its own line, an added parameter gets a line of its own
    /// right after the header of its block. Lines are only added, never moved or removed, and the composition line is left as it is (<see cref="Stamp(string)"/> writes the version).
    /// </summary>
    /// <param name="text">The song, with LF line ends.</param>
    /// <param name="blocks">The blocks of <paramref name="text"/> as the parser read them.</param>
    /// <param name="from">The version the song is written for.</param>
    /// <param name="steps">The steps to run (the registered ones from <paramref name="from"/> when null).</param>
    /// <returns>The text; the same text when no block changes.</returns>
    /// <param name="song">The facts of the song (a step then writes its word only where the sound would differ); the facts of <paramref name="blocks"/> in 4/4 when null.</param>
    public static string WriteSteps(string text, IReadOnlyList<BlockNode> blocks, int from, IReadOnlyList<UpgradeStep>? steps = null, SongFacts? song = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(blocks);
        return Write(text, blocks, from, steps ?? [.. AmpleVersions.Steps.Where(s => s.From >= from).OrderBy(s => s.From)], song, null);
    }

    // the one writer of a migration: the block steps and, with spec for a song before ample 2, the text changes of WriteStatements, in one pass over the lines the
    // parser read, so a value that both change (a pattern with a ";" whose grid the drum step rewrites) is written once, in its ample 2 form
    private static string Write(string text, IReadOnlyList<BlockNode> blocks, int from, IReadOnlyList<UpgradeStep> run, SongFacts? song, SpecData? spec)
    {
        bool statements = spec is not null && from < Statements.BraceEndsFrom;
        if (run.Count == 0 && !statements) return text;
        List<string> lines = [.. text.Split('\n')];
        List<(int After, string Line)> added = [];
        bool changed = false;
        SongFacts facts = (song ?? SongFacts.Of(null, blocks)) with { WritesText = true };
        foreach (BlockNode block in blocks)
        {
            if (block.Line < 0 || block.Line >= lines.Count) continue;
            TemplateSpec? template = null;
            spec?.Templates.TryGetValue(block.Type, out template);
            if (statements)
            {
                foreach (SectionNode section in block.Sections) changed |= CommentAfter(lines, section, from, name => Statements.IsProse(template, name));
            }

            BlockNode next = run.Count > 0 ? AmpleVersions.UpgradeBlock(block, from, run, facts) : block;
            if (block.Parameters.Any(o => next.Parameters.All(p => p.Name != o.Name))) throw new InvalidOperationException("An upgrade step may not remove a parameter.");
            // the sections before the block's own lines: an option of a section is found by its column, which a new value before it on the same line would move
            foreach ((Parameter old, string value) in SectionChanges(block, next))
            {
                lines[old.Line] = WithOption(lines[old.Line], old, value)
                    ?? throw new InvalidOperationException($"The value of {old.Name} in a section of \"{block.Name}\" was not found on its line.");
                changed = true;
            }

            foreach (Parameter p in next.Parameters)
            {
                Parameter? old = block.Parameters.FirstOrDefault(o => o.Name == p.Name);
                // a unit the parameter does not take (AMP2113 in ample 2) or text after the number (AMP2114): the number the build played,
                // without the unit and cut to the range
                string value = statements && template is not null && PlayedNumber(template, p) is { } played ? played : p.Value;
                string? quoted = statements ? Ample2Form(template, p.Name, value) : null;
                if (old is null)
                {
                    // Plan gives the steps a text without blocks on one line; this guard keeps a new line from landing after a closing brace when a host
                    // writes the steps itself. A block left open at the end of the song (CloseLine -1, AMP1101) takes it
                    if (block.CloseLine >= 0 && block.CloseLine <= block.Line)
                    {
                        throw new InvalidOperationException($"\"{block.Name}\" is written on one line; write its parameters on lines of their own first.");
                    }

                    added.Add((block.Line, IndentOf(block, lines) + p.Name + " " + (quoted ?? value)));
                    continue;
                }

                bool stepped = !string.Equals(old.Value, value, StringComparison.Ordinal);
                if (!stepped && quoted is null) continue;
                if (old.Line < 0 || old.Line >= lines.Count || old.EndLine != old.Line)
                {
                    if (!stepped) continue;
                    if (quoted is not null || !WriteOverLines(lines, old, value))
                    {
                        string what = $"The value of {p.Name} in \"{block.Name}\" spans lines";
                        if (CommentIn(lines, old) is { } comment) throw new CommentInValue(what, comment.Text, comment.Line);
                        throw new InvalidOperationException(what + "; an upgrade step cannot rewrite it.");
                    }

                    changed = true;
                    continue;
                }

                // the name as written: the parameter's own, or another name for it that reads the value as written (sync for rate); a changed value is written under its own name
                string line = lines[old.Line];
                (int Start, int End)? name = NameAt(line, p.Name, template);
                int at = name is null ? -1 : line.IndexOf(old.Value, name.Value.End, StringComparison.Ordinal);
                if (name is null || at < 0)
                {
                    if (!stepped) continue;
                    throw new InvalidOperationException(name is null
                        ? $"{p.Name} of \"{block.Name}\" is written under another name; write it as {p.Name} first."
                        : $"The value of {p.Name} in \"{block.Name}\" was not found on its line.");
                }

                string written = stepped ? p.Name : line[name.Value.Start..name.Value.End];
                lines[old.Line] = line[..name.Value.Start] + written + line[name.Value.End..at] + (quoted ?? value) + line[(at + old.Value.Length)..];
                changed = true;
            }

        }

        foreach ((int after, string line) in added.OrderByDescending(a => a.After))
        {
            lines.Insert(after + 1, line);
            changed = true;
        }

        return changed ? string.Join('\n', lines) : text;
    }

    // a value over several lines (a pipeline) is the text of the song as it stands there, from its first column to the end of its last line, with the comments in it. So each line of
    // the new value takes the place of its own line; false when the value is not that text, or when the new one has another number of lines
    private static bool WriteOverLines(List<string> lines, Parameter old, string value)
    {
        string[] now = value.Split('\n');
        if (old.ValueColumn < 0 || old.Line < 0 || old.EndLine >= lines.Count || now.Length != old.EndLine - old.Line + 1 || old.ValueColumn > lines[old.Line].Length) return false;
        string head = lines[old.Line][..old.ValueColumn];
        if (head + old.Value != string.Join('\n', lines.Skip(old.Line).Take(now.Length))) return false;
        for (int i = 0; i < now.Length; i++) lines[old.Line + i] = i == 0 ? head + now[0] : now[i];
        return true;
    }

    // the first comment the parser takes out of a value over several lines before it reads it: a block comment, or a comment behind a line that ends in a brace
    private static (string Text, int Line)? CommentIn(List<string> lines, Parameter value)
    {
        List<(int Line, int Start, int Length)> pieces = [];
        string[] code = Comments.BlankBlocks(string.Join('\n', lines), out _, pieces).Split('\n'), read = Comments.BlankTrailingOnBraceLines(code);
        for (int i = value.Line; i <= value.EndLine && i < lines.Count; i++)
        {
            foreach ((int line, int start, int length) in pieces.Where(p => p.Line == i)) return (lines[line].Substring(start, length).Trim(), line);
            if (read[i] != code[i]) return (lines[i][read[i].TrimEnd().Length..].Trim(), i);
        }

        return null;
    }

    // a value that cannot be written because of a comment in it: the line is one of the text the steps work on, which On sets back to the text of the person
    private sealed class CommentInValue(string what, string comment, int line)
        : InvalidOperationException($"{what} and has the comment \"{comment}\" on line {line + 1}; an upgrade step cannot rewrite it. Take that comment out, then migrate.")
    {
        public int Line => line;

        public CommentInValue On(int written) => new(what, comment, written);
    }

    /// <summary>Why a module file is not migrated: the words of a step hang on the meter and the tempo of the song that uses it, which the file does not say.</summary>
    public const string ModuleRefusal = "This is a module file and it is not migrated: it keeps its sound by its own \"ample N\" line, "
        + "and a song that uses it can go to a newer ample without it.";

    // where a parameter's name stands on its line: the first whole word that is the name, or another name for it that keeps the value as written
    private static (int Start, int End)? NameAt(string line, string name, TemplateSpec? template)
    {
        IEnumerable<string> names = template?.ParameterSpecs.GetValueOrDefault(name)?.Aliases is { } aliases
            ? [name, .. aliases.Where(a => a.Convert is null).Select(a => a.Name)]
            : [name];
        foreach (string n in names)
        {
            for (int i = line.IndexOf(n, StringComparison.Ordinal); i >= 0; i = line.IndexOf(n, i + n.Length, StringComparison.Ordinal))
            {
                int end = i + n.Length;
                bool before = i == 0 || char.IsWhiteSpace(line[i - 1]) || line[i - 1] is '{' or ';';
                if (before && end < line.Length && char.IsWhiteSpace(line[end])) return (i, end);
            }
        }

        return null;
    }

    /// <summary>
    /// The offer to migrate a song that is older than the current version, as a quick fix: the steps written into the text and the version stamped, from the blocks the parser
    /// already read. Null when the song is current, and when the migrated song would not read as the build reads the old one (the check of `ample migrate`, one more parse).
    /// The fix is marked risky when it spans more than the composition line, so "Fix all" leaves it out (it would overlap the other fixes); it does not change the sound.
    /// </summary>
    /// <param name="lines">The lines of the song as written.</param>
    /// <param name="project">The composition line.</param>
    /// <param name="blocks">The blocks the parser read.</param>
    /// <param name="spec">The language data, for the text changes of <see cref="WriteStatements"/> and the check (null: only the block steps, not checked).</param>
    /// <param name="read">The song as the parser read it (its blocks, settings and errors), so the check does not parse it again (null: parsed here).</param>
    /// <param name="setShift">What a host that knows the project says about a set value (see <see cref="SongFacts.SetShift"/>).</param>
    /// <param name="quietFolders">Leaves the project folders out of the tuning step (to see whether the song has another audible change).</param>
    /// <param name="sequenceBends">What a host that knows the project says about the notes of a sequencer (see <see cref="SongFacts.SequenceBends"/>).</param>
    /// <param name="sfzOffsets">What a host that knows the project says about the SFZ files of a block (see <see cref="SongFacts.SfzOffsets"/>).</param>
    public static Fix? MigrateFix(IReadOnlyList<string> lines, ProjectInfo project, IReadOnlyList<BlockNode> blocks, SpecData? spec = null, AmpleDocument? read = null,
        Func<string, int, int>? setShift = null, bool quietFolders = false, SequenceAnswers? sequenceBends = null,
        Func<BlockNode, bool?>? sfzOffsets = null) =>
        MigrateFix(lines, project, blocks, spec, read, Context(read?.ImportedComponents, setShift, sequenceBends, sfzOffsets), quietFolders, verify: true, out _, out _);

    /// <summary>
    /// The migration fix of a song with its check (the check of <c>ample migrate</c>: one more parse, of the migrated song), for a host whose parses leave the
    /// check out (<see cref="ParseOptions.MigrationCheck"/>) and check the fix when it is chosen.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="options">The options of the host's parse of the song (its components, its project settings); the check of that parse is turned off here.</param>
    /// <returns>The fix, or null and why there is none.</returns>
    public static (Fix? Fix, string? Reason) CheckFix(string text, SpecData spec, ParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        ParseOptions context = (options ?? new ParseOptions()).ForMigration();   // a copy: the options stay the host's own
        AmpleDocument read;
        using (Inner.Enter()) read = Parser.Parse(text, spec, context);
        if (read.Project is not { } song) return (null, ModuleDefinition.Is(text) ? ModuleRefusal : "No composition line: nothing to migrate.");
        if (AmpleVersions.Of(song) >= AmpleVersions.Current) return (null, $"Already ample {AmpleVersions.Current}: nothing to migrate.");
        ParseWork.MigrationCheck();
        Fix? fix = MigrateFix(read.Lines, song, read.Blocks, spec, read, context, quietFolders: false, verify: true, out string? reason, out _);
        return fix is null ? (null, reason ?? "No migration for this text.") : (fix, null);
    }

    // context: the options of the parse that read the song, as a migration takes them (ParseOptions.ForMigration), so what is offered is what `ample migrate` writes for
    // the same project. verify: whether the migrated song is parsed and checked; without it the fix is marked Unchecked. reason: why there is no fix.
    // reads: whether blocks read differently in the current version, so the steps wrote more than the composition line
    internal static Fix? MigrateFix(IReadOnlyList<string> lines, ProjectInfo project, IReadOnlyList<BlockNode> blocks, SpecData? spec, AmpleDocument? read,
        ParseOptions context, bool quietFolders, bool verify, out string? reason, out bool reads)
    {
        reason = null;
        reads = false;
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(blocks);
        int from = AmpleVersions.Of(project);
        if (from >= AmpleVersions.Current) return null;
        using Inner inside = Inner.Enter();
        string text = string.Join('\n', lines);
        List<UpgradeStep> applied = [.. AmpleVersions.Steps.Where(s => s.From >= from).OrderBy(s => s.From)];
        string migrated;
        try
        {
            if (spec is null)
            {
                SongFacts facts = SongFacts.Of(project, blocks) with
                {
                    ReadsElsewhere = true,
                    SetShift = context.SetShift,
                    SequenceBends = context.SequenceBends,
                    SfzOffsets = context.SfzOffsets,
                    QuietFolders = quietFolders,
                };
                migrated = Stamp(Write(text, blocks, from, applied, facts, null));
                if (from < AmpleVersions.FloatAllFrom) migrated = KeepThreeReading(migrated, NeedsPluginsOff(read?.Features ?? new Dictionary<string, bool>(), blocks));
            }
            else
            {
                SpreadText? spread = SpreadText.Of(text, spec);   // as Plan does
                AmpleDocument doc = spread is null ? read ?? Parser.Parse(text, spec, context) : Parser.Parse(spread.Text, spec, context);
                RefuseUnknownVersion(doc);
                Migrated song;
                try
                {
                    song = Migrate(doc, spread?.Text ?? text, from, AmpleVersions.Current, applied, spec, context, null, quietFolders);
                }
                catch (CommentInValue at) when (spread is not null)
                {
                    throw at.On(spread.WrittenLine(at.Line));
                }

                // the check of `ample migrate`: the quick fix is offered only when the migrated song reads as the build reads the old one
                if (verify && !quietFolders) Verify(doc, song, spec, context, from);
                migrated = spread?.Back(song.Text) ?? song.Text;
                reads = song.Reads;
            }
        }
        catch (InvalidOperationException e)
        {
            reason = e.Message;
            return null;   // a value the steps cannot write back (it spans lines), or a song that would not read the same
        }

        bool marked = spec is not null && !quietFolders && !verify;
        string[] after = migrated.Split('\n');
        string label = $"Migrate to ample {AmpleVersions.Current}";
        if (after.Length == lines.Count && Enumerable.Range(0, lines.Count).All(i => i == project.Line || after[i] == lines[i]))
        {
            string line = lines[project.Line];
            return new Fix(label, "replace", after[project.Line], project.Line + 1, 1, CodePoints(line) + 1, false) { Unchecked = marked };
        }

        // from the composition line to the end: one replacement that the editors apply as it is
        // (or from the first change before it: a component may be declared above the composition line)
        int last = lines.Count - 1, first = Enumerable.Range(0, project.Line).FirstOrDefault(i => i >= after.Length || after[i] != lines[i], project.Line);
        string tail = string.Join('\n', after.Skip(first));
        bool risky = Audible(lines, after, project.Line);
        if (spec is null) reads = risky;
        return new Fix(label, "replace", tail, first + 1, 1, CodePoints(lines[last]) + 1, risky, last + 1) { Unchecked = marked };
    }

    // a line "math ample-legacy-v0.2.2" (when the song had one already, every change counts: the plain comparison above decides)
    private static bool IsMathLine(string line)
    {
        return line.AsSpan().Trim().SequenceEqual(MathLine);
    }

    private const string MathLine = "math " + MathReading.Legacy;

    /// <summary>
    /// Whether this thread is inside a migration: the parses it makes offer no migration of their own (nobody reads it, and it would migrate again without end).
    /// A parse is one call on one thread, and the word is put back when the migration ends, also when it throws.
    /// </summary>
    internal static bool Running => running;

    [ThreadStatic]
    private static bool running;

    private readonly struct Inner : IDisposable
    {
        private readonly bool before;

        private Inner(bool before) => this.before = before;

        public static Inner Enter()
        {
            Inner entered = new(running);
            running = true;
            return entered;
        }

        public void Dispose() => running = before;
    }

    private static int CodePoints(string s) => s.EnumerateRunes().Count();

    private static string IndentOf(BlockNode block, List<string> lines)
    {
        int first = block.Parameters.Where(p => p.Line > block.Line && p.Line < lines.Count).Select(p => p.Line).DefaultIfEmpty(-1).Min();
        string sample = first > 0 ? lines[first] : lines[block.Line];
        string indent = sample[..(sample.Length - sample.TrimStart().Length)];
        return first > 0 ? indent : indent + "  ";
    }

    /// <summary>
    /// The step 2 to 3 on the composition line: a song that says nothing about takes gets <c>takes 16</c>, one that says <c>takes float</c> gets the legacy word
    /// (<see cref="AmpleVersions.LegacyFloat"/>), and a song with plugin blocks that writes nothing about plugins gets <c>plugins off</c> in its features, so
    /// the song plays as it did; a song without plugin blocks gets nothing about plugins.
    /// </summary>
    /// <param name="text">The text with the new version stamped.</param>
    /// <param name="addPluginsOff">Whether to write <c>plugins off</c> (<see cref="NeedsPluginsOff"/>).</param>
    /// <returns>The text; unchanged when the composition line cannot be read.</returns>
    internal static string KeepThreeReading(string text, bool addPluginsOff)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0 || trimmed[0] == '#') continue;
            string code = Comments.WithoutTrailing(trimmed);   // a comment after the line stays
            if (CompositionLine.Read(code) is not { } parts) return text;
            string? takes = parts.Takes is null ? "16" : parts.Takes == "float" ? "float " + AmpleVersions.LegacyFloat : parts.Takes;
            string? features = parts.Features;
            if (addPluginsOff) features = string.IsNullOrWhiteSpace(features) ? "plugins off" : features.Trim() + " plugins off";
            string indent = lines[i][..(lines[i].Length - lines[i].TrimStart().Length)];
            lines[i] = indent + CompositionLine.Format(parts with { Takes = takes, Features = features }) + trimmed[code.Length..];
            break;
        }

        return string.Join('\n', lines);
    }

    /// <summary>Whether the step 2 to 3 writes <c>plugins off</c>: the song has a plugin block and says nothing about plugins (ample 2 had them off).</summary>
    /// <param name="features">The features the song writes.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>True when <c>plugins off</c> is to be written.</returns>
    internal static bool NeedsPluginsOff(IReadOnlyDictionary<string, bool> features, IEnumerable<BlockNode> blocks) =>
        !features.ContainsKey("plugins") && HasPluginBlocks(blocks);

    private static bool HasPluginBlocks(IEnumerable<BlockNode> blocks) => blocks.Any(b => b.Type is PluginSchema.BlockType or PluginSchema.EffectType);

    /// <summary>Writes the current version into the composition line (adds it, or replaces an older number); text without such a line is returned as it is.</summary>
    public static string Stamp(string text) => Stamp(text, AmpleVersions.Current);

    /// <summary>Whether a text has a composition line.</summary>
    internal static bool HasSongLine(string text) => text.Split('\n').Any(l => SongLine().IsMatch(l));

    /// <summary>Writes <paramref name="version"/> into the composition line (adds it, or replaces the number); text without such a line is returned as it is.</summary>
    public static string Stamp(string text, int version)
    {
        ArgumentNullException.ThrowIfNull(text);
        string current = version.ToString(CultureInfo.InvariantCulture);
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            Match m = SongLine().Match(lines[i]);
            if (!m.Success) continue;
            lines[i] = m.Groups["ample"].Success
                ? string.Concat(lines[i].AsSpan(0, m.Groups["ample"].Index), current, lines[i].AsSpan(m.Groups["ample"].Index + m.Groups["ample"].Length))
                : lines[i].Insert(m.Groups["brace"].Index + m.Groups["brace"].Length, $" ample {current} ");
            break;
        }

        return string.Join('\n', lines);
    }

    /// <summary>
    /// Converts the pre-release form into the v1 form, keeping the sound: the song line says <c>composition</c> instead of <c>project</c>, and a block header drops its class and number
    /// (<c>stable@1.1</c>, <c>live@0.4</c>, a bare <c>stable</c>). <c>pinned@...</c> stays. A component that asked for a version (<c>stable@^1.2</c>) keeps that request as <c>pinned@^1.2</c>.
    /// Text that is already in the v1 form comes back unchanged.
    /// </summary>
    /// <param name="text">The song, with LF line ends.</param>
    /// <param name="spec">The language data (which block types are built in).</param>
    /// <param name="components">The components the song imports (the host resolves them); with them the connections of component instances are seen and renamed too.</param>
    public static string ConvertPreRelease(string text, SpecData spec, IReadOnlyList<ComponentDefinition>? components = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        ParseOptions context = Context(components, null, null, null);
        return ConvertPreRelease(Parser.Parse(text, spec, context), text, spec, context);
    }

    private static string ConvertPreRelease(AmpleDocument doc, string text, SpecData spec, ParseOptions context)
    {
        string[] lines = text.Split('\n');
        foreach (BlockNode b in doc.Blocks)
        {
            if (b.Line < 0 || b.Line >= lines.Length) continue;
            Match m = OldHeader().Match(lines[b.Line]);
            if (!m.Success || m.Groups["class"].Value == "pinned") continue;
            bool builtIn = spec.Templates.TryGetValue(b.Type, out TemplateSpec? t) && !t.Component;
            string version = m.Groups["version"].Value;
            string keep = builtIn || version.Length == 0 ? string.Empty : " pinned@" + version;
            lines[b.Line] = string.Concat(m.Groups["head"].Value, keep, lines[b.Line].AsSpan(m.Length));
        }

        string converted = OldSongWord().Replace(string.Join('\n', lines), "composition", 1);
        // the ports are looked at with a parse of their own, so only when the text changed or a link is written with an internal name
        return converted == text && !doc.Blocks.Any(b => b.Froms.Any(f => IsOldPort(f.RawOutput) || IsOldPort(f.RawInput))) ? text : RenamePorts(converted, spec, context);
    }

    // the internal names a port can have (PortNames): in, out, mix, mixed, master, in3, render_in, region_in. More names than lint L010 finds do no harm
    private static bool IsOldPort(string written)
    {
        string name = written.Trim('"');
        return name is "out" or "mix" or "mixed" or "master" or "render_in" or "region_in" || name.StartsWith("in", StringComparison.Ordinal);
    }

    /// <summary>
    /// Renames the old internal port names of the connections (in, out, mix, in3, render_in) to the names of the streams they carry, one name per round,
    /// with the quick fix of lint L010 (which is off by default, so it is switched on for the check by a lint line that is not written). Public because the expanded text of modules and components goes through it too: the expanders write the internal names.
    /// </summary>
    public static string RenamePorts(string text, SpecData spec, IReadOnlyList<ComponentDefinition>? components = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        return RenamePorts(text, spec, Context(components, null, null, null));
    }

    private static string RenamePorts(string text, SpecData spec, ParseOptions context)
    {
        using Inner inside = Inner.Enter();
        const string Probe = "lint { L010 warning }";
        for (int round = 0; round < 500; round++)
        {
            List<string> lines = [.. text.Split('\n')];
            int song = lines.FindIndex(l => SongLine().IsMatch(l) || OldSongLine().IsMatch(l));
            int probeAt = song + 1;
            lines.Insert(probeAt, Probe);
            AmpleDocument doc = Parser.Parse(string.Join('\n', lines), spec, context);
            // one fix per line and round (a block reports its first old name only); the lines do not move, so all of them are applied together
            List<Fix> fixes = [.. doc.Diagnostics.Where(d => d.Code == "L010" && d.Fix is { Kind: "replace" } f && f.Line - 1 != probeAt).Select(d => d.Fix!).GroupBy(f => f.Line).Select(g => g.First())];
            bool changed = false;
            foreach (Fix fix in fixes.OrderByDescending(f => f.Line))
            {
                int at = fix.Line - 1;
                string line = lines[at];
                if (fix.Col < 1 || fix.EndCol < fix.Col || fix.EndCol - 1 > line.Length) continue;
                lines[at] = string.Concat(line.AsSpan(0, fix.Col - 1), fix.Text, line.AsSpan(fix.EndCol - 1));
                changed = true;
            }

            if (!changed) return text;
            lines.RemoveAt(probeAt);
            text = string.Join('\n', lines);
        }

        return text;
    }

    // the lines that differ, as a line diff (LineDiff: the longest common subsequence, bounded memory, however long the song): a line that a step adds is one added
    // line, not a change of every line after it. A run of removed lines and a run of added lines at the same place are paired as changed lines; the rest are added or
    // removed lines, also when the line is empty (LineChange.Kind). Line is the 1-based line of the old text (for an added line, the old line it comes before)
    private static List<LineChange> Diff(string before, string after)
    {
        string[] a = before.Split('\n'), b = after.Split('\n');
        List<LineChange> changes = [];
        int oldAt = 0, newAt = 0;
        foreach ((int o, int n) in LineDiff.Common(a, b).Append((a.Length, b.Length)))
        {
            Pair(changes, a, oldAt, o, b, newAt, n);
            oldAt = o + 1;
            newAt = n + 1;
        }

        return changes;
    }

    // a run of removed lines a[from..to) and a run of added lines b[...] at the same place: the first ones together as changed lines, the rest alone
    private static void Pair(List<LineChange> changes, string[] a, int removedFrom, int removedTo, string[] b, int addedFrom, int addedTo)
    {
        int removed = removedTo - removedFrom, added = addedTo - addedFrom;
        for (int k = 0; k < Math.Max(removed, added); k++)
        {
            LineChangeKind kind = k >= removed ? LineChangeKind.Added : k >= added ? LineChangeKind.Removed : LineChangeKind.Changed;
            string was = k < removed ? a[removedFrom + k] : string.Empty, now = k < added ? b[addedFrom + k] : string.Empty;
            changes.Add(new LineChange(removedFrom + Math.Min(k, removed) + 1, was, now) { Kind = kind });
        }
    }

    [GeneratedRegex("^(?:project|composition)\\s+\"(?:[^\"\\\\]|\\\\.)*\"\\s*(?<brace>\\{)(?=[^}#]*\\btempo\\b)(?:[^}#]*?(?<=[{\\s])ample\\s+(?<ample>\\d+)\\b)?",
        RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex SongLine();

    [GeneratedRegex("^(?<head>\\s*\\S+\\s+(?:\"(?:[^\"\\\\]|\\\\.)*\"|\\S+))\\s+(?<class>stable|pinned|live)(?:@(?<version>[^\\s{]+))?(?=\\s|\\{|$)", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex OldHeader();

    [GeneratedRegex("^project(?=\\s+\")", RegexOptions.Multiline, matchTimeoutMilliseconds: 2000)]
    private static partial Regex OldSongWord();

    [GeneratedRegex("^project\\s+\"", RegexOptions.None, matchTimeoutMilliseconds: 2000)]
    private static partial Regex OldSongLine();
}
