using System.Globalization;

namespace Ample.Language;

/// <summary>A sound of a SoundFont as a <c>gm</c> block writes it.</summary>
/// <param name="Name">What a person calls it: the program, the kit or the file.</param>
/// <param name="File">The file (the General MIDI pack is not written), or empty for the piano or the drums of the engine.</param>
/// <param name="Bank">The bank.</param>
/// <param name="Program">The program, 0 to 127.</param>
/// <param name="Drum">Whether it is a kit (the drum channel).</param>
/// <param name="Gain">The gain in dB above the level of the font at which it was heard, or null when that is not known.</param>
public sealed record TakeFont(string Name, string File, int Bank, int Program, bool Drum, double? Gain = null);

/// <summary>A hit of a take on a kit of samples.</summary>
/// <param name="Bar">The bar of the clip, from 1.</param>
/// <param name="Part">Where in the bar: 0 is its start, 1 the next bar.</param>
/// <param name="Voice">The voice of the kit that sounded.</param>
/// <param name="Velocity">The velocity, 1 to 127.</param>
public sealed record TakeHit(int Bar, double Part, string Voice, int Velocity);

/// <summary>What was played, for the way its clip gets the sound that was heard.</summary>
/// <param name="Drums">Whether it was played on the pads.</param>
/// <param name="Block">The block of the song that sounded, or null for a sound of the keyboard.</param>
/// <param name="Font">The sound of the keyboard; also used when the block takes no notes of a clip.</param>
/// <param name="At">The bar of the song where the clip starts.</param>
/// <param name="Bars">The bars of the clip.</param>
/// <param name="Placed">Whether the clip has a place in the song (<c>at … for …</c>); one without counts its bars from the start of the song.</param>
/// <param name="Curves">Whether the clip has controller curves of its own.</param>
public sealed record PlayedTake(bool Drums, string? Block, TakeFont Font, int At, int Bars, bool Placed, bool Curves)
{
    /// <summary>Gets the hits, for a drums block with a kit of samples: it plays a pattern and no notes.</summary>
    public IReadOnlyList<TakeHit> Hits { get; init; } = [];

    /// <summary>Gets how much louder, in dB, the pads played the kit of a <c>drums</c> block than a <c>drum-voice</c> block plays the same notes.</summary>
    public double KitGain { get; init; }
}

/// <summary>How a clip gets its sound.</summary>
public enum TakeWay
{
    /// <summary>The clip plays something already.</summary>
    Plays,

    /// <summary>The free input of the block that sounded.</summary>
    Connect,

    /// <summary>The block that sounded plays its own clip and this one, through a clip that merges both.</summary>
    Merge,

    /// <summary>A second block with the settings of the one that sounded, mixed with it.</summary>
    Second,

    /// <summary>A drum-voice block with the kit of the drums block that sounded.</summary>
    Kit,

    /// <summary>A second drums block with the kit of samples of the one that sounded: the hits are its pattern.</summary>
    Pattern,

    /// <summary>A <c>gm</c> block.</summary>
    Font,
}

/// <summary>What keeping a take does, before it is done.</summary>
/// <param name="Way">How the clip gets its sound.</param>
/// <param name="Words">What a person reads, without the clip: <c>lead</c>, <c>Acoustic Grand Piano &gt; mix</c>.</param>
/// <param name="Differs">What will sound different from what was heard, or null.</param>
public sealed record TakePlan(TakeWay Way, string Words, string? Differs = null);

/// <summary>
/// The home of a played take: a clip alone is silent, so the clip goes to the block that sounded, or to a new block with the sound that was heard, and that block to the
/// mixer or the master of the song. The notes, the settings and the levels that are there stay as they are.
/// </summary>
public static class TakeHome
{
    private const string PackFile = "pack:musescore-general";
    private const int StepsPerBar = 64;
    private const int MostSteps = 32;   // effects between the master and a mixer that are followed

    private static readonly string[] CurveNames = ["bend", "modwheel", "volume", "expression", "pan", "sustain", "reverb_send", "chorus_send", "cc"];
    private static readonly string[] SourceNames = ["notes", "melody", "chords"];
    private static readonly string[] PatternNames = ["pattern", "patterns", "song"];
    private static readonly string[] PatternWords = ["pattern", "patterns", "song", "swing", "humanize", "seed"];

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } = [new("take.connect", (text, op, ctx) => Connect(text, ctx, op.Text("clip"), TakeOf(op)))];

    /// <summary>What <see cref="Connect"/> will do.</summary>
    /// <param name="doc">The song, before or after the clip is in it.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="clip">The clip when it is in the song already, or null for a new one.</param>
    /// <param name="take">What was played.</param>
    /// <returns>The plan.</returns>
    public static TakePlan PlanOf(AmpleDocument doc, SpecData spec, string? clip, PlayedTake take)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(take);
        spec = doc.Spec ?? spec;
        if (clip is not null && doc.Blocks.Where(b => !b.Skipped && Reads(b, clip)).ToList() is { Count: > 0 } players)
        {
            return players.TrueForAll(b => b.Type == "drums") ? OfPattern(doc, players[0]) : new TakePlan(TakeWay.Plays, clip);
        }

        string mix = EndOf(doc, spec);
        if (Find(doc, take.Block) is not { } block)
        {
            string? gone = take.Block is null ? null : $"{take.Block} is not in this song: the take plays {take.Font.Name}.";
            return new TakePlan(TakeWay.Font, take.Font.Name + " > " + mix, gone);
        }

        if (block.Type == "drums")
        {
            string kit = Value(block, "kit") is { Length: > 0 } written ? written : "ample-circuit";
            return IsMade(kit) && block.Parameters.All(p => p.Name is not ("map" or "choke")) ? new TakePlan(TakeWay.Kit, "kit of " + block.Name) : OfPattern(doc, block);
        }

        if (NotesInput(spec, block) is not { } input)
        {
            // a midi or midi-render block plays its own file; its sound is a SoundFont, which a gm block plays as well
            string? differs = block.Type is "midi" or "midi-render" ? null : $"{block.Name} ({block.Type}) plays no clip: the take plays {take.Font.Name}.";
            return new TakePlan(TakeWay.Font, take.Font.Name + " > " + mix, differs);
        }

        if (!Covers(block, take)) return new TakePlan(TakeWay.Second, "copy of " + block.Name);
        if (block.Froms.All(f => f.Input != input)) return new TakePlan(TakeWay.Connect, block.Name);
        return Merges(doc, block, input, take) ? new TakePlan(TakeWay.Merge, block.Name + ", with its clip") : new TakePlan(TakeWay.Second, "copy of " + block.Name);
    }

    /// <summary>Gives a clip the sound that was heard and brings it to the master, as one new text.</summary>
    /// <param name="text">The song with the clip in it.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="take">What was played.</param>
    /// <returns>The new text, or why it was refused.</returns>
    public static SongEditResult Connect(string text, SongEditContext context, string clip, PlayedTake take)
    {
        ArgumentNullException.ThrowIfNull(take);
        EditSteps steps = new(text, context);
        TakePlan plan = PlanOf(steps.Doc, steps.Spec, clip, take);
        BlockNode? block = Find(steps.Doc, take.Block);
        switch (plan.Way)
        {
            case TakeWay.Plays:
                return SongEditResult.Of(text);
            case TakeWay.Connect:
                steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", block!.Name, NotesInput(steps.Spec, block)!));
                ToMaster(steps, block!.Name);
                break;
            case TakeWay.Merge:
                Merge(steps, block!, NotesInput(steps.Spec, block!)!, clip, take);
                ToMaster(steps, block!.Name);
                break;
            case TakeWay.Second:
                Second(steps, block!, NotesInput(steps.Spec, block!)!, clip, take);
                break;
            case TakeWay.Kit:
                Kit(steps, block!, clip, take.KitGain);
                break;
            case TakeWay.Pattern:
                Pattern(steps, block, clip, take);
                break;
            default:
                Font(steps, take.Font, clip);
                break;
        }

        SongEditResult made = steps.Result();
        return made.Ok ? made with { Summary = plan.Differs is null ? plan.Words : plan.Words + ". " + plan.Differs } : made;
    }

    /// <summary>Where new audio goes, in the words of a plan: the mixer, the master, or a new one.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The name, or "new master" or "new mixer".</returns>
    public static string EndName(AmpleDocument doc, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return EndOf(doc, doc.Spec ?? spec);
    }

    /// <summary>A song with a master: a block that is brought along gets its place in the mix in front of it.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <returns>The same text when the song has a master, else one with a new master.</returns>
    public static SongEditResult WithMaster(string text, SongEditContext context)
    {
        EditSteps steps = new(text, context);
        if (MasterOf(steps.Doc) is not null) return SongEditResult.Of(text);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "master", Free(d, "master")));
        return steps.Result();
    }

    /// <summary>Gives a clip to an instrument that was brought from another song: it plays this clip and nothing of its own.</summary>
    /// <param name="text">The song with the clip and the instrument in it.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="clip">The clip.</param>
    /// <param name="instrument">The instrument.</param>
    /// <param name="take">What was played.</param>
    /// <returns>The new text, with what will sound different as its summary; or why it was refused.</returns>
    public static SongEditResult Feed(string text, SongEditContext context, string clip, string instrument, PlayedTake take)
    {
        ArgumentNullException.ThrowIfNull(take);
        EditSteps steps = new(text, context);
        if (Find(steps.Doc, instrument) is not { } block) return SongEditResult.Refuse($"{instrument} is not in the song.");
        if (block.Type == "drums")
        {
            Emptied(steps, block);
            steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", instrument, "trigger"));   // it says where the pattern comes from
            WritePattern(steps, instrument, take);
            ToMaster(steps, instrument);
            SongEditResult kit = steps.Result();
            return kit.Ok ? kit with { Summary = OfPattern(steps.Doc, block).Differs } : kit;
        }

        if (NotesInput(steps.Spec, block) is not { } input) return SongEditResult.Refuse($"{instrument} ({block.Type}) plays no clip.");
        if (block.Type == "drum-voice") NoPattern(steps, instrument);
        if (block.Froms.Any(f => f.Input == input)) steps.Do(d => Edits.Disconnect(d, instrument, input));
        steps.Do(d => Edits.ClearParts(d, instrument));   // its places are bars of the other song, and it is silent outside them
        steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", instrument, input));
        ToMaster(steps, instrument);
        return steps.Result();
    }

    /// <summary>What <c>take.connect</c> would do, without a change: the page shows it before a take is kept.</summary>
    /// <param name="text">The song.</param>
    /// <param name="take">The fields of the edit; <c>clip</c> is left out for a clip that is not there yet.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <returns>The plan, or why the fields were refused.</returns>
    public static (TakePlan? Plan, string? Error) PlanOf(string text, System.Text.Json.JsonElement take, SongEditContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        SongEditOp op = new(take);
        try
        {
            return (PlanOf(context.Parse(text), context.Spec, op.TextOrNull("clip"), TakeOf(op)), null);
        }
        catch (SongEditFieldException ex)
        {
            return (null, ex.Message);
        }
    }

    // the fields of the edit as data (docs/song-edits.md)
    private static PlayedTake TakeOf(SongEditOp op)
    {
        SongEditOp font = op.ObjectOrNull("font") ?? throw new SongEditFieldException("font", "an object");
        TakeFont sound = new(
            font.Text("name"), font.TextOrNull("file") ?? string.Empty, Math.Clamp(font.WholeOrNull("bank") ?? 0, 0, 16383), Math.Clamp(font.WholeOrNull("program") ?? 0, 0, 127),
            font.FlagOrNull("drum") ?? false, font.NumberOrNull("gain"));
        int at = Math.Clamp(op.WholeOrNull("at") ?? 1, 1, 9999), bars = Math.Clamp(op.WholeOrNull("bars") ?? 1, 1, 512);
        return new PlayedTake(op.FlagOrNull("drums") ?? false, op.TextOrNull("block"), sound, at, bars, op.FlagOrNull("placed") ?? false, op.FlagOrNull("curves") ?? false)
        {
            KitGain = Math.Clamp(op.NumberOrNull("kitGain") ?? 0, -60, 12),
            Hits = [.. op.Objects("hits").Select(h => new TakeHit(h.Whole("bar"), h.Number("part"), VoiceOf(h.Text("voice")), h.Whole("velocity")))],
        };
    }

    // the name of a voice goes into the text of a pattern: letters, digits, - and _ only
    private static string VoiceOf(string name) =>
        IsVoice(name) ? name : throw new SongEditFieldException("voice", "the name of a voice");

    private static bool IsVoice(string name) =>
        name.Length is > 0 and < 64 && char.IsAsciiLetter(name[0]) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static BlockNode? Find(AmpleDocument doc, string? name) => name is null ? null : doc.Blocks.FirstOrDefault(b => b.Name == name && !b.Skipped);

    private static bool Reads(BlockNode block, string from) => block.Froms.Any(f => !f.Disabled && f.Block == from);

    private static string Value(BlockNode block, string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim() ?? string.Empty;

    // a drums block plays no notes of a clip, whatever its trigger input says
    private static string? NotesInput(SpecData spec, BlockNode block) =>
        block.Type != "drums" && spec.Templates.TryGetValue(block.Type, out TemplateSpec? template) ? template.Inputs.FirstOrDefault(i => i.Type == "midi")?.Name : null;

    // a kit that is made of voices: a drum-voice block plays the same ones
    private static bool IsMade(string kit) =>
        kit is "ample-circuit" or "808" or "909" or "chip" || kit.StartsWith("synth:", StringComparison.Ordinal) || kit.EndsWith(".ampledrum", StringComparison.OrdinalIgnoreCase);

    // an instrument with places of its own is silent outside them
    private static bool Covers(BlockNode block, PlayedTake take) =>
        block.Parts.Count == 0 || (take.Placed && block.Parts.Any(p => p.At <= take.At && p.At + p.Length >= take.At + take.Bars) && block.Parts.Count == 1);

    // whether the clip that feeds an input can be merged with another one and sound as it did: one clip, played once, without curves, in bars that are all alike
    private static bool Merges(AmpleDocument doc, BlockNode block, string input, PlayedTake take)
    {
        if (take.Curves || SongPlaces.Changes(doc.Project)) return false;
        FromLine from = block.Froms.First(f => f.Input == input);
        if (from.Disabled || Find(doc, from.Block) is not { Type: "midi-clip" } clip || clip.Parts.Count > 1 || clip.Parts.Any(p => p.Auto)) return false;
        if (clip.Parts.Count == 0 && !int.TryParse(BarsOf(clip), NumberStyles.None, CultureInfo.InvariantCulture, out _)) return false;
        string loop = Value(clip, "loop"), ppq = Value(clip, "ppq");
        return loop is "" or "off" && ppq is "" or "1000000" && SourceNames.Any(n => Value(clip, n).Length > 0) && !CurveNames.Any(n => Value(clip, n).Length > 0);
    }

    private static string BarsOf(BlockNode clip) => Value(clip, "bars") is { Length: > 0 } bars ? UnitValues.Bare(bars, "bars") : "8";

    private static void Merge(EditSteps steps, BlockNode block, string input, string clip, PlayedTake take)
    {
        BlockNode own = Find(steps.Doc, block.Froms.First(f => f.Input == input).Block)!;
        int ownAt = own.Parts.Count > 0 ? own.Parts[0].At : 1;
        int ownBars = own.Parts.Count > 0 ? own.Parts[0].Length : int.Parse(BarsOf(own), CultureInfo.InvariantCulture);
        int takeAt = take.Placed ? take.At : 1, at = Math.Min(ownAt, takeAt), bars = Math.Max(ownAt + ownBars, takeAt + take.Bars) - at;
        string merged = Free(steps.Doc, block.Name + "-notes");
        string Shifted(string name, int from) => Edits.Quote(name) + ".notes" + (from > at ? $" |> shift({N(from - at)}{(from - at == 1 ? "bar" : "bars")})" : string.Empty);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "midi-clip", merged));
        steps.Do(d => Edits.SetParameter(d, merged, "notes", $"{Shifted(own.Name, ownAt)} |> merge({Shifted(clip, takeAt)})", steps.Spec));
        steps.Do(d => Edits.SetParameter(d, merged, "bars", N(bars), steps.Spec));
        if (at > 1 || own.Parts.Count > 0) steps.Do(d => Edits.SetParts(d, merged, [new Part(at, bars, string.Empty)]));
        steps.Do(d => Edits.RewriteSource(d, block.Name, input, merged, "notes"));
    }

    private static void Second(EditSteps steps, BlockNode block, string input, string clip, PlayedTake take)
    {
        string copy = Free(steps.Doc, block.Name + "-take"), output = AudioOf(steps.Spec, block.Type);
        steps.Do(d => Edits.CopyBlock(d, block.Name, copy));
        if (block.Froms.Any(f => f.Input == input)) steps.Do(d => Edits.Disconnect(d, copy, input));
        if (block.Type == "drum-voice") NoPattern(steps, copy);

        if (block.Parts.Count > 0) steps.Do(d => Edits.SetParts(d, copy, [new Part(take.Placed ? take.At : 1, take.Bars, string.Empty)]));
        steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", copy, input));
        Beside(steps, block, copy, output);
    }

    // a copy goes where the first one goes, so the effects and the place in the mix of the first one are those of the copy too
    private static void Beside(EditSteps steps, BlockNode block, string copy, string output, double gain = 0)
    {
        ToMaster(steps, block.Name);
        (string Block, string Input)[] readers = [.. steps.Error is null
            ? steps.Doc.Blocks.SelectMany(b => b.Froms.Where(f => f.Block == block.Name && f.Output == output).Select(f => (b.Name, f.Input)))
            : []];
        string both = Free(steps.Doc, block.Name + "-both");
        AddMixer(steps, both, gain);
        steps.Do(d => Edits.Connect(d, steps.Spec, block.Name, output, both, "audio1"));
        steps.Do(d => Edits.Connect(d, steps.Spec, copy, "audio", both, "audio2"));
        foreach ((string reader, string into) in readers) steps.Do(d => Edits.RewriteSource(d, reader, into, both, "audio"));
    }

    // a drum-voice block without a pattern plays its notes only
    private static void NoPattern(EditSteps steps, string name)
    {
        foreach (string line in PatternNames)
        {
            steps.Do(d => d.Blocks.First(b => b.Name == name).Parameters.Any(p => p.Name == line) ? Edits.RemoveParameter(d, name, line) : EditResult.Of());
        }
    }

    private static void Kit(EditSteps steps, BlockNode drums, string clip, double gain)
    {
        string name = Free(steps.Doc, drums.Name + "-take");
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "drum-voice", name));
        steps.Do(d => Edits.SetParameter(d, name, "kit", Value(drums, "kit") is { Length: > 0 } kit ? kit : "ample-circuit", steps.Spec));
        NoPattern(steps, name);
        foreach (Parameter p in drums.Parameters.Where(p => p.Name is "channels" or "math"))
        {
            steps.Do(d => Edits.SetParameter(d, name, p.Name, p.Value, steps.Spec));
        }

        steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", name, "notes"));
        Beside(steps, drums, name, "audio", gain);
    }

    // a kit of samples, and one whose hits cut each other, plays a pattern only: a copy of the block with the hits on 64 steps a bar, each a quarter or half a step beside it
    private static void Pattern(EditSteps steps, BlockNode? drums, string clip, PlayedTake take)
    {
        string? name = steps.Doc.Blocks.FirstOrDefault(b => b.Type == "drums" && Reads(b, clip))?.Name;   // the same take, kept again
        if (name is null && drums is not null)
        {
            name = Free(steps.Doc, drums.Name + "-take");
            steps.Do(d => Edits.CopyBlock(d, drums.Name, name));
            Emptied(steps, drums, name);
            steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", name, "trigger"));   // it says where the pattern comes from
            Beside(steps, drums, name, "audio");
        }

        if (name is not null) WritePattern(steps, name, take);
    }

    // a drums block without its own pattern
    private static void Emptied(EditSteps steps, BlockNode drums, string? copy = null)
    {
        string name = copy ?? drums.Name;
        if (drums.Froms.Any(f => f.Input == "trigger")) steps.Do(d => Edits.Disconnect(d, name, "trigger"));
        foreach (string own in PatternWords.Where(n => drums.Parameters.Any(p => p.Name == n))) steps.Do(d => Edits.RemoveParameter(d, name, own));
    }

    private static void WritePattern(EditSteps steps, string name, PlayedTake take)
    {
        steps.Do(d => Edits.SetParameter(d, name, "pattern", PatternOf(take), steps.Spec));
        steps.Do(d => Edits.SetParameter(d, name, "steps", N(StepsPerBar), steps.Spec));
        steps.Do(d => Edits.SetParameter(d, name, "nudge", "25 %", steps.Spec));
        steps.Do(d => Edits.SetParameter(d, name, "bars", N(take.Bars), steps.Spec));
        // without a place it would come again to the end of the song
        steps.Do(d => Edits.SetParts(d, name, [new Part(take.Placed ? take.At : 1, take.Bars, string.Empty)]));
    }

    // a lane per voice: the strength 1 to 9, and < << > >> for a quarter and half a step beside it
    private static string PatternOf(PlayedTake take)
    {
        int all = take.Bars * StepsPerBar;
        SortedDictionary<string, string[]> lanes = new(StringComparer.Ordinal);
        foreach (TakeHit hit in take.Hits.OrderBy(h => h.Velocity))   // two hits of a voice in one step: the louder one stays
        {
            long quarters = (long)Math.Round((hit.Bar - 1 + hit.Part) * StepsPerBar * 4, MidpointRounding.AwayFromZero);
            int step = (int)Math.Floor((quarters + 1) / 4.0), beside = (int)(quarters - (step * 4L));   // -1 to 2
            if (step < 0 || step >= all || !IsVoice(hit.Voice)) continue;
            if (!lanes.TryGetValue(hit.Voice, out string[]? lane)) lanes[hit.Voice] = lane = [.. Enumerable.Repeat(".", all)];
            int strength = Math.Clamp((int)Math.Round(hit.Velocity * 9 / 127.0, MidpointRounding.AwayFromZero), 1, 9);
            lane[step] = "x" + N(strength) + beside switch { -1 => "<", 1 => ">", 2 => ">>", _ => string.Empty };
        }

        return "\"" + string.Join(' ', lanes.Select(l => l.Key + ":" + string.Concat(l.Value))) + "\"";
    }

    private static TakePlan OfPattern(AmpleDocument doc, BlockNode drums)
    {
        double most = SongPlaces.SecondsAt(doc.Project, 2) * 1000 / (StepsPerBar * 8);
        return new TakePlan(
            TakeWay.Pattern,
            "kit of " + drums.Name,
            $"This kit plays a pattern: {N(StepsPerBar)} steps a bar, each hit within {Math.Ceiling(most).ToString(CultureInfo.InvariantCulture)} ms.");
    }

    private static void Font(EditSteps steps, TakeFont font, string clip)
    {
        if (font.File.Length == 0)
        {
            // a machine without the General MIDI pack played the piano or the drums of the engine
            string own = Free(steps.Doc, font.Drum ? "drum-kit" : "piano");
            steps.Do(d => Edits.AddBlock(d, steps.Spec, font.Drum ? "drum-voice" : "piano", own));
            if (font.Drum) NoPattern(steps, own);
            steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", own, "notes"));
            ToMaster(steps, own);
            return;
        }

        string name = Free(steps.Doc, Slug(font.Name, font.Drum ? "drum-kit" : "played-sound"));
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "gm", name));
        List<(string Name, string Value)> values = [];
        if (font.File != PackFile) values.Add(("file", font.File));
        if (font.Bank > 0 && !font.Drum) values.Add(("bank", N(font.Bank)));
        if (font.Program > 0 || !font.Drum) values.Add(("program", N(font.Program)));
        if (font.Drum) values.Add(("channel", "9"));
        if (font.Gain is { } gain)
        {
            // the level that was heard: that of the font with this gain, whatever the loudest note of the take is
            values.Add(("level", "raw"));
            values.Add(("gain", Math.Round(Math.Clamp(gain, -24, 48), 1).ToString("0.#", CultureInfo.InvariantCulture) + " dB"));
        }

        foreach ((string key, string value) in values) steps.Do(d => Edits.SetParameter(d, name, key, value, steps.Spec));
        steps.Do(d => Edits.Connect(d, steps.Spec, clip, "notes", name, "notes"));
        ToMaster(steps, name);
    }

    // the audio of a block that nothing reads goes to the mixer of the song, or to its master
    private static void ToMaster(EditSteps steps, string block)
    {
        if (steps.Error is not null || Find(steps.Doc, block) is not { } node) return;
        string output = AudioOf(steps.Spec, node.Type);
        if (steps.Doc.Blocks.Any(b => !b.Skipped && b.Froms.Any(f => !f.Disabled && f.Block == block && f.Output == output))) return;
        if (Find(steps.Doc, MasterOf(steps.Doc)) is not { } master)
        {
            string made = Free(steps.Doc, "master");
            steps.Do(d => Edits.AddBlock(d, steps.Spec, "master", made));
            steps.Do(d => Edits.Connect(d, steps.Spec, block, output, made, "audio"));
            return;
        }

        if (MixerOf(steps.Doc, steps.Spec, master) is { } mixer)
        {
            int lane = SendEdits.FreeInput(mixer);
            SendEdits.Grow(steps, mixer.Name, lane + 1);
            steps.Do(d => Edits.Connect(d, steps.Spec, block, output, mixer.Name, SendEdits.Input(lane)));
            return;
        }

        string input = steps.Spec.Templates[master.Type].Inputs[0].Name;
        if (master.Froms.FirstOrDefault(f => f.Input == input) is not { } from)
        {
            steps.Do(d => Edits.Connect(d, steps.Spec, block, output, master.Name, input));
            return;
        }

        // the master plays one block: it plays a mixer of both
        string mix = Free(steps.Doc, "mix");
        AddMixer(steps, mix);
        steps.Do(d => Edits.Connect(d, steps.Spec, from.Block, from.RawOutput, mix, "audio1"));
        steps.Do(d => Edits.Connect(d, steps.Spec, block, output, mix, "audio2"));
        steps.Do(d => Edits.RewriteSource(d, master.Name, input, mix, "audio"));
    }

    private static void AddMixer(EditSteps steps, string name, double gain = 0)
    {
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "mixer", name));
        string gains = "\"0 " + Math.Round(gain, 1).ToString("0.#", CultureInfo.InvariantCulture) + "\"";
        foreach ((string key, string value) in (ReadOnlySpan<(string, string)>)[("inputs", "2"), ("gains", gains), ("pan", "\"c c\"")])
        {
            steps.Do(d => Edits.SetParameter(d, name, key, value, steps.Spec));
        }
    }

    // where new audio goes, in the words of the plan
    private static string EndOf(AmpleDocument doc, SpecData spec)
    {
        if (Find(doc, MasterOf(doc)) is not { } master) return "new master";
        if (MixerOf(doc, spec, master) is { } mixer) return mixer.Name;
        return master.Froms.Count == 0 ? master.Name : "new mixer";
    }

    private static string? MasterOf(AmpleDocument doc) => doc.Blocks.FirstOrDefault(b => b.Type == "master" && !b.Skipped)?.Name;

    // the mixer that plays into the master, through the effects of the whole song; one with a free or a possible lane
    private static BlockNode? MixerOf(AmpleDocument doc, SpecData spec, BlockNode master)
    {
        BlockNode at = master;
        for (int step = 0; step < MostSteps; step++)
        {
            string? input = spec.Templates.TryGetValue(at.Type, out TemplateSpec? template) ? template.Inputs.FirstOrDefault(i => i.Type == "audio")?.Name : null;
            if (at.Froms.FirstOrDefault(f => !f.Disabled && f.Input == input) is not { } from || Find(doc, from.Block) is not { } before) return null;
            if (before.Type is "mixer" or "bus") return SendEdits.FreeInput(before) < SendEdits.MostInputs ? before : null;
            at = before;
        }

        return null;
    }

    private static string AudioOf(SpecData spec, string type) => spec.Templates[type].Outputs.First(o => o.Type == "audio").Name;

    private static string Free(AmpleDocument doc, string root)
    {
        HashSet<string> names = [.. doc.Blocks.Select(b => b.Name)];
        string name = root;
        for (int k = 2; names.Contains(name); k++) name = $"{root}-{N(k)}";
        return name;
    }

    // Acoustic Grand Piano is acoustic-grand-piano
    private static string Slug(string name, string fallback)
    {
        string text = string.Join('-', new string([.. name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length > 0 && char.IsAsciiLetter(text[0]) ? text : fallback;
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
}
