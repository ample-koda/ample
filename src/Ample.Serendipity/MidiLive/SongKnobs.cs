using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>The values of a parameter, for a place of 0 to 1.</summary>
/// <param name="Min">The lowest.</param>
/// <param name="Max">The highest.</param>
/// <param name="Unit">The unit, or an empty text.</param>
/// <param name="Decimals">The digits after the point.</param>
/// <param name="Log">Whether every turn is the same ratio (a frequency, a time).</param>
public sealed record ParameterRange(double Min, double Max, string Unit, int Decimals, bool Log)
{
    /// <summary>The place of a value.</summary>
    /// <param name="value">The value.</param>
    /// <returns>0 to 1.</returns>
    public double PlaceOf(double value) => Math.Clamp(EffectMath.Normalize(Math.Clamp(value, Min, Max), Min, Max, Log), 0, 1);

    /// <summary>The value at a place.</summary>
    /// <param name="place">0 to 1.</param>
    /// <returns>The value.</returns>
    public double ValueOf(double place) => EffectMath.Denormalize(Math.Clamp(place, 0, 1), Min, Max, Log);

    /// <summary>The value at a place as text.</summary>
    /// <param name="place">0 to 1.</param>
    /// <returns>The number and the unit.</returns>
    public string TextOf(double place) => (Knob.Format(ValueOf(place), Decimals) + " " + Unit).TrimEnd();
}

/// <summary>
/// The parameters of the song that is shown, for a control that turns one whose panel is closed: heard at once where the block runs live, written as one step of
/// Undo when the control rests. On the window's thread.
/// </summary>
/// <param name="song">Gives the song, or null.</param>
/// <param name="sets">Gives what the keys play from a sound set, or null: while a set is chosen a block of its way is turned for now, in the set and never in a song (plan decision C).</param>
public sealed class SongKnobs(Func<SongDocument?> song, Func<SoundSetState?>? sets = null)
{
    private static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(450);
    private readonly Dictionary<string, IReadOnlyList<LaunchkeyParameter>> blocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (LearnTarget Target, SongDocument Song, LaunchkeyWrite Write, double Place)> turning = new(StringComparer.Ordinal);
    private AmpleDocument? madeOf;
    private int taken = KnobTape.Ended;

    /// <summary>Gets or sets where the song is, in bars from 1: a knob on a curve starts at the value there.</summary>
    internal static Func<double> SongBar { get; set; } = () => 1;
    private DispatcherTimer? timer;

    /// <summary>Gets the song as it was read last, or null: another one can have other blocks and ranges.</summary>
    public AmpleDocument? Document => song()?.Parsed;

    /// <summary>Whether the song has a block.</summary>
    /// <param name="block">The name.</param>
    /// <returns>True when it is there, when no song is shown, and for a tracker file, which is known by its path and is no part of a song.</returns>
    public bool HasBlock(string block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.EndsWith(".ampletracker", StringComparison.OrdinalIgnoreCase) || song()?.Parsed is not { } doc || doc.Blocks.Any(b => b.Name == block);
    }

    /// <summary>The parameter a knob of the chosen block turns now.</summary>
    /// <param name="knob">The knob, 1 to 8.</param>
    /// <returns>The parameter, or null.</returns>
    public LearnTarget? Chosen(int knob)
    {
        if (OfSet(null) is { } inSet && inSet.Doc.Blocks.FirstOrDefault(b => b.Name == inSet.Instrument) is { } played)
        {
            IReadOnlyList<LaunchkeyParameter> page = LaunchkeyPages.PageOf(played.Type, LaunchkeyParameters.OfBlock(inSet.Doc, inSet.Spec, played.Name));
            return knob < 1 || knob > page.Count ? null : new LearnTarget(played.Name, LaunchkeyPages.NameOf(page[knob - 1]));
        }

        if (song()?.SelectedNode is not { } node || Of(node.Name) is not { } all || knob < 1) return null;
        IReadOnlyList<LaunchkeyParameter> found = LaunchkeyPages.PageOf(node.Type, all);   // the same eight as on a Launchkey
        return knob > found.Count ? null : new LearnTarget(node.Name, LaunchkeyPages.NameOf(found[knob - 1]));
    }

    /// <summary>What a mapping turns now: a flat option of a block that has sections since then is the one in its section.</summary>
    /// <param name="target">The parameter, as the mapping has it.</param>
    /// <returns>The parameter; null when the block reads nothing in its place.</returns>
    public LearnTarget? Home(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.IsGlobal || target.Name.Contains('.', StringComparison.Ordinal)) return target;
        (AmpleDocument? doc, SpecData? spec) = OfSet(target.Block) is { } inSet ? (inSet.Doc, inSet.Spec) : (song()?.Parsed, song()?.Spec);
        if (doc is null || spec is null || doc.Blocks.FirstOrDefault(b => b.Name == target.Block) is not { Sections.Count: > 0 } node) return target;
        return LaunchkeySections.HomeOf(node, ComponentTemplates.For(doc, node, spec), target.Name) is { } name ? target with { Name = name } : null;
    }

    /// <summary>Where a parameter is, or null when the song has none that can be turned.</summary>
    /// <param name="target">The parameter.</param>
    /// <returns>0 to 1.</returns>
    public double? Place(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (OfSet(target.Block) is { } placed) return placed.State.HeldOf(target.Block, target.Name)?.Norm ?? Find(target)?.Knob.Norm;
        return turning.TryGetValue(target.Key, out (LearnTarget Target, SongDocument Song, LaunchkeyWrite Write, double Place) now) ? now.Place
            : (OnCurve(target) ?? Find(target)?.Knob)?.Norm;
    }

    /// <summary>The value of a parameter as text, or null.</summary>
    /// <param name="target">The parameter.</param>
    /// <returns>The value with its unit.</returns>
    public string? Text(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (OfSet(target.Block) is { } shownSet) return shownSet.State.HeldOf(target.Block, target.Name)?.Text ?? Find(target)?.Knob.Text;
        return turning.TryGetValue(target.Key, out (LearnTarget Target, SongDocument Song, LaunchkeyWrite Write, double Place) now) ? now.Write.Text : (OnCurve(target) ?? Find(target)?.Knob)?.Text;
    }

    /// <summary>The value of a parameter as the song writes it (one item for a list of the mixer), or null.</summary>
    /// <param name="target">The parameter.</param>
    /// <returns>The text.</returns>
    public string? Item(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        LaunchkeyWrite? write = turning.TryGetValue(target.Key, out (LearnTarget Target, SongDocument Song, LaunchkeyWrite Write, double Place) now) ? now.Write
            : Find(target) is { } parameter ? parameter.At(parameter.Knob.Norm) : null;
        return write?.Item ?? write?.Value;
    }

    /// <summary>Whether a parameter is only on or off.</summary>
    /// <param name="target">The parameter.</param>
    /// <returns>True for a switch.</returns>
    public bool IsSwitch(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return Find(target) is { } parameter && (parameter.At(0).Text, parameter.At(1).Text) is ("off", "on") && parameter.At(0.49).Text == "off";
    }

    /// <summary>The values of a parameter, or null for a choice of words and for a block that is not there.</summary>
    /// <param name="target">The parameter.</param>
    /// <returns>The range.</returns>
    public ParameterRange? Range(LearnTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        AmpleDocument doc;
        SpecData spec;
        if (OfSet(target.Block) is { } inSet) (doc, spec) = (inSet.Doc, inSet.Spec);
        else if (song() is { Parsed: { } own0 } shown0) (doc, spec) = (own0, shown0.Spec);
        else return null;
        if (doc.Blocks.FirstOrDefault(b => b.Name == target.Block) is not { } node) return null;
        if (SongValues.RangeOf(doc, spec, target) is { } own) return own;
        if (ComponentTemplates.For(doc, node, spec) is not { } template || !template.ParameterSpecs.TryGetValue(target.Name, out TemplateParameterSpec? p)) return null;
        if (p.Kind != "number" || p.Min is not double lo || p.Max is not double hi || hi <= lo) return null;
        string unit = p.Unit ?? string.Empty;
        return new ParameterRange(lo, hi, unit, EffectPanels.Decimals(node.Type, p.Name, unit, lo, p.Step), LaunchkeyParameters.IsLog(lo, hi));
    }

    /// <summary>Turns a parameter.</summary>
    /// <param name="target">The parameter.</param>
    /// <param name="place">0 to 1.</param>
    /// <returns>False when the song has no such parameter.</returns>
    public bool Turn(LearnTarget target, double place)
    {
        ArgumentNullException.ThrowIfNull(target);
        Forget();
        if (OfSet(target.Block) is { } inSet) return TurnSet(inSet.State, target, place);
        if (song() is not { } shown || Find(target) is not { } parameter) return false;
        LaunchkeyWrite write = parameter.At(place);
        turning[target.Key] = (target, shown, write, Math.Clamp(place, 0, 1));
        if (!shown.IsReadOnly && write.SendDb is null) FuseChainHost.Preview(write.Block, write.Name, Together(shown, write));   // a read-only song says no when it lands
        timer ??= Timer();
        timer.Stop();
        timer.Start();
        return true;
    }

    /// <summary>Writes what was turned into its song: a step of Undo for each value.</summary>
    public void Land()
    {
        timer?.Stop();
        Forget();
        List<(LearnTarget Target, SongDocument Song, LaunchkeyWrite Write, double Place)> done = [.. turning.Values];
        turning.Clear();
        foreach ((LearnTarget target, SongDocument into, LaunchkeyWrite write, double place) in done)
        {
            // while a take listens the song keeps the old value: the knob would jump back to it
            if (KnobTape.IsOpen && write.SendDb is null) turning[target.Key] = (target, into, write, place);
        }

        foreach ((LearnTarget target, SongDocument into, LaunchkeyWrite turned, double place) in done)
        {
            // back where it began: nothing is written, and a curve is followed again
            if (!KnobTape.IsOpen && turned.SendDb is null && Find(target) is { } before && Math.Abs(before.Knob.Norm - place) < 1e-9)
            {
                KnobTape.Back(turned.Block, turned.Name);
                continue;
            }

            // a value that is a part of a list or of a range is worked out again from the song as it is now: its neighbour can have landed a moment ago
            LaunchkeyWrite? write = turned.Item is null && !target.Name.Contains('.', StringComparison.Ordinal) ? turned : SongValues.Find(into.Model, into.Spec, target)?.At(place);
            if (write is null || into.Model.Blocks.All(b => b.Name != write.Block)) continue;
            if (write.SendDb is { } level)
            {
                into.EditSong((text, context) => SendEdits.Level(text, context, write.Block, write.Lane, write.Name, level), $"{target.Label} {write.Text}");
            }
            else
            {
                into.SetParameter(write.Block, write.Name, write.Value);
            }
        }
    }

    // what was turned in a take that has ended is in the take: nothing is written for it, and the knob shows the song again
    private void Forget()
    {
        if (taken == KnobTape.Ended) return;
        taken = KnobTape.Ended;
        turning.Clear();
    }

    // the value of a knob on a parameter with a curve: what it was turned to, else what the curve has where the song is; null for a plain value
    private LaunchkeyKnob? OnCurve(LearnTarget target)
    {
        if (song() is not { Parsed: { } doc } shown || doc.Blocks.FirstOrDefault(b => b.Name == target.Block) is not { } node) return null;
        TemplateSpec? template = BlockTemplates.Of(doc, node, doc.Spec ?? shown.Spec);
        string? own = SongValues.OwnOf(node, target.Name);
        string name = own ?? target.Name;   // "gain 2" of a mixer is written as gain2
        string unit = CurveTargets.Find(template, name)?.Unit ?? string.Empty;
        string? held = KnobTape.ValueOf(target.Block, name) ?? CurveTurns.ValueOf(target.Block, name);
        if (held is null && !AutomationModel.IsAutomation(CurveCalls.Canonical(CurveTargets.Written(node, name) ?? string.Empty))) return null;
        double? now = held is not null ? CurveTargets.PlainNumber(held, unit) : CurvePlace.ValueAt(doc, shown.Spec, target.Block, name, SongBar());
        if (now is not { } value) return null;
        LaunchkeyKnob? knob = own is not null || target.Name.Contains('.', StringComparison.Ordinal) ? SongValues.Find(doc, shown.Spec, target, value)?.Knob
            : Range(target) is { } range ? new(target.Key, target.Block, target.Name, range.PlaceOf(value), range.TextOf(range.PlaceOf(value))) : null;
        return knob is not null && held is not null ? knob with { Text = held } : knob;
    }

    // a block of the sound set that plays: what the song of the set has now, with the values changed on this sound
    private (AmpleDocument Doc, SpecData Spec, string Instrument, SoundSetState State)? OfSet(string? block)
    {
        if (sets?.Invoke() is not { IsOn: true, Set: { } set, Block: { } instrument } state || song() is not { } shown) return null;
        AmpleDocument doc = set.Document;
        if (block is not null && !LiveSong.ChainOf(doc, instrument, out _).Contains(block)) return null;   // a block of the own song
        return (doc, doc.Spec ?? shown.Spec, instrument, state);
    }

    // heard at once and kept for this sound only; the song of the set is not written
    private bool TurnSet(SoundSetState state, LearnTarget target, double place)
    {
        if (Find(target) is not { } parameter) return false;
        LaunchkeyWrite write = parameter.At(place);
        return write.SendDb is null && parameter.Knob.Title != "Curve" && state.Edit(write.Block, write.Name, write.Value, Math.Clamp(place, 0, 1), write.Text) is null;
    }

    // two faders of one mixer that turn at once are one list for the ear
    private string Together(SongDocument shown, LaunchkeyWrite write) => write.Item is null ? write.Value : SongValues.WithItems(
        write.List, write.Fallback, turning.Values.Where(t => ReferenceEquals(t.Song, shown) && t.Write.Block == write.Block && t.Write.Name == write.Name && t.Write.Item is not null)
            .Select(t => (t.Write.Lane, t.Write.Item!)));

    private DispatcherTimer Timer()
    {
        DispatcherTimer made = UiTurn.Rest(Rest);
        made.Tick += (_, _) => Land();
        return made;
    }

    // a switch, a lane and an option in a section first: on is the high end there, whatever the order of the words
    private LaunchkeyParameter? Find(LearnTarget target) =>
        OfSet(target.Block) is { } inSet
            ? SongValues.Find(inSet.Doc, inSet.Spec, target) ?? LaunchkeyParameters.OfBlock(inSet.Doc, inSet.Spec, target.Block).FirstOrDefault(p => LaunchkeyPages.NameOf(p) == target.Name)
            : song() is { Parsed: { } doc } shown && SongValues.Find(doc, shown.Spec, target) is { } own ? own : Of(target.Block)?.FirstOrDefault(p => LaunchkeyPages.NameOf(p) == target.Name);

    private IReadOnlyList<LaunchkeyParameter>? Of(string block)
    {
        if (song() is not { Parsed: { } doc } shown) return null;
        if (!ReferenceEquals(doc, madeOf))
        {
            blocks.Clear();
            madeOf = doc;
        }

        if (!blocks.TryGetValue(block, out IReadOnlyList<LaunchkeyParameter>? found)) blocks[block] = found = LaunchkeyParameters.OfBlock(doc, shown.Spec, block);
        return found;
    }
}
