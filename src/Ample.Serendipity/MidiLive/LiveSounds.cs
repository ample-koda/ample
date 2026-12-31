using System.Globalization;
using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Audio.Midi;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>Which sound a target gets.</summary>
/// <param name="Block">The block of the song that plays, or null for the own sound or the General MIDI kit.</param>
/// <param name="Font">The SoundFont, for a block (or an own sound) that plays one; else null.</param>
/// <param name="Name">What is played, for a label.</param>
/// <param name="Instead">Why the chosen block does not play itself, or an empty text.</param>
public sealed record LiveSound(BlockNode? Block, LiveSoundFontChoice? Font, string Name, string Instead = "")
{
    /// <summary>Gets the sound set the block is of, or null for a block of the song that is open: Keep brings it from there.</summary>
    public SoundSet? Set { get; init; }
}

/// <summary>Chooses the live sound of a target from the song (plan M25, LK1 and LK3) and makes it. The choice reads text only; making it reads files.</summary>
public static class LiveSounds
{
    /// <summary>
    /// Gets or sets whether the own sounds of the keys and the kit are brought to one loudness (<see cref="Ample.Audio.Live.SoundLevel"/>: about -20 LUFS, peak at most
    /// -6 dBFS). On by default (owner, 2026-12-24); the numbers are in <c>plan/sound-levels.md</c>. The blocks of a song never take part: <c>FontOf</c> leaves it off.
    /// </summary>
    internal static bool EvenOwn { get; set; } = true;

    private const int MostSteps = 16;   // note effects between a clip and its instrument that are followed

    private static readonly HashSet<string> NoteTypes = new(StringComparer.Ordinal)
    {
        "midi-clip", "transpose", "chord", "quantize", "midi-humanize", "arpeggiator", "strum", "marbles", "fire",
    };

    /// <summary>Gets the block types a key plays as themselves.</summary>
    public static IReadOnlySet<string> Played { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "gm", "midi", "midi-render", "drums", "drum-voice", "synth", "bass", "piano", "guitar", "sampler", "mda-piano", "mda-epiano", "mda-dx10", "opl", "physical",
        "modal", "macro", "miauw", "delay-llama", "speech", "sequencer", "tracker", "plugin-instrument",
    };

    /// <summary>The blocks of a song that a key can play, in its order.</summary>
    /// <param name="doc">The song, or null.</param>
    /// <returns>The blocks.</returns>
    public static IReadOnlyList<BlockNode> InstrumentsOf(AmpleDocument? doc) => [.. doc?.Blocks.Where(b => !b.Skipped && Played.Contains(b.Type)) ?? []];

    /// <summary>The block that sounds when a block is chosen: itself when it is no note block, else the first one its notes reach.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <returns>The block, or null.</returns>
    public static BlockNode? PlayerOf(AmpleDocument? doc, string? block)
    {
        if (doc is null || block is null) return null;
        BlockNode? at = doc.Blocks.FirstOrDefault(b => b.Name == block && !b.Skipped);
        HashSet<string> seen = new(StringComparer.Ordinal);
        for (int step = 0; step < MostSteps && at is not null; step++)
        {
            if (!NoteTypes.Contains(at.Type)) return at;
            if (!seen.Add(at.Name)) return null;
            string name = at.Name;
            BlockNode[] readers = [.. doc.Blocks.Where(b => !b.Skipped && b.Froms.Any(f => f.Block == name))];
            at = readers.FirstOrDefault(b => !NoteTypes.Contains(b.Type)) ?? readers.FirstOrDefault();
        }

        return null;
    }

    /// <summary>Whether a block is drums.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a drum block and a SoundFont on the drum channel.</returns>
    public static bool IsDrums(BlockNode? block) => block is not null && (block.Type is "drums" or "drum-voice" || IsDrumFont(block));

    /// <summary>Chooses the sound of a target.</summary>
    /// <param name="target">Melody or drums.</param>
    /// <param name="doc">The song, or null.</param>
    /// <param name="block">The chosen block, or null.</param>
    /// <param name="ownProgram">The own General MIDI program.</param>
    /// <returns>The sound; the own sound (or the General MIDI kit) when the song has none for it.</returns>
    public static LiveSound Choose(LiveTarget target, AmpleDocument? doc, string? block, int ownProgram)
    {
        BlockNode? player = PlayerOf(doc, block);
        if (target == LiveTarget.Drums)
        {
            BlockNode? drums = IsDrums(player)
                ? player
                : doc?.Blocks.FirstOrDefault(b => !b.Skipped && b.Type == "drums") ?? doc?.Blocks.FirstOrDefault(b => !b.Skipped && IsDrumFont(b));
            return drums is null ? Kit() : Of(drums);
        }

        if (player is null) return block is null ? Own(ownProgram) : Own(ownProgram) with { Instead = $"{block} plays nothing" };
        return Played.Contains(player.Type) ? Of(player) : Own(ownProgram) with { Instead = $"{player.Name} ({player.Type}) is no instrument" };
    }

    /// <summary>
    /// Why the keys cannot play a block of the list, or null: a tracker whose plugins of this machine run for the song only. It can read the module, so it is asked
    /// outside the window's thread.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project, or null.</param>
    /// <returns>The reason.</returns>
    public static string? WhyNot(BlockNode block, string? projectRoot)
    {
        ArgumentNullException.ThrowIfNull(block);
        return TrackerKeys.WhyNot(block, projectRoot) is { } why ? $"{block.Name} (tracker) plays in the song only: {why}" : null;
    }

    /// <summary>The words for an instrument that could not be made.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The project, or null.</param>
    /// <param name="refused">What the maker said (<see cref="Ample.Audio.Streaming.TwinRefusal"/>), or null.</param>
    /// <returns>The text.</returns>
    public static string NotMade(BlockNode block, string? projectRoot = null, string? refused = null, string? lacks = null)
    {
        ArgumentNullException.ThrowIfNull(block);
        // samples that are not on this computer go first: the maker says nothing about them, or names every folder it looked in
        if ((lacks ?? Ample.Audio.Engine.SampleSet.MissingOf(block, projectRoot)) is { Length: > 0 } missing) return $"{block.Name} ({block.Type}): {missing}";
        return WhyNot(block, projectRoot) ?? (refused is null ? $"{block.Name} ({block.Type}) has no live sound" : $"{block.Name} ({block.Type}) has no live sound: {refused}");
    }

    /// <summary>The own sound of the keyboard.</summary>
    /// <param name="program">The General MIDI program, 0 to 127.</param>
    /// <returns>The sound.</returns>
    public static LiveSound Own(int program)
    {
        int p = Math.Clamp(program, 0, 127);
        return new LiveSound(null, new LiveSoundFontChoice(GmVoice.DefaultFile, 0, p, false, Even: EvenOwn), GmPrograms.NameOf(p));
    }

    /// <summary>The General MIDI kit, for a song without drums.</summary>
    /// <returns>The sound.</returns>
    public static LiveSound Kit() => new(null, new LiveSoundFontChoice(GmVoice.DefaultFile, 0, 0, true, Even: EvenOwn), "General MIDI kit");

    /// <summary>What a sound and its effects are made from: with the same key nothing is made again.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="way">The part of the song its notes go through, or null.</param>
    /// <param name="doc">The song.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="extra">What else decides it (the choice for the effects, the channel of a sequencer).</param>
    /// <param name="own">False for the key of the effects alone, in which the values of the instrument do not count (its name and what it is do).</param>
    /// <returns>The key.</returns>
    public static string KeyOf(LiveSound sound, AmpleDocument? way, AmpleDocument? doc, string projectRoot, int rate, string extra = "", bool own = true)
    {
        ArgumentNullException.ThrowIfNull(sound);
        List<string> parts = [rate.ToString(CultureInfo.InvariantCulture), projectRoot, extra, own ? sound.Font?.ToString() ?? string.Empty : string.Empty];
        if (sound.Block is { } block && doc is not null)
        {
            // song-clock-ok: a key has no place in the song, its sound is made with the tempo of bar 1
            parts.Add((doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture));
            parts.Add(AmpleVersions.Of(doc.Project).ToString(CultureInfo.InvariantCulture));
            // a running copy follows the rest
            if (!own) parts.Add(block.Type + " " + block.Name);
            else Write(block.Type == "plugin-instrument" ? Ample.Plugins.Standard.PluginFollow.Fixed(block, AmpleVersions.Of(doc.Project)) : block, parts);
            // a kit can take its voices from the drum-voice blocks of the song
            if (own && IsDrums(block)) foreach (BlockNode voices in doc.Blocks.Where(b => b.Type == "drum-voice" && !ReferenceEquals(b, block))) Write(voices, parts);
            foreach (BlockNode effect in (way?.Blocks ?? []).Where(b => b.Name != block.Name))
            {
                Write(effect, parts);
                foreach (FromLine f in effect.Froms) parts.Add(f.Block + "." + f.Output + ">" + f.Input);
            }
        }

        return System.Text.Json.JsonSerializer.Serialize(parts);
    }

    /// <summary>
    /// What comes after an instrument as the song writes it: the blocks of its way with their curves, and the controls that steer them with all they read.
    /// </summary>
    /// <param name="instrument">The instrument; its own values are not in it.</param>
    /// <param name="way">The way.</param>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <returns>The text.</returns>
    public static string WayText(string instrument, AmpleDocument way, AmpleDocument doc, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(doc);
        List<string> parts = [];
        HashSet<string> seen = new([instrument], StringComparer.Ordinal);
        Queue<(string Block, bool Steers)> todo = new(way.Blocks.Select(b => (b.Name, false)));
        while (todo.TryDequeue(out (string Block, bool Steers) at))
        {
            if (!seen.Add(at.Block) || doc.Blocks.FirstOrDefault(b => b.Name == at.Block) is not { } block) continue;
            Write(block, parts);
            foreach (FromLine f in block.Froms)
            {
                parts.Add(f.Block + "." + f.Output + ">" + f.Input + (f.Disabled ? " off" : string.Empty));
                if (at.Steers) todo.Enqueue((f.Block, true));
            }

            foreach (ControlLines.Line line in ControlLines.Of(block, spec)) todo.Enqueue((line.Block, true));
        }

        return System.Text.Json.JsonSerializer.Serialize(parts);
    }

    /// <summary>The drum-voice blocks a kit can take its voices from.</summary>
    /// <param name="block">The instrument.</param>
    /// <param name="doc">The song.</param>
    /// <returns>Their text; empty for another instrument.</returns>
    public static string KitText(BlockNode block, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<string> parts = [];
        if (IsDrums(block)) foreach (BlockNode voices in doc.Blocks.Where(b => b.Type == "drum-voice" && b.Name != block.Name)) Write(voices, parts);
        return string.Join('\n', parts);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<LiveSoundFontChoice, (int Program, double Gain)> Heard = new();

    private static volatile bool noPack;

    /// <summary>The General MIDI pack could not be read, so the built-in sounds are what the keys play.</summary>
    internal static void SayNoPack() => noPack = true;

    /// <summary>The sound of a font as a <c>gm</c> block writes it, at the level it was heard.</summary>
    /// <param name="sound">A sound with a font.</param>
    /// <returns>The font; without a gain when it was not played since the Studio started.</returns>
    public static TakeFont Written(LiveSound sound) => Written(sound, noPack);

    /// <summary>The same, told whether the General MIDI pack is missing (a test says it, so it does not depend on what other tests played).</summary>
    /// <param name="sound">A sound with a font.</param>
    /// <param name="packMissing">Whether the pack could not be read.</param>
    /// <returns>The font.</returns>
    internal static TakeFont Written(LiveSound sound, bool packMissing)
    {
        ArgumentNullException.ThrowIfNull(sound);
        LiveSoundFontChoice font = sound.Font ?? throw new ArgumentException("The sound has no font.", nameof(sound));
        bool known = Heard.TryGetValue(font, out (int Program, double Gain) heard);
        if (!known && packMissing && font.File == GmVoice.DefaultFile) return new TakeFont(font.Drum ? "built-in drums" : "built-in piano", string.Empty, 0, 0, font.Drum);
        int program = known ? heard.Program : font.Program;
        string name = font.Drum ? "General MIDI kit" : font.File == GmVoice.DefaultFile ? GmPrograms.NameOf(program) : sound.Name;
        return new TakeFont(name, font.File, font.Bank, program, font.Drum, known ? heard.Gain : null);
    }

    /// <summary>How much louder the pads play the kit of a drums block than a drum-voice block plays the same notes, in dB.</summary>
    /// <param name="drums">The block.</param>
    /// <param name="doc">The song.</param>
    /// <returns>The level of the kit, and that of a full hit over a full note.</returns>
    public static double KitGain(BlockNode drums, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(drums);
        ArgumentNullException.ThrowIfNull(doc);
        return LiveKitMaker.NotesGain(drums, DrumKitSources.VoiceBlocks(doc.Blocks));
    }

    /// <summary>Makes a sound (off the window's thread: it reads samples).</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="from">The song and what else it is made from.</param>
    /// <param name="take">The level and the channels the take of a SoundFont block has in the build, or null when they are not known.</param>
    /// <returns>The sound, or null when it cannot be made.</returns>
    public static LiveEngine? Make(LiveSound sound, LiveSource from, (double Level, bool Mono)? take = null)
    {
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentNullException.ThrowIfNull(from);
        try
        {
            if (sound.Block is { } pads && PadSoundEdits.IsOwnOnly(pads)) return PadsOf(pads, from);
            if (sound.Font is null) return sound.Block is { } block ? LiveMakers.Of(block, from) : null;
            LiveSoundFontChoice font = FontNow(sound.Font, sound, from, take);
            LiveSoundFont? made = from.Spec.Templates.TryGetValue("gm", out TemplateSpec? gm) ? LiveSoundFont.Load(font, gm, from.ProjectRoot, from.Rate) : null;
            if (made is not null && sound.Block?.Type != "gm") Heard[sound.Font] = (font.Program, made.RawGain);
            return made;
        }
#pragma warning disable CA1031 // a block that cannot be made live (a missing file, a value that does not read) plays the own sound instead; its build says what is wrong
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                Ample.Audio.Streaming.TwinRefusal.Say(ex.Message);
                return null;
            }

            // a fault of the program: its own text is for the log
            Ample.Audio.Streaming.TwinRefusal.Say("an unexpected error, see the Build Log");
            string name = sound.Block?.Name ?? string.Empty;
            if (FuseChainHost.OpenLog?.Invoke(name, "Live") is { } run)
            {
                run.Note("warn", $"The live sound could not be made: {ex.GetType().Name}: {ex.Message}", name);
                run.Close();
            }

            return null;
        }
    }

    /// <summary>A SoundFont that plays takes the new gain of its block, without being made again (not on the audio thread).</summary>
    /// <param name="playing">What plays.</param>
    /// <param name="sound">The sound of the block now.</param>
    /// <param name="from">As in <see cref="Make"/>.</param>
    /// <param name="take">As in <see cref="Make"/>.</param>
    /// <returns>False when more than the gain changed: the sound has to be made.</returns>
    public static bool Follow(LiveSoundFont playing, LiveSound sound, LiveSource from, (double Level, bool Mono)? take)
    {
        ArgumentNullException.ThrowIfNull(playing);
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentNullException.ThrowIfNull(from);
        // the file of a midi block says its program: reading it is making it
        if (sound.Font is not { } written || sound.Block is null or { Type: "midi" }) return false;
        LiveSoundFontChoice font = FontNow(written, sound, from, take);
        if (!playing.Follow(font)) return false;
        if (sound.Block.Type != "gm") Heard[written] = (font.Program, playing.RawGain);
        return true;
    }

    private static LiveSoundFontChoice FontNow(LiveSoundFontChoice font, LiveSound sound, LiveSource from, (double Level, bool Mono)? take)
    {
        if (sound.Block is { Type: "midi" } midi) font = font with { Program = FirstProgram(from.ProjectRoot, midi) };
        return take is { } known ? font with { Level = known.Level, Mono = known.Mono } : font;
    }

    // a block with own sounds only: the other pads keep the General MIDI kit they had before the first file came
    private static LivePads? PadsOf(BlockNode pads, LiveSource from)
    {
        if ((Make(Kit(), from) ?? BuiltIn(drums: true, from.Spec, from.Rate)) is not { } others) return null;
        LiveEngine? kit = null;
        try
        {
            kit = LiveMakers.Of(pads, from);
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // a file that is gone or cannot be read: its pad is silent, the others play on
        }

        // the notes that General MIDI has no drum for are those of sound files, also when there is none now
        return new LivePads(kit as LiveKit, others, Enumerable.Range(PadSoundEdits.First, PadSoundEdits.Last - PadSoundEdits.First + 1));
    }

    /// <summary>A sound that needs no pack: the built-in piano or drums, for a machine without the General MIDI pack.</summary>
    /// <param name="drums">Whether it is the drums.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The sound, or null.</returns>
    public static LiveEngine? BuiltIn(bool drums, SpecData spec, int rate)
    {
        BlockNode block = new() { Type = drums ? "drums" : "piano", Name = "live", RawName = "live" };
        return Make(new LiveSound(block, null, block.Type), new LiveSource(new AmpleDocument { Blocks = [block] }, spec, string.Empty, rate));
    }

    private static LiveSound Of(BlockNode block) => new(block, block.Type is "gm" or "midi" or "midi-render" ? FontOf(block) : null, block.Name);

    private static bool IsDrumFont(BlockNode block) => block.Type == "gm" && Number(block, "channel", -1, 15) == 9;

    private static LiveSoundFontChoice FontOf(BlockNode block)
    {
        bool drum = IsDrumFont(block), midi = block.Type == "midi";   // the file of a midi block is its MIDI file; it plays the General MIDI pack
        string file = midi ? string.Empty : Text(block, "file");
        return new LiveSoundFontChoice(
            file.Length > 0 ? file : GmVoice.DefaultFile,
            midi || drum ? 0 : Number(block, "bank", 0, 16383),
            midi ? 0 : Number(block, "program", 0, 127),
            drum,
            Plain(Text(block, "gain")),
            Text(block, "level") == "raw");
    }

    // a gain that is a curve has no one value: 0 dB live
    private static string Plain(string gain) => gain.Contains('(', StringComparison.Ordinal) ? string.Empty : gain;

    // the instrument of a MIDI file under the keys: that of the first channel that plays notes and is not the drums
    private static int FirstProgram(string projectRoot, BlockNode midi)
    {
        if (BuiltInRenderers.MidiFile(projectRoot, midi) is not { } path) return 0;
        SmfFile file = SmfReader.Parse(BuiltInRenderers.ReadMidiFile(path), SmfLimits.Standard);
        SmfEvent[] events = [.. file.Tracks.SelectMany(t => t.Events).OrderBy(e => e.Tick)];
        if (events.FirstOrDefault(e => e.Kind == SmfEventKind.NoteOn && e.Channel != 9 && e.Data2 > 0) is not { } first) return 0;
        SmfEvent? program = events.LastOrDefault(e => e.Kind == SmfEventKind.ProgramChange && e.Channel == first.Channel && e.Tick <= first.Tick);
        return Math.Clamp(program?.Data1 ?? 0, 0, 127);
    }

    private static string Text(BlockNode block, string name) =>
        block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? string.Empty;

    private static int Number(BlockNode block, string name, int fallback, int most)
    {
        bool read = int.TryParse(Text(block, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n);
        return read && n >= 0 && n <= most ? n : fallback;
    }

    private static void Write(BlockNode block, List<string> parts)
    {
        parts.Add(block.Type + " " + block.Name);
        foreach (Parameter p in Sorted(block.Parameters)) parts.Add(p.Name + " " + p.Value.Trim().Trim('"'));
        foreach (SectionNode s in block.Sections.SelectMany(s => s.All().Prepend(s)))
        {
            parts.Add(s.Path);
            foreach (Parameter p in Sorted(s.Parameters)) parts.Add(p.Name + " " + p.Value.Trim().Trim('"'));
        }

        if (block.Blob is { } blob) parts.Add(blob);
    }

    // the line a value stands on says nothing about the sound: a knob that was heard and then written is the same one. Of one name the order stays
    private static IEnumerable<Parameter> Sorted(IEnumerable<Parameter> values) => values.OrderBy(p => p.Name, StringComparer.Ordinal);
}
