using System.Windows;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The special editors of a song that agent FI added (plan/native-studio-gaps.md F and I): the seeds and freeze ladder (I8), the variants (I9), the patterns view (I2),
/// and the other editor windows; each is reached from the menu of a card (<see cref="EditorItems"/>) or from Properties.
/// </summary>
public sealed partial class SongDocument
{
    private ControlSeeds? controls;
    private readonly Dictionary<string, Window> editorWindows = new(StringComparer.Ordinal);

    /// <summary>Gets the seeds and variants of the project (the control store of the engine).</summary>
    internal ControlSeeds Controls => controls ??= new ControlSeeds(ProjectRoot, session.Spec, Parsed?.Project?.MasterSeed ?? 0);

    /// <summary>Writes the freeze level of a block (free, seeds, plan or take) in its header: one change that Undo takes back (I8).</summary>
    /// <param name="block">The block.</param>
    /// <param name="level">The level.</param>
    public void SetFreezeLevel(string block, string level) => ApplyEdit(
        (doc, text) =>
        {
            (string? next, string? error) = FreezeLadder.WithLevel(doc, text, block, level, session.Parse);
            return (next is null ? null : StampRecipes(next), error);
        },
        $"{block} is frozen as {FreezeLadder.Levels.FirstOrDefault(l => l.Level == level).Label ?? level}.");

    /// <summary>Tells the person something in the status bar.</summary>
    /// <param name="line">The line.</param>
    internal void Say(string line) => StatusChanged?.Invoke(line);

    /// <summary>Opens (or brings forward) the variants of a block (I9).</summary>
    /// <param name="block">The block.</param>
    /// <param name="kind">variant, resing or rewrite.</param>
    public void OpenVariants(string block, string kind) => OpenEditor("variants\n" + block, () => new VariantsWindow(this, block, Controls, kind));

    /// <summary>Opens a window of a block once: a second ask brings the open one forward.</summary>
    /// <param name="key">What the window is for.</param>
    /// <param name="make">Makes it.</param>
    internal void OpenEditor(string key, Func<Window> make)
    {
        ArgumentNullException.ThrowIfNull(make);
        if (editorWindows.TryGetValue(key, out Window? open))
        {
            open.Activate();
            return;
        }

        Window window = make();
        window.Owner ??= Window.GetWindow(this);
        editorWindows[key] = window;
        window.Closed += (_, _) => editorWindows.Remove(key);
        if (window is not Tracker.TrackerBlockWindow) WindowKeys.Follow(window);   // the tracker window asks its pattern first and does this itself
        window.Show();
    }

    /// <summary>The step editor's context of a drums or guitar block (the same key as Properties, so the chosen pattern is shared), or null.</summary>
    /// <param name="block">The block.</param>
    internal (StepEditorContext Context, bool Drums, int Bars)? StepContext(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { Type: "drums" or "guitar" } node) return null;
        if (!session.Spec.Templates.TryGetValue(node.Type, out TemplateSpec? template)) return null;
        Dictionary<string, string> written = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        string Current(string key) => written.TryGetValue(key, out string? v) ? v : template.ParameterSpecs.TryGetValue(key, out TemplateParameterSpec? p) ? p.Default : string.Empty;
        double beats = SongPlaces.BeatsOf(Parsed?.Project, node);
        bool drums = node.Type == "drums";
        StepEditorContext context = new(Path + "\n" + block, Current, StepPatterns.StepsOfBlock(Current("steps"), beats), beats, changes => SetParameters(block, changes))
        {
            Kit = drums ? DrumKitVoices.Of(ProjectRoot, Current("kit")) : null,
            Listen = ListenToSample,
            ListenVoice = drums ? voice => ListenToVoice(block, voice) : null,
            Loop = () => RequestBlockLoop(block),
            Looping = LoopingBlock == block,
            Written = written,
            Version = Parsed is { } song ? AmpleVersions.OfBlock(node, AmpleVersions.Of(song.Project)) : AmpleVersions.Current,
        };
        int bars = int.TryParse(Current("bars").Trim().Trim('"'), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 16;
        return (context, drums, bars);
    }

    /// <summary>Chooses the pattern the step editors of a block show (Properties and the patterns view).</summary>
    /// <param name="block">The block.</param>
    /// <param name="pattern">The pattern.</param>
    internal void ChoosePattern(string block, string pattern) => StepEditors.Choose(Path + "\n" + block, pattern);

    /// <summary>Raised to show the strum of a guitar in the Patterns panel of the window.</summary>
    internal event Action<string>? StrumRequested;

    /// <summary>Opens the patterns of a block: a guitar in the Patterns panel under the song, drums in the window with their rack (I2).</summary>
    /// <param name="block">The block.</param>
    public void OpenPatternsView(string block)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Type == "guitar") StrumRequested?.Invoke(block);
        else OpenEditor("patterns\n" + block, () => new PatternsViewWindow(this, block));
    }

    private readonly Dictionary<string, IReadOnlyList<CardFaceItem>> cardFaces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BlockNode> cardBlocks = new(StringComparer.Ordinal);
    private AmpleDocument? cardFacesOf;

    /// <summary>Gets how often the card faces were made anew (once per parse; for tests).</summary>
    internal int CardFacesMade { get; private set; }

    // F5: the dials of a component's card, made once per parse of the song (the board draws them at every frame);
    // a keystroke raises Revision long before the new parse lands, and the faces only read Parsed
    internal IReadOnlyList<CardFaceItem> CardFaceOf(GraphNode node)
    {
        if (!ReferenceEquals(cardFacesOf, Parsed))
        {
            cardFaces.Clear();
            cardBlocks.Clear();
            foreach (BlockNode b in Parsed?.Blocks ?? []) cardBlocks.TryAdd(b.Name, b);   // the first of a name, as FirstOrDefault gave
            cardFacesOf = Parsed;
            CardFacesMade++;
        }

        if (cardFaces.TryGetValue(node.Name, out IReadOnlyList<CardFaceItem>? known)) return known;
        IReadOnlyList<CardFaceItem> made = [];
        if (Parsed is { } parsed && cardBlocks.TryGetValue(node.Name, out BlockNode? block) && ComponentTemplates.For(parsed, block, session.Spec) is { } template)
        {
            try
            {
                made = CardFace.Of(Parsed, block, template);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or FormatException)
            {
                made = [];   // a layout that cannot be read shows no face; Properties says why
            }
        }

        cardFaces[node.Name] = made;
        return made;
    }

    // the editors in the menu of a card, by the type of the block
    private IEnumerable<(string Header, string Gesture, Action Run)> EditorItems(GraphNode node)
    {
        if (Parsed?.Blocks.FirstOrDefault(b => b.Name == node.Name) is not { } block) yield break;
        if (session.Spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) && template.Dynamic)
        {
            yield return ("Variants…", string.Empty, () => OpenVariants(node.Name, "variant"));
        }

        foreach ((string Header, string Gesture, Action Run) item in MoreEditorItems(block)) yield return item;
    }
}
