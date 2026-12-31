using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>A paste as it was worked out: the plan of the text and the files that are written before it.</summary>
/// <param name="Plan">The text, the names and the notes.</param>
/// <param name="Copies">The files that this project does not have.</param>
public sealed record BlockPasteResult(BlockPastePlan Plan, IReadOnlyList<BlockFileCopy> Copies)
{
    /// <summary>Gets the files of this project that are used as they are: looked at again before the text is written.</summary>
    public IReadOnlyList<BlockFileUse> Uses { get; init; } = [];

    /// <summary>A paste that cannot be made.</summary>
    /// <param name="error">Why.</param>
    /// <returns>The result.</returns>
    public static BlockPasteResult Refuse(string? error) => new(new(null, error ?? "Nothing was pasted.", [], []), []);
}

/// <summary>Which paste it is: the choices of the window are kept for each.</summary>
public enum BlockPasteSort
{
    /// <summary>In the song of the copy.</summary>
    SameSong,

    /// <summary>In another song of the project.</summary>
    OtherSong,

    /// <summary>In a song of another project.</summary>
    OtherProject,

    /// <summary>Text from outside this Studio.</summary>
    Outside,
}

/// <summary>One paste that is being worked out, for Ctrl+V and for the window. The same choices give the same result.</summary>
/// <param name="Text">The song that gets the blocks.</param>
/// <param name="Context">The language data and the parser of that song.</param>
/// <param name="Source">What was copied.</param>
/// <param name="Sort">Which paste it is.</param>
/// <param name="Files">The files of a paste from another project, or null.</param>
public sealed record BlockPasteWork(string Text, SongEditContext Context, BlockPasteSource Source, BlockPasteSort Sort, BlockFileScan? Files)
{
    /// <summary>A paste from another project: its files are read and compared first. The same way for Serendipity and the web Studio.</summary>
    /// <param name="text">The song that gets the blocks.</param>
    /// <param name="context">The language data and the parser of that song.</param>
    /// <param name="source">What was copied.</param>
    /// <param name="fromRoot">The folder of the project of the copy.</param>
    /// <param name="toRoot">The folder of the project that gets the blocks.</param>
    /// <param name="ampleRoot">The folder of AMPLE, for its packs.</param>
    /// <param name="token">Cancels the reading.</param>
    /// <param name="mostBytes">The most the files may hold together.</param>
    /// <returns>The paste, or why there is none.</returns>
    public static (BlockPasteWork? Work, string? Error) FromProject(
        string text, SongEditContext context, BlockPasteSource source, string fromRoot, string toRoot, string? ampleRoot, CancellationToken token, long mostBytes = long.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Directory.Exists(fromRoot)) return (null, "The project of the copy is not there any more.");
        try
        {
            BlockFileScan files = BlockFileScan.Of(source, context.Spec, fromRoot, toRoot, ampleRoot, token, mostBytes);
            return (new(text, context, source, BlockPasteSort.OtherProject, files), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            return (null, "The files of the copy could not be read: " + ex.Message);
        }
    }

    /// <summary>Gets what goes along when nothing is chosen.</summary>
    public BlockPasteChoices Usual => Sort == BlockPasteSort.SameSong ? BlockPasteChoices.SameSong : BlockPasteChoices.OtherSong;

    /// <summary>Works out the paste.</summary>
    /// <param name="choices">What goes along.</param>
    /// <param name="copyFiles">Whether the files of another project are copied.</param>
    /// <returns>The result; nothing is written.</returns>
    public BlockPasteResult Plan(BlockPasteChoices choices, bool copyFiles = true)
    {
        ArgumentNullException.ThrowIfNull(choices);
        if (Files is null) return new(BlockPaste.Plan(Text, Context, Source, choices), []);
        BlockFilePlan files = Files.For(BlockNeeds.Of(Source.Document, Context.Spec, Source.Blocks).Take(choices.Takes));
        if (copyFiles && files.Error is not null) return BlockPasteResult.Refuse("Nothing was pasted: " + files.Error);
        BlockPastePlan plan = BlockPaste.Plan(Text, WithComponents(), copyFiles ? files.Source : Source, choices);
        if (!plan.Ok) return new(plan, []);
        if (copyFiles) return new(plan with { Notes = [.. plan.Notes, .. files.Notes] }, files.Copies) { Uses = files.Uses };
        return new(files.Copies.Count == 0 ? plan : plan with { Notes = [.. plan.Notes, new("file", string.Empty, $"Not copied: {BlockFileScan.Count(files.Copies)}.")] }, []);
    }

    // a component file of the other project is not here yet: its components are known from the copy. The song is read with the rules of its own project, never with those of the copy
    private SongEditContext WithComponents()
    {
        if (Source.Document.ImportedComponents.Count == 0 || Context.ParseWith is not { } parse) return Context;
        AmpleDocument target = Context.Parse(Text);
        ComingComponents coming = new(Source.Document.ImportedComponents, [.. Source.Document.ComponentImports.Select(i => i.Target)]);
        return Context with { Parse = t => string.Equals(t, Text, StringComparison.Ordinal) ? target : parse(t, coming) };
    }
}

/// <summary>A box of the window Paste special.</summary>
/// <param name="Id">What it is.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Detail">The blocks or the values.</param>
/// <param name="On">Whether it goes along.</param>
/// <param name="Blocks">The blocks it stands for.</param>
public sealed record PasteRow(string Id, string Title, string Detail, bool On, IReadOnlyList<string> Blocks);

/// <summary>What the window Paste special shows for the choices as they are.</summary>
/// <param name="Result">The paste itself: what the window shows is what is written.</param>
/// <param name="Preview">The new blocks as AMPLE code; empty when only settings are pasted, which the boxes say.</param>
/// <param name="Joined">What changes in the blocks that were there, in words: a new input of a mixer with its level and place.</param>
/// <param name="Count">How many blocks and files.</param>
public sealed record PasteView(BlockPasteResult Result, IReadOnlyList<string> Preview, IReadOnlyList<string> Joined, string Count);

/// <summary>
/// What was ticked or cleared in earlier windows Paste special, for each sort of paste. It belongs to whoever keeps it: the Studio keeps one until it closes, for the one
/// person at that desk. A server that answers several people keeps none: there, the choices of a window are what its page sends, so one tab never changes what another shows.
/// </summary>
public sealed class PasteChoicesMemory
{
    private readonly Lock gate = new();
    private readonly Dictionary<(BlockPasteSort Sort, string Id), bool> kept = [];

    /// <summary>Keeps a choice.</summary>
    /// <param name="sort">The sort of paste.</param>
    /// <param name="id">The box.</param>
    /// <param name="on">Whether it goes along.</param>
    public void Keep(BlockPasteSort sort, string id, bool on)
    {
        lock (gate) kept[(sort, id)] = on;
    }

    /// <summary>What was chosen before for a box.</summary>
    /// <param name="sort">The sort of paste.</param>
    /// <param name="id">The box.</param>
    /// <returns>The choice, or null when none was made.</returns>
    public bool? Of(BlockPasteSort sort, string id)
    {
        lock (gate) return kept.TryGetValue((sort, id), out bool on) ? on : null;
    }

    /// <summary>Forgets every choice.</summary>
    public void Forget()
    {
        lock (gate) kept.Clear();
    }
}

/// <summary>The choices of the window Paste special, without the window.</summary>
public sealed class PasteSpecialModel
{
    private readonly PasteChoicesMemory? memory;
    private readonly BlockPasteWork work;
    private readonly BlockNeeds needs;
    private readonly Dictionary<string, bool> chosen = new(StringComparer.Ordinal);
    private readonly HashSet<string> newSound = new(StringComparer.Ordinal);
    private readonly HashSet<string> settingsOff = new(StringComparer.Ordinal), settingsOn = new(StringComparer.Ordinal);

    /// <summary>Initializes a new instance of the <see cref="PasteSpecialModel"/> class.</summary>
    /// <param name="work">The paste.</param>
    /// <param name="onto">The block that is chosen on the board: it can get only the settings; null when there is none.</param>
    /// <param name="memory">The choices of earlier windows, which this one starts from and adds to; null for a window that starts from the usual and keeps nothing.</param>
    public PasteSpecialModel(BlockPasteWork work, string? onto, PasteChoicesMemory? memory)
    {
        this.work = work ?? throw new ArgumentNullException(nameof(work));
        this.memory = memory;
        needs = BlockNeeds.Of(work.Source.Document, work.Context.Spec, work.Source.Blocks);
        if (onto is null || needs.Chosen.Count != 1) return;
        IReadOnlyList<BlockSetting> list = BlockSettings.List(work.Source.Document, needs.Chosen[0], work.Context.Parse(work.Text), onto, work.Context.Spec);
        if (work.Sort == BlockPasteSort.SameSong && onto == needs.Chosen[0]) return;
        Onto = onto;
        Settings = list;
    }

    /// <summary>Gets the block that can get only the settings, or null.</summary>
    public string? Onto { get; }

    /// <summary>Gets the settings that differ.</summary>
    public IReadOnlyList<BlockSetting> Settings { get; } = [];

    /// <summary>Gets or sets a value indicating whether only the settings are pasted.</summary>
    public bool OnlySettings { get; set; }

    /// <summary>Gets or sets the bar where the first part comes, or null for the bars it has.</summary>
    public int? At { get; set; }

    /// <summary>Gets the boxes, in the order of the window.</summary>
    /// <returns>The boxes.</returns>
    public IReadOnlyList<PasteRow> Rows()
    {
        if (OnlySettings) return [.. Settings.Select(s => new PasteRow(s.Name, s.Name, SettingText(s), SettingOn(s), []))];
        List<PasteRow> rows = [];
        void Add(string id, string title, IEnumerable<BlockNeed> of)
        {
            List<BlockNeed> list = [.. of];
            if (list.Count > 0) rows.Add(new(id, title, string.Join(", ", list.Select(n => n.Block)), On(id, list.Any(work.Usual.Takes)), [.. list.Select(n => n.Block)]));
        }

        ILookup<BlockNeedKind, BlockNeed> kinds = needs.Needs.ToLookup(n => n.Kind);
        Add("notes", "Clips", kinds[BlockNeedKind.Notes]);
        Add("voices", "Voices of the kit", kinds[BlockNeedKind.Voice]);
        Add("effects", "Effects", kinds[BlockNeedKind.Effect].Where(n => n.Own));
        Add("shared", "Effects that other blocks use too", kinds[BlockNeedKind.Effect].Concat(kinds[BlockNeedKind.Send]).Where(n => !n.Own));
        Add("sends", "Sends", kinds[BlockNeedKind.Send].Where(n => n.Own));
        if (LaneText() is { } lane) rows.Add(new("lane", "Mixer", lane, On("lane", work.Usual.Lane), []));
        Add("controls", "Curves and controls", kinds[BlockNeedKind.Control]);
        Add("key", "Sidechain key", kinds[BlockNeedKind.Key]);
        Add("sound", "Blocks whose sound comes in", kinds[BlockNeedKind.Sound]);
        if (work.Files is not null && work.Plan(Choices()).Copies is { Count: > 0 } copies) rows.Add(new("files", "Files", BlockFileScan.Count(copies), On("files", true), []));
        return rows;
    }

    /// <summary>Ticks or clears a box.</summary>
    /// <param name="id">The box.</param>
    /// <param name="on">Whether it goes along.</param>
    public void Set(string id, bool on)
    {
        if (OnlySettings)
        {
            (on ? settingsOn : settingsOff).Add(id);
            (on ? settingsOff : settingsOn).Remove(id);
            return;
        }

        chosen[id] = on;
        memory?.Keep(work.Sort, id, on);
    }

    /// <summary>Takes the new sound of a block, or keeps the old one.</summary>
    /// <param name="block">The block.</param>
    /// <param name="on">Whether it takes the new sound.</param>
    public void SetNewSound(string block, bool on)
    {
        if (on) newSound.Add(block);
        else newSound.Remove(block);
    }

    /// <summary>Whether a block takes the new sound.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it does.</returns>
    public bool TakesNewSound(string block) => newSound.Contains(block);

    /// <summary>What the choices give: the paste itself.</summary>
    /// <returns>The result with its preview.</returns>
    public PasteView Now()
    {
        if (OnlySettings)
        {
            List<BlockSetting> wanted = [.. Settings.Where(SettingOn)];
            SongEditResult made = BlockSettings.Write(work.Text, work.Context, Onto!, wanted);
            BlockPastePlan settings = new(made.Text, made.Error, made.Ok ? [(needs.Chosen[0], Onto!)] : [], []);
            return new(new(settings, []), [], [], string.Create(CultureInfo.InvariantCulture, $"{wanted.Count} of {Settings.Count} settings"));
        }

        BlockPasteResult result = work.Plan(Choices(), On("files", true));
        if (!result.Plan.Ok) return new(result, [], [], string.Empty);
        int blocks = result.Plan.Names.Count;
        string count = string.Create(CultureInfo.InvariantCulture, $"{blocks} {(blocks == 1 ? "block" : "blocks")}");
        AmpleDocument before = work.Context.Parse(work.Text), after = work.Context.Parse(result.Plan.Text!);
        return new(result, Added(before, after, result.Plan), Join(before, after), result.Copies.Count == 0 ? count : $"{count}, {BlockFileScan.Count(result.Copies)}");
    }

    private bool On(string id, bool usual) => chosen.TryGetValue(id, out bool now) ? now : memory?.Of(work.Sort, id) ?? usual;

    private bool SettingOn(BlockSetting s) => settingsOn.Contains(s.Name) || (s.On && !settingsOff.Contains(s.Name));

    private static string SettingText(BlockSetting s) => s.Section
        ? (s.Value, s.Was) switch { (null, _) => "default", (_, null) => "new", _ => "other values" }
        : $"{s.Value ?? "default"}{(s.Was is null ? string.Empty : "; was " + s.Was)}";

    private BlockPasteChoices Choices()
    {
        Dictionary<string, bool> blocks = new(StringComparer.Ordinal);
        foreach (BlockNeed n in needs.Needs)
        {
            string id = n.Kind switch
            {
                BlockNeedKind.Notes => "notes",
                BlockNeedKind.Voice => "voices",
                BlockNeedKind.Control => "controls",
                BlockNeedKind.Key => "key",
                BlockNeedKind.Sound => "sound",
                _ => !n.Own ? "shared" : n.Kind == BlockNeedKind.Send ? "sends" : "effects",
            };
            blocks[n.Block] = On(id, work.Usual.Takes(n));
        }

        return work.Usual with { Blocks = blocks, Lane = On("lane", work.Usual.Lane), At = At, NewSound = new HashSet<string>(newSound, StringComparer.Ordinal) };
    }

    // the level and the place of the inputs the copy had
    private string? LaneText()
    {
        IReadOnlyList<BlockLane> lanes = needs.Lanes(needs.Take(work.Usual.Takes));
        return lanes.Count == 0 ? null : string.Join("; ", lanes.Select(l => Level(l.OwnGain ?? l.Gain, l.OwnPan ?? l.Pan, l.Mute)).Distinct());
    }

    // the level and the place of an input, as a person says them
    private static string Level(string? gain, string? pan, string? mute)
    {
        // a curve is long, and what counts is that it comes along
        static bool Curve(string? text) => MixChannels.FirstOfCurve(text) is not null;
        string place = Curve(pan) ? "with its curve" : pan switch { null or "c" or "0" => "centre", "l" => "left", "r" => "right", _ => pan };
        string level = Curve(gain) ? "level with its curve" : (gain is null ? "0" : gain.EndsWith("dB", StringComparison.OrdinalIgnoreCase) ? gain[..^2].TrimEnd() : gain) + " dB";
        return $"{level}, pan {place}{(mute == "on" ? ", muted" : string.Empty)}";
    }

    // the new cables of the blocks that were there
    private static List<string> Join(AmpleDocument before, AmpleDocument after)
    {
        List<string> said = [];
        foreach (BlockNode b in after.Blocks)
        {
            if (before.Blocks.FirstOrDefault(x => x.Name == b.Name) is not { } was) continue;
            foreach (FromLine f in b.Froms.Where(f => !was.Froms.Any(o => o.Input == f.Input && o.Block == f.Block && o.Output == f.Output)))
            {
                int slot = b.Type is "mixer" or "bus" ? PortNames.LaneOf(f.Input) : -1;
                said.Add(slot < 0
                    ? $"{b.Name}: input from {f.Block}"
                    : string.Create(CultureInfo.InvariantCulture, $"{b.Name}: new input {slot + 1}, {Level(Of(b, "gain", slot), Of(b, "pan", slot), Listed(b, "mutes", slot))}"));
            }
        }

        return said;
    }

    // the parameter of an input alone, else its item of the list
    private static string? Of(BlockNode mixer, string kind, int slot) =>
        MixChannels.Own(name => mixer.Parameters.LastOrDefault(p => p.Name == name)?.Value, kind, slot + 1) ?? Listed(mixer, MixChannels.List(kind), slot);

    private static string? Listed(BlockNode mixer, string list, int slot) =>
        (mixer.Parameters.LastOrDefault(p => p.Name == list)?.Value ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(slot);

    // the new blocks, after the code they brought
    private static List<string> Added(AmpleDocument before, AmpleDocument after, BlockPastePlan plan)
    {
        string[] now = SongLineEnds.Plain(plan.Text!).Split('\n');
        List<string> lines = [.. plan.Code.SelectMany(c => c.Split('\n').Append(string.Empty))];
        HashSet<string> had = [.. before.Blocks.Select(b => b.Name)];
        foreach (BlockNode b in after.Blocks.Where(b => b.CloseLine >= 0 && !had.Contains(b.Name))) lines.AddRange([.. now[b.Line..(b.CloseLine + 1)], string.Empty]);

        if (lines.Count > 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }
}
