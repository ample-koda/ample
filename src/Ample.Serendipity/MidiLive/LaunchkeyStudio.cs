using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>
/// The Studio as the Launchkey sees it (M25, LK8): the song that is shown, its chosen block, its mixer, and Perform when it is open. Used on the window's thread.
/// </summary>
/// <param name="song">Gives the song that is shown, or null.</param>
/// <param name="perform">Gives the Perform window, or null while it is not open.</param>
/// <param name="setLoop">Sets the loop of the song, as a drag on the ruler does.</param>
/// <param name="position">Gives the place of the playhead in beats.</param>
public sealed class LaunchkeyStudio(Func<SongDocument?> song, Func<ILaunchkeyClips?> perform, Action<LoopRange> setLoop, Func<double> position) : ILaunchkeyStudio
{
    private readonly Dictionary<LaunchkeyKnobPage, IReadOnlyList<LaunchkeyParameter>> pages = [];
    private readonly Dictionary<LaunchkeyKnobPage, IReadOnlyList<LaunchkeyKnob>> knobs = [];
    private readonly Dictionary<string, LaunchkeyParameter> byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (double Norm, string Text)> held = [];   // what was turned in the take that listens: the song still has the old value
    private int taken = KnobTape.Ended;
    private AmpleDocument? madeOf;
    private string? madeFor;
    private string? lastPlayed;   // the instrument of the song that was chosen last

    /// <summary>Gets or sets the drum of a pad, by the note it sends.</summary>
    public Func<int, int> Drums { get; set; } = note => note;

    /// <summary>Gets or sets the look of a pad that is not simply its drum, by the note it sends.</summary>
    public Func<int, DrumLook?> Looks { get; set; } = _ => null;

    /// <inheritdoc/>
    public DrumLook? LookOf(int note) => Looks(note);

    /// <inheritdoc/>
    public int DrumOf(int note) => Drums(note);

    /// <inheritdoc/>
    public string? Block => song()?.SelectedNode is { } node ? Screens.PixelFont.IsReadable(node.Name) ? node.Name : node.Type : null;   // a name of only emoji: its type

    /// <summary>Gets or sets what gives the name of the own sound while the keys play it, or null.</summary>
    public Func<string?> OwnSound { get; set; } = () => null;

    /// <inheritdoc/>
    public string? Song => song() is { } shown ? Readable(System.IO.Path.GetFileNameWithoutExtension(shown.Path)) : null;

    /// <inheritdoc/>
    public string? Sound => Readable(OwnSound());

    /// <inheritdoc/>
    // song-clock-ok: the display and the first loop count in bars of the first meter
    public double BeatsPerBar => song()?.Parsed?.Project?.BeatsPerBar ?? 4;

    /// <inheritdoc/>
    public LaunchkeySet? Clips => perform()?.LaunchkeyClips();

    /// <summary>Gets or sets what gives the parameter that an encoder (0 to 7) has in MIDI Learn, or null.</summary>
    public Func<int, LaunchkeyKnob?> MappedKnob { get; set; } = _ => null;

    /// <summary>Gets or sets what gives the General MIDI program of the own sound.</summary>
    public Func<int> OwnProgram { get; set; } = () => 0;

    /// <summary>Gets or sets what sets it: the next key plays it.</summary>
    public Action<int> UseOwnProgram { get; set; } = _ => { };

    /// <inheritdoc/>
    public LaunchkeyKnob? Mapped(int encoder) => MappedKnob(encoder);

    /// <summary>Gets or sets what gives the volume of the keys (true) or that of the Studio.</summary>
    public Func<bool, LaunchkeyVolume?> VolumeOf { get; set; } = _ => null;

    /// <summary>Gets or sets what sets one of them, in dB.</summary>
    public Action<bool, double> UseVolume { get; set; } = (_, _) => { };

    /// <inheritdoc/>
    public LaunchkeyVolume? Volume(bool keys) => VolumeOf(keys);

    /// <inheritdoc/>
    public void SetVolume(bool keys, double db) => UseVolume(keys, db);

    /// <summary>Gets or sets what gives the take in the review, or null.</summary>
    public Func<LaunchkeyTake?> TakeNow { get; set; } = () => null;

    /// <summary>Gets or sets what plays the take in the review, or stops it.</summary>
    public Func<bool> PlayTake { get; set; } = () => false;

    /// <inheritdoc/>
    public LaunchkeyTake? Take => TakeNow();

    /// <inheritdoc/>
    public bool ToggleTake() => PlayTake();

    /// <inheritdoc/>
    public IReadOnlyList<LaunchkeyKnob> Knobs(LaunchkeyKnobPage page)
    {
        SongDocument? shown = song();
        AmpleDocument? doc = shown?.Parsed;
        string? block = shown?.SelectedNode?.Name;
        if (!ReferenceEquals(doc, madeOf) || block != madeFor)
        {
            pages.Clear();
            knobs.Clear();
            (madeOf, madeFor) = (doc, block);
            if (LiveSounds.PlayerOf(doc, block)?.Name is { } played && LiveSounds.InstrumentsOf(doc).Any(b => b.Name == played)) lastPlayed = played;
        }

        if (page == LaunchkeyKnobPage.Plugin && block is null && OwnSound() is not null) return LaunchkeySounds.Own(OwnProgram());   // the keys play the own sound
        if (knobs.TryGetValue(page, out IReadOnlyList<LaunchkeyKnob>? made)) return Held(made);
        IReadOnlyList<LaunchkeyParameter> found = shown is null ? [] : page switch
        {
            LaunchkeyKnobPage.Mixer => LaunchkeyParameters.Volumes(doc, shown.Spec),
            LaunchkeyKnobPage.Sends => LaunchkeyParameters.Sends(doc, shown.Spec),
            _ => LaunchkeyPages.PageOf(shown.SelectedNode?.Type ?? string.Empty, LaunchkeyParameters.OfBlock(doc, shown.Spec, block)),
        };
        if (page == LaunchkeyKnobPage.Plugin && LaunchkeySounds.Kit(doc?.Blocks.FirstOrDefault(b => b.Name == block)) is { } kit) found = [kit, .. found];
        pages[page] = found;
        if (byKey.Count > 2000) byKey.Clear();
        foreach (LaunchkeyParameter parameter in found) byKey[parameter.Knob.Key] = parameter;   // a turn is written after another block was chosen too
        return Held(knobs[page] = [.. found.Select(p => p.Knob)]);
    }

    private IReadOnlyList<LaunchkeyKnob> Held(IReadOnlyList<LaunchkeyKnob> made)
    {
        if (taken != KnobTape.Ended) held.Clear();
        taken = KnobTape.Ended;
        return held.Count == 0 ? made : [.. made.Select(k => held.TryGetValue(k.Key, out (double Norm, string Text) now) ? k with { Norm = now.Norm, Text = now.Text } : k)];
    }

    /// <inheritdoc/>
    public string? Turn(string key, double norm, bool final)
    {
        if (LaunchkeySounds.Turned(key, norm, OwnProgram()) is { } program)
        {
            if (program != OwnProgram()) UseOwnProgram(program);
            return LaunchkeySounds.Own(program).First(k => k.Key == key).Text;
        }

        if (song() is not { } shown || !byKey.TryGetValue(key, out LaunchkeyParameter? parameter)) return null;
        LaunchkeyWrite write = parameter.At(norm);
        if (shown.Parsed?.Blocks.Any(b => b.Name == write.Block) != true) return null;   // another song is shown, or the block is gone
        if (!final)
        {
            if (write.SendDb is null && parameter.Knob.Steps == 0) FuseChainHost.Preview(write.Block, write.Name, write.Value);   // heard at once when the block runs live
        }
        else if (write.SendDb is double level)
        {
            shown.EditSong(
                (text, context) => SendEdits.Level(text, context, write.Block, write.Lane, write.Name, level),
                $"{write.Block} input {(write.Lane + 1).ToString(CultureInfo.InvariantCulture)} {write.Name} {write.Text}");
        }
        else
        {
            shown.SetParameter(write.Block, write.Name, write.Value);
        }

        if (KnobTape.IsOpen && write.SendDb is null) held[key] = (Math.Clamp(norm, 0, 1), write.Text);
        return write.Text;
    }

    /// <inheritdoc/>
    public void Launch(string lane, string clip) => perform()?.LaunchkeyLaunch(lane, clip);

    /// <inheritdoc/>
    public void LaunchScene(string id) => perform()?.LaunchkeyScene(id);

    /// <inheritdoc/>
    public void StopClips() => perform()?.LaunchkeyStop();

    /// <inheritdoc/>
    public string? ChooseBlock(int step)
    {
        // the keys play the own sound: the buttons go through the General MIDI sounds, as the list in the panel does
        if (OwnSound() is not null)
        {
            int program = LaunchkeySounds.NextProgram(OwnProgram(), step);
            UseOwnProgram(program);
            return GmPrograms.NameOf(program);
        }

        if (song() is not { } shown || LiveSounds.InstrumentsOf(shown.Parsed) is not { Count: > 0 } blocks) return null;
        string[] names = [.. blocks.Select(b => b.Name)];
        string? now = LiveSounds.PlayerOf(shown.Parsed, shown.SelectedNode?.Name)?.Name;
        return Choose(shown, blocks, LaunchkeySounds.NextOf(names, now is not null && names.Contains(now) ? now : lastPlayed, step));
    }

    private static string Choose(SongDocument shown, IReadOnlyList<BlockNode> blocks, string name)
    {
        shown.SelectBlock(name);
        return Readable(name) ?? blocks.First(b => b.Name == name).Type;
    }

    /// <inheritdoc/>
    public bool? PlaysOwn => LiveSounds.InstrumentsOf(song()?.Parsed).Count == 0 ? null : OwnSound() is not null;

    /// <inheritdoc/>
    public string? SwapSound()
    {
        if (song() is not { } shown || LiveSounds.InstrumentsOf(shown.Parsed) is not { Count: > 0 } blocks) return null;
        if (OwnSound() is not null) return Choose(shown, blocks, LaunchkeySounds.BackTo([.. blocks.Select(b => b.Name)], lastPlayed)!);
        shown.SelectBlock(null);
        return GmPrograms.NameOf(OwnProgram());
    }

    /// <inheritdoc/>
    public string? MoveLoop(bool end, int steps)
    {
        if (song() is not { } shown) return null;
        LoopRange next = shown.Loop is { } loop ? MovedLoop(loop, end, steps) : FirstLoop(position(), BeatsPerBar);
        if (next != shown.Loop) setLoop(next);
        return "Bar " + (end ? next.End : next.Start).ToString(CultureInfo.InvariantCulture);
    }

    private static string? Readable(string? name) => !string.IsNullOrWhiteSpace(name) && Screens.PixelFont.IsReadable(name) ? name : null;

    /// <summary>A loop with one end moved by whole bars: it keeps at least one bar and starts at bar 1 or later.</summary>
    /// <param name="loop">The loop.</param>
    /// <param name="end">The end, else the start.</param>
    /// <param name="bars">The bars.</param>
    /// <returns>The new loop.</returns>
    public static LoopRange MovedLoop(LoopRange loop, bool end, int bars) => end
        ? loop with { End = Math.Max(loop.Start, loop.End + bars) }
        : loop with { Start = Math.Clamp(loop.Start + bars, 1, loop.End) };

    /// <summary>The loop that the first turn makes: the bar of the playhead.</summary>
    /// <param name="beats">The playhead.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The loop.</returns>
    public static LoopRange FirstLoop(double beats, double beatsPerBar)
    {
        int bar = (int)Math.Floor((Math.Max(0, beats) / Math.Max(1, beatsPerBar)) + 1e-9) + 1;
        return new LoopRange(bar, bar);
    }

    /// <inheritdoc/>
    public IReadOnlyList<LaunchkeySection> Sections =>
        song()?.Parsed is { } doc ? [.. SongSections.Read(doc.Lines).Select(s => new LaunchkeySection(s.Name, SongPlaces.QuartersAt(doc.Project, s.At)))] : [];

    /// <inheritdoc/>
    public string? Zoom(int steps)
    {
        if (song() is not { } shown || steps == 0) return null;
        shown.ZoomArrangement(steps);
        return steps > 0 ? "In" : "Out";
    }

    /// <inheritdoc/>
    public void SetTempo(int bpm) => song()?.SetSongTempo(bpm.ToString(CultureInfo.InvariantCulture));
}
