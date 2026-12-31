using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The paste of blocks with what they need (plan/block-clipboard/PLAN.md): one text change, worked out before anything is written. It reads two songs and gives a text; it opens no
/// file. The song of the copy never changes. The shared cases are in spec-tests/block-paste.
/// </summary>
public static partial class BlockPaste
{
    private const int Step = 30, Near = 20;

    /// <summary>Works out a paste.</summary>
    /// <param name="text">The song that gets the blocks.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="source">What was copied.</param>
    /// <param name="choices">What goes along.</param>
    /// <returns>The new text with what changes, or the reason there is none.</returns>
    public static BlockPastePlan Plan(string text, SongEditContext context, BlockPasteSource source, BlockPasteChoices choices)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(choices);
        // a cable or a value that cannot come along is left out by its line: a copied block on one line is read over several lines for that, and one that comes
        // along as it is goes back to its line
        if (source.Document.Blocks.Any(b => b.CloseLine == b.Line) && source.Document.Again is { } again && SpreadText.Of(source.Document.Text, source.Document.Spec ?? context.Spec) is { } spread)
        {
            BlockPastePlan plan = Plan(text, context, source with { Document = again(spread.Text) }, choices);
            return plan.Text is { } pasted ? plan with { Text = spread.Back(pasted, text) } : plan;
        }

        Work work = new(context, source, choices);
        SongEditResult made = SongLineEnds.Keep(text, work.Into);
        return made.Ok ? new(made.Text, null, work.Names, work.Notes) { Code = work.Code, SoundChoices = work.SoundChoices } : new(null, made.Error, [], work.Notes);
    }

    /// <summary>The import lines that give the components some blocks are made of.</summary>
    /// <param name="document">The song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <returns>The imports.</returns>
    public static IReadOnlyList<ComponentImport> ImportsOf(AmpleDocument document, IReadOnlyList<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(blocks);
        return BlockDeclarations.Imports(document, document.Blocks.Where(b => blocks.Contains(b.Name)).Select(b => b.Type));
    }

    private static string And(IReadOnlyList<string> names) => names.Count switch
    {
        0 => string.Empty,
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

    private static IEnumerable<Parameter> Values(BlockNode block) => block.Parameters.Concat(Inner(block.Sections));

    private static IEnumerable<Parameter> Inner(IEnumerable<SectionNode> sections) => sections.SelectMany(s => s.Parameters.Concat(Inner(s.Sections)));

    // a time that does not follow the tempo: 160 ms, 1.5 s
    [GeneratedRegex(@"(?<![\w.])\d+(?:\.\d+)?\s*(?:ms|s)(?![\w-])", RegexOptions.None, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FixedTime();

    private sealed class Work(SongEditContext context, BlockPasteSource source, BlockPasteChoices choices)
    {
        private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);
        private AmpleDocument origin = source.Document;
        private BlockNeeds needs = BlockNeeds.Of(source.Document, context.Spec, source.Blocks);
        private IReadOnlyList<string> taken = [];

        public List<BlockPasteNote> Notes { get; } = [];

        public IReadOnlyList<string> Code { get; private set; } = [];

        public IReadOnlyList<string> SoundChoices { get; private set; } = [];

        public IReadOnlyList<(string From, string To)> Names => [.. taken.Select(n => (n, names[n]))];

        public SongEditResult Into(string song)
        {
            AmpleDocument target = context.Parse(song);
            foreach (BlockNode b in origin.Blocks.Where(b => b.Skipped && source.Files is not null)) Note("type", b.Name, $"{b.Name} is left out: there is no block type {b.Type}.");
            if (needs.Chosen.Count == 0) return SongEditResult.Refuse("There are no blocks to paste.");
            if (Versions(target) is { } refused) return SongEditResult.Refuse(refused);
            HashSet<string> masters = Masters(target);
            taken = [.. needs.Take(choices.Takes).Where(n => !masters.Contains(n))];
            if (taken.Count == 0) return SongEditResult.Refuse("The song has a master already.");
            SoundChoices = [.. SoundChoices.Where(taken.Contains)];
            if (source.AfterCut is { } cut && SongLineEnds.Plain(cut) == song && choices is { Stays: true, Lane: true, At: null } && taken.SequenceEqual(needs.Chosen))
            {
                // a cut that is pasted where it was cut is a move to the same place: the song is as it was
                foreach (string name in taken) names[name] = name;
                return SongEditResult.Of(SongLineEnds.Plain(source.Document.Text), SongSelection.Blocks(taken));
            }

            if (Outside() is { } leaves) return SongEditResult.Refuse(leaves);
            IReadOnlyList<BlockLane> lanes = choices.Lane ? needs.Lanes(taken) : [];
            Tempo(target);
            Meter(target);

            List<string> declared = [];
            List<ComponentImport> imports = [];
            if (Declare(target, declared, imports) is { } conflict) return SongEditResult.Refuse(conflict);
            HashSet<string> used = [.. target.Blocks.Select(b => b.Name), .. target.Uses.Select(u => u.Instance)];
            foreach (string name in taken) names[name] = BlockMentions.FreeName(name, used);
            string blocks = Written(target);
            if (choices.At is { } at) blocks = TemplateEdits.ShiftBars(blocks, Math.Max(1, at) - TemplateEdits.FirstBar(blocks));

            EditSteps steps = new(song, context);
            foreach (ComponentImport i in imports) steps.Take((t, spec) => (ComponentEmbedding.AddImport(t, i.Target, null, false, spec, i.Alias).SongText, null));
            steps.Do(d => Edits.InsertBlocks(d, string.Join("\n\n", [.. declared, blocks])));
            Place(steps, target);
            HashSet<(string Block, string Output)> back = Back(steps);
            foreach (BlockLane lane in lanes.Where(l => !back.Contains((l.Block, l.Output)))) Lane(steps, lane);
            foreach (string name in taken) Send(steps, name);
            View(steps);
            if (steps.Error is null && NewError(target, steps.Doc, Own()) is { } broken) return SongEditResult.Refuse("Nothing was pasted: " + broken);
            return steps.Result(SongSelection.Blocks(Names.Select(n => n.To)));
        }

        private void Note(string kind, string block, string text) => Notes.Add(new(kind, block, text));

        private AmpleDocument Read(string text) => Parser.Parse(text, context.Spec, new ParseOptions { RequireProjectLine = false, Components = origin.ImportedComponents });

        // the copied song reads another way from here on; the names of its blocks stay
        private void Reread(string text)
        {
            origin = Read(text);
            needs = BlockNeeds.Of(origin, context.Spec, source.Blocks);
        }

        // an older song is brought to the version of the target with its own sound; a newer one cannot go back
        private string? Versions(AmpleDocument target)
        {
            if (origin.Project is null && target.Project is { } song) FromModule(AmpleVersions.Of(song));
            if (origin.Project is null || target.Project is null) return null;   // text from outside says no version
            int was = AmpleVersions.Of(origin.Project), now = AmpleVersions.Of(target.Project);
            if (was > now) return $"The copied blocks are ample {was} and this song is ample {now}. Migrate this song first.";
            if (was == now) return null;
            try
            {
                SongMigrationPlan moved = AmpleMigration.Plan(origin.Text, context.Spec, components: origin.ImportedComponents, to: now, newSound: b => choices.NewSound.Contains(b.Name));
                SoundChoices = [.. moved.Choices.Select(c => c.Block).Distinct(StringComparer.Ordinal)];
                Reread(moved.Text);
            }
            catch (InvalidOperationException ex)
            {
                return $"The copied blocks are ample {was} and could not be brought to ample {now}: {ex.Message}";
            }

            Note("version", string.Empty, $"The blocks come from ample {was} and keep their sound in ample {now}.");
            return null;
        }

        // the text of a module file says its version: its blocks are pasted as they are written, and one of another version is named
        private void FromModule(int now)
        {
            if (!ModuleDefinition.Is(origin.Text)) return;
            ModuleDefinition module = ModuleDefinition.Parse(origin.Text);
            if (module.Ample == now) return;
            string keep = module.Ample <= AmpleVersions.Current ? " To keep the sound, add the module itself with a use line." : string.Empty;
            Note("version", string.Empty, $"The blocks come from the module {module.Name} of ample {module.Ample} and may sound different in ample {now}.{keep}");
        }

        // a master belongs to its song; a song without one takes the first
        private HashSet<string> Masters(AmpleDocument target)
        {
            List<string> own = [.. origin.Blocks.Where(b => b.Type == "master" && needs.Chosen.Contains(b.Name)).Select(b => b.Name)];
            string? there = target.Blocks.FirstOrDefault(b => b.Type == "master")?.Name;
            HashSet<string> left = [.. there is null ? own.Skip(1) : own];
            foreach (string name in left) Note("master", name, $"{name} is left out: the song has the master {there ?? own[0]}.");
            return left;
        }

        // the paths of a text from outside: a setting that names a place outside the project goes, and a file that is not there is named; nothing is opened
        private string? Outside()
        {
            if (source.Files is not { } files) return null;
            HashSet<int> gone = [];
            string[] lines = SongLineEnds.Plain(origin.Text).Split('\n');
            foreach (BlockNode b in Taken())
            {
                TemplateSpec? kind = (origin.Spec ?? context.Spec).Templates.GetValueOrDefault(b.Type);
                foreach (Parameter p in Values(b))
                {
                    string value = p.Value.Trim().Trim('"');
                    string? sort = b.Parameters.Contains(p) ? kind?.ParameterSpecs.GetValueOrDefault(p.Name)?.Kind : p.Name == "file" ? "file" : null;
                    bool names = value.Length > 0 && (sort == "file" || (sort == "sampleset" && value.Contains('/', StringComparison.Ordinal)));
                    BlockFileState state = BlockPasteOutside.LeavesProject(p.Value) ? BlockFileState.Refused : names ? files(value, sort != "file") : BlockFileState.There;
                    if (state == BlockFileState.Missing) Note("file", b.Name, $"{b.Name}: {value} is not in this project.");
                    if (state != BlockFileState.Refused) continue;
                    // a body that names more than one thing is not taken apart, and neither is a line with more statements
                    if (RawBodies.Is(b.Type, p.Name) || lines[p.Line].Contains(';', StringComparison.Ordinal)) return $"Nothing was pasted: {b.Name} names a file outside the project.";
                    for (int i = p.Line; i <= p.EndLine; i++) gone.Add(i);
                    Note("file", b.Name, $"{b.Name}: {p.Name} is left out, it names a place outside the project.");
                }

                foreach (Parameter p in b.Parameters.Where(p => PluginBlobs.HexOf(p.Value) is { } hex && !PluginBlobs.Ranges(origin.Text).Any(r => r.Id == hex)))
                {
                    Note("state", b.Name, $"{b.Name}: the bytes of its {p.Name} are not in the text.");
                }
            }

            // a state is a file of a plugin: bytes that are not the ones its name says never go into a song
            bool Whole(string hex) => origin.Blobs.TryGetValue(hex, out string? characters) && PluginBlobs.Decode(characters) is { } bytes
                && PluginBlobs.HexOf(PluginBlobs.IdOf(bytes)) == hex;
            if (Used().Any(d => d.Kind == DeclarationKind.State && !Whole(d.Name)))
            {
                return "Nothing was pasted: the bytes of a plugin state are not the ones its name says.";
            }

            if (Used().Any(d => d.Kind != DeclarationKind.State && BlockPasteOutside.LeavesProject(d.Text))) return "Nothing was pasted: the text names a file outside the project.";
            if (gone.Count > 0) Reread(string.Join('\n', lines.Where((_, i) => !gone.Contains(i))));
            return null;
        }

        private void Tempo(AmpleDocument target)
        {
            if (origin.Project is not { } was || target.Project is not { } now || was.Tempo == now.Tempo) return;
            List<string> times = [.. Taken().SelectMany(b => Values(b).Where(p => p.EndLine == p.Line && FixedTime().IsMatch(p.Value)).Select(p => $"{b.Name} {p.Name} {p.Value.Trim()}"))];
            string tempos = string.Create(CultureInfo.InvariantCulture, $"The blocks come from {was.Tempo} BPM and this song is {now.Tempo} BPM.");
            string more = times.Count > 4 ? $" and {times.Count - 4} more" : string.Empty;
            Note("tempo", string.Empty, times.Count == 0 ? tempos : $"{tempos} These times stay as they are: {string.Join(", ", times.Take(4))}{more}.");
        }

        // notes keep their beat counted from the start of the clip, in the bars of the target
        private void Meter(AmpleDocument target)
        {
            if (origin.Project is not { } was || target.Project is not { } now) return;
            List<string> moved = [], kept = [];
            foreach (BlockNode b in Taken().ToList())
            {
                ClipBars old = ClipBars.Of(was, b), next = ClipBars.Of(now, b);
                if (old.Identity == next.Identity) continue;
                if (b.Type == "midi-clip" && Moved(b, old, next) is { } notes && Edits.SetParameter(origin, b.Name, "notes", notes) is { Ok: true } edit)
                {
                    Reread(Edits.Apply(SongLineEnds.Plain(origin.Text), edit.Edits));
                    int hides = HiddenIn(b, old, next) ?? 0;
                    if (hides != ClipWindow.Hidden(b) && Edits.SetParameter(origin, b.Name, ClipWindow.Parameter, ClipWindow.Text(hides)) is { Ok: true } window)
                        Reread(Edits.Apply(SongLineEnds.Plain(origin.Text), window.Edits));
                    moved.Add(b.Name);
                }
                else if (b.Type is "midi-clip" or "drums" or "sequencer" or "tracker")
                {
                    kept.Add(b.Name);
                }
            }

            if (moved.Count > 0) Note("meter", string.Empty, $"The meter differs. The notes of {And(moved)} keep their beats, in the bars of this song.");
            if (kept.Count > 0) Note("meter", string.Empty, $"The meter differs. Not rewritten: {And(kept)}.");
        }

        // the bars at the start of a clip that are hidden, in bars of another length: as many beats as before, or null when those do not end on a bar line
        private static int? HiddenIn(BlockNode clip, ClipBars old, ClipBars next) =>
            next.Place(old.Start(ClipWindow.Hidden(clip) + 1)) is (int bar, 0) ? bar - 1 : null;

        private static string? Moved(BlockNode clip, ClipBars old, ClipBars next)
        {
            if (HiddenIn(clip, old, next) is null) return null;
            Parameter? notes = clip.Parameters.LastOrDefault(p => p.Name == "notes");
            if (notes is null || NotePipeline.IsExpression(notes.Value) || clip.Parameters.Any(p => p.Name == "ppq")) return null;
            List<PipeIssue> issues = [];
            List<PipeNote> events;
            using (NotePipeline.UseMeter(old)) events = NotePipeline.ReadNotes(notes.Value.Trim().Trim('"'), issues);
            if (issues.Count > 0 || events.Count == 0) return null;
            string quote = notes.Source.TrimStart().StartsWith('"') ? "\"" : string.Empty;
            using (NotePipeline.UseMeter(next)) return quote + NotePipeline.WriteNotes(events) + quote;
        }

        // the declarations the blocks use: the same one is there already, a helper gets a new name when the song has another one under it
        private string? Declare(AmpleDocument target, List<string> declared, List<ComponentImport> imports)
        {
            IReadOnlyList<BlockDeclaration> there = BlockDeclarations.All(target);
            HashSet<string> helpers = new(target.Helpers.Concat(origin.Helpers).Select(h => h.Name), StringComparer.OrdinalIgnoreCase);
            foreach (BlockDeclaration d in Used())
            {
                if (d.Kind == DeclarationKind.State || Same(there, d) is not { } other || other.Text == d.Text) continue;   // the same hash is the same state
                if (d.Kind != DeclarationKind.Helper) return $"The song has another {(d.Kind == DeclarationKind.Module ? "module" : "component")} {d.Name}. Rename one of the two first.";
                string free = d.Name;
                for (int n = 2; !helpers.Add(free); n++) free = d.Name + n.ToString(CultureInfo.InvariantCulture);
                EditResult renamed = Edits.RenameHelper(origin, d.Name, free);
                if (!renamed.Ok) return renamed.Error;
                Reread(Edits.Apply(SongLineEnds.Plain(origin.Text), renamed.Edits));
                Note("name", string.Empty, $"{d.Name} is {free} here: the song has another {d.Name}.");
            }

            imports.AddRange(BlockDeclarations.Imports(origin, Taken().Select(b => b.Type))
                .Where(i => !target.ComponentImports.Any(t => t.Target == i.Target && t.Alias == i.Alias)));
            List<BlockDeclaration> added = [.. Used().Where(d => Same(there, d) is null)];
            declared.AddRange(added.Select(d => d.Text));
            if (source.Files is not null) Code = [.. added.Where(d => d.Kind != DeclarationKind.State).Select(d => d.Text)];
            return null;
        }

        private IReadOnlyList<BlockDeclaration> Used() => BlockDeclarations.UsedBy(origin, Taken().Select(b => (b.Line, b.CloseLine)));

        private static BlockDeclaration? Same(IReadOnlyList<BlockDeclaration> there, BlockDeclaration d)
        {
            StringComparison how = d.Kind == DeclarationKind.Helper ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return there.FirstOrDefault(t => t.Kind == d.Kind && string.Equals(t.Name, d.Name, how));
        }

        private IEnumerable<BlockNode> Taken() =>
            origin.Blocks.Where(b => b is { CloseLine: >= 0, Skipped: false } && taken.Contains(b.Name)).DistinctBy(b => b.Name).OrderBy(b => b.Line);

        // the blocks as they are written, under their new names; a link that cannot stay goes, and is named
        private string Written(AmpleDocument target)
        {
            string[] lines = SongLineEnds.Plain(origin.Text).Split('\n');
            Func<string, string, bool> there = BlockMentions.Reads(target, context.Spec);
            List<string> parts = [];
            foreach (BlockNode b in Taken())
            {
                bool sums = b.Type is "mixer" or "bus";   // a copy of a mixer that kept the lines of others would double them
                bool Stays(BlockMention m) => names.ContainsKey(m.Block) || (choices.Stays && there(m.Block, m.Output) && !(sums && m.Kind == BlockMentionKind.Link));
                HashSet<int> gone = [];
                foreach (IGrouping<int, BlockMention> at in needs.Read(b.Name).GroupBy(r => r.Line, r => r.Mention))
                {
                    // from right to left: the places before a change stay where they are
                    foreach (BlockMention m in at.OrderByDescending(m => m.Column))
                    {
                        if (gone.Contains(at.Key)) break;
                        if (Stays(m)) lines[at.Key] = BlockMentions.Rename(lines[at.Key], [m], names);
                        else Drop(b, lines, at.Key, m, gone);
                    }
                }

                lines[b.Line] = Header(lines[b.Line], b, names[b.Name]);
                parts.Add(string.Join('\n', Enumerable.Range(b.Line, b.CloseLine - b.Line + 1).Where(i => !gone.Contains(i)).Select(i => lines[i].TrimEnd())));
            }

            return string.Join("\n\n", parts);
        }

        private void Drop(BlockNode b, string[] lines, int line, BlockMention m, HashSet<int> gone)
        {
            string raw = lines[line];
            if (m.Kind == BlockMentionKind.Link)
            {
                // the end is looked up again: a cable further right on the line can be renamed or gone
                int end = raw.IndexOf(';', m.Column + m.Length);
                string left = end < 0 ? raw[..m.From].TrimEnd().TrimEnd(';') : raw[..m.From] + raw[(end + 1)..].TrimStart();
                if (Comments.WithoutTrailing(left).Trim().Length == 0) gone.Add(line);
                else lines[line] = left;   // another statement on the line stays
                Note("link", b.Name, $"{names[b.Name]}: the link from {m.Block} is left out.");
                return;
            }

            // a line with more statements stays as it is: the check for new errors then refuses the paste, with the line
            if (Values(b).FirstOrDefault(p => line >= p.Line && line <= p.EndLine) is not { } value || lines[value.Line].Contains(';', StringComparison.Ordinal)) return;
            for (int i = value.Line; i <= value.EndLine; i++) gone.Add(i);
            Note("value", b.Name, $"{names[b.Name]}: {value.Name} is left out, it reads {m.Block}.");
        }

        private static string Header(string line, BlockNode b, string name)
        {
            int type = line.IndexOf(b.Type, StringComparison.Ordinal);
            int at = type < 0 ? -1 : line.IndexOf(b.RawName, type + b.Type.Length, StringComparison.Ordinal);
            return at < 0 ? line : line[..at] + Edits.Quote(name) + line[(at + b.RawName.Length)..];
        }

        // the blocks were cut from this song: they come back under their names, to the place they had
        private bool Returns => choices.Stays && taken.All(n => names[n] == n);

        // a little lower right of where they were, and further when blocks of the song are there
        private void Place(EditSteps steps, AmpleDocument target)
        {
            List<(string Block, double X, double Y)> places = [];
            foreach (string name in taken)
            {
                if (source.Places.TryGetValue(name, out (double X, double Y) shown)) places.Add((names[name], shown.X, shown.Y));
                else if (origin.Layout.TryGetValue(name, out (int X, int Y) written)) places.Add((names[name], written.X, written.Y));
            }

            if (places.Count == 0) return;
            int by = Returns ? 0 : Step;
            bool Covers() => target.Layout.Values.Any(t => places.Any(p => Math.Abs(p.X + by - t.X) < Near && Math.Abs(p.Y + by - t.Y) < Near));
            while (!Returns && by < 100 * Step && Covers()) by += Step;
            steps.Do(d => Edits.SetLayouts(d, [.. places.Select(p => (p.Block, (int)WebRounding.HalfUp(p.X + by), (int)WebRounding.HalfUp(p.Y + by)))]));
        }

        // a block that was cut and comes back under its own name goes back to the inputs it had, when they are still free
        private HashSet<(string Block, string Output)> Back(EditSteps steps)
        {
            HashSet<(string Block, string Output)> back = [];
            if (!choices.Stays) return back;
            foreach (string name in taken.Where(n => names[n] == n))
            {
                foreach ((string reader, FromLine link) in needs.Cables(name).Where(c => !names.ContainsKey(c.Reader)))
                {
                    if (steps.Error is not null) return back;
                    if (Node(steps, reader) is not { } there || there.Froms.Any(f => f.Input == link.Input)) continue;
                    EditSteps one = new(steps.Text, context);   // an input that is gone or of another type now: the block is connected as a new one
                    if (!one.Do(d => Edits.Connect(d, one.Spec, name, link.RawOutput, reader, link.RawInput))) continue;
                    steps.Take((_, _) => (one.Text, null));
                    back.Add((name, link.RawOutput));
                }
            }

            return back;
        }

        private void Lane(EditSteps steps, BlockLane lane)
        {
            if (steps.Error is not null) return;
            string block = names[lane.Block];
            if (choices.Stays && needs.HearsOthers(lane.Block, taken))
            {
                // a second effect on the same sound would double it: the person says where it goes
                Note("lane", lane.Block, $"{block} is not connected: drag it to where it should sound.");
                return;
            }

            if (lane.Passed.Count > 0) Note("effect", lane.Block, $"{block} plays without {And(lane.Passed)}.");
            string? mixer = lane.Slot >= 0 && names.TryGetValue(lane.Mixer, out string? copied) ? copied
                : choices.Stays && lane.Slot >= 0 && Node(steps, lane.Mixer) is { Type: "mixer" or "bus" } ? lane.Mixer : BeforeMaster(steps);
            if (mixer is null)
            {
                Note("lane", lane.Block, $"{block} is not connected: the song has no master.");
                return;
            }

            int slot = SendEdits.FreeInput(Node(steps, mixer)!);
            if (slot >= SendEdits.MostInputs)
            {
                Note("lane", lane.Block, $"{block} is not connected: {mixer} has no free input.");
                return;
            }

            SendEdits.Grow(steps, mixer, slot + 1);
            steps.Do(d => Edits.Connect(d, steps.Spec, block, lane.Output, mixer, SendEdits.Input(slot)));
            SendEdits.SetItem(steps, mixer, "gains", slot, lane.Gain);
            SendEdits.SetItem(steps, mixer, "pan", slot, lane.Pan);
            SendEdits.SetItem(steps, mixer, "mutes", slot, lane.Mute);   // never solo: it would silence the song
            Own(steps, mixer, MixChannels.Name("gain", slot + 1), lane.OwnGain);
            Own(steps, mixer, MixChannels.Name("pan", slot + 1), lane.OwnPan);
            if (lane.Steered.Count == 0) return;
            string follow = lane.Steered.Count == 1 ? "follows" : "follow";
            Note("lane", lane.Block, $"The {And(lane.Steered)} of the input of {block} {follow} a control in the original, and not here.");
        }

        // the parameter of the new input alone (gain5): what the copy had, and not what an earlier block on that input left there
        private static void Own(EditSteps steps, string mixer, string name, string? value)
        {
            if (steps.Error is not null) return;
            if (value is not null) steps.Do(d => Edits.SetParameter(d, mixer, name, value, steps.Spec));
            else if (Node(steps, mixer)!.Parameters.Any(p => p.Name == name)) steps.Do(d => Edits.RemoveParameter(d, mixer, name));
        }

        private static BlockNode? Node(EditSteps steps, string name) => steps.Doc.Blocks.FirstOrDefault(b => b.Name == name);

        // the last mixer or bus in front of the effects on the whole mix, or a new mixer there that also takes what they had
        private static string? BeforeMaster(EditSteps steps)
        {
            if (MixerLane.End(steps.Doc, steps.Spec) is not { } end) return null;
            if (end.Sum is { } there && SendEdits.FreeInput(there) < SendEdits.MostInputs) return there.Name;
            string name = LineEdits.FreshName(steps.Doc, steps.Doc.Blocks.First(b => b.Type == "master").Name + "-mix");
            FromLine? old = Node(steps, end.Block)!.Froms.FirstOrDefault(f => f.Input == end.Input);
            steps.Do(d => Edits.AddBlock(d, steps.Spec, "mixer", name));
            if (old is not null)
            {
                steps.Do(d => Edits.Disconnect(d, end.Block, end.Input));
                steps.Do(d => Edits.Connect(d, steps.Spec, old.Block, old.Output, name, SendEdits.Input(0)));
            }

            steps.Do(d => Edits.Connect(d, steps.Spec, name, "audio", end.Block, end.Input));
            return steps.Error is null ? name : null;
        }

        // a send goes to the bus it had in the same song, and in another song to a bus with the same effect
        private void Send(EditSteps steps, string name)
        {
            if (steps.Error is not null || origin.Blocks.First(b => b.Name == name).Type != "send" || needs.SendOf(name) is not { } to || taken.Contains(to.Bus)) return;
            bool Has(BlockNode bus) => bus.Type == "bus" && to.Effect is not null && steps.Doc.Blocks.Any(e => e.Type == to.Effect && e.Froms.Any(f => f.Block == bus.Name));
            BlockNode? bus = choices.Stays && Node(steps, to.Bus) is { Type: "bus" } same ? same : steps.Doc.Blocks.FirstOrDefault(Has);
            int slot = bus is null ? 0 : SendEdits.FreeInput(bus);
            if (bus is null || slot >= SendEdits.MostInputs)
            {
                string why = bus is null ? $"the song has no bus with {(to.Effect is null ? "that effect" : "a " + to.Effect)}" : $"{bus.Name} has no free input";
                Note("send", name, $"{names[name]} does not play into {to.Bus}: {why}.");
                return;
            }

            SendEdits.Grow(steps, bus.Name, slot + 1);
            steps.Do(d => Edits.Connect(d, steps.Spec, names[name], "send", bus.Name, SendEdits.Input(slot)));
        }

        // sizes, the names of lines, and a group when all of it is copied; the look of the board never stops a paste
        private void View(EditSteps steps)
        {
            ViewData view = ViewLines.Parse(origin.Text);
            if (!view.Found) return;
            foreach (string name in taken)
            {
                if (view.Sizes.TryGetValue(name, out double size)) steps.Take((t, _) => (ViewEdits.Size(t, names[name], size).Text ?? t, null));
                if (view.LineNames.TryGetValue(name, out string? line)) steps.Take((t, _) => (ViewEdits.LineName(t, names[name], line).Text ?? t, null));
            }

            if (Returns)
            {
                foreach (ViewGroup g in view.GroupList)
                {
                    List<string> back = [.. g.Members.Where(names.ContainsKey)];
                    // a group that went with its last member is made again below
                    if (back.Count > 0) steps.Take((t, _) => (ViewLines.Parse(t).Groups.ContainsKey(g.Id) ? ViewEdits.Regroup(t, back, g.Id, null).Text ?? t : t, null));
                }

                List<string> pinned = [.. taken.Where(view.Pins.Contains)];
                if (pinned.Count > 0) steps.Take((t, _) => (ViewEdits.Pin(t, pinned, true).Text ?? t, null));
            }

            foreach (ViewGroup g in view.GroupList.Where(g => g.Members.Count > 1 && g.Members.All(names.ContainsKey)))
            {
                IReadOnlyDictionary<string, (int X, int Y)> at = steps.Doc.Layout;
                List<PlacedBlock> members = [.. g.Members.Select(m => at.TryGetValue(names[m], out (int X, int Y) p) ? new PlacedBlock(names[m], p.X, p.Y) : new PlacedBlock(names[m]))];
                steps.Take((t, _) => (Grouped(t, members, g).Text ?? t, null));
            }
        }

        private static SongEditResult Grouped(string text, List<PlacedBlock> members, ViewGroup g)
        {
            SongEditResult made = ViewEdits.Group(text, members, g.Title);
            for (int n = 2; n < 100 && !made.Ok && g.Title is not null; n++) made = ViewEdits.Group(text, members, string.Create(CultureInfo.InvariantCulture, $"{g.Title} {n}"));
            return made.Selection is { Names: [string id] } && !g.Flag("expanded") ? ViewEdits.Expand(made.Text!, id, false) : made;
        }

        // what was wrong in the copied blocks already
        private IEnumerable<Diagnostic> Own()
        {
            List<(int Start, int End)> ranges = [.. Taken().Select(b => (b.Line, b.CloseLine))];
            return origin.Diagnostics.Where(d => ranges.Any(r => d.Line - 1 >= r.Start && d.Line - 1 <= r.End));
        }
    }

    /// <summary>An error that a paste would make: one that neither the song nor the copied blocks had.</summary>
    /// <param name="before">The song before.</param>
    /// <param name="after">The song after.</param>
    /// <param name="copied">What the copied blocks had.</param>
    /// <returns>The message, or null.</returns>
    internal static string? NewError(AmpleDocument before, AmpleDocument after, IEnumerable<Diagnostic> copied)
    {
        Dictionary<string, int> known = before.Diagnostics.Concat(copied).Where(d => d.Severity == Severity.Error).GroupBy(d => d.Code).ToDictionary(d => d.Key, d => d.Count());
        return after.Diagnostics.Where(d => d.Severity == Severity.Error).GroupBy(d => d.Code)
            .FirstOrDefault(d => d.Count() > known.GetValueOrDefault(d.Key))?.Last().Message;
    }
}
