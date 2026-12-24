using System.IO;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What sounded while a take was played, so that Keep can write it: the block of the song, or the own sound of the keyboard.</summary>
/// <param name="OwnProgram">The own General MIDI program of the keyboard.</param>
internal sealed record TakeSounds(int OwnProgram)
{
    /// <summary>Gets what gives the voice of a kit a pitch played, or null for a silent one.</summary>
    public Func<BlockNode, int, string?> Voice { get; init; } = (kit, pitch) =>
        PadSoundEdits.Of(kit).Any(s => s.Pitch == pitch) ? PadSoundEdits.VoiceOf(pitch) : pitch >= PadSoundEdits.First ? null : DrumNoteMap.Gm(pitch);

    /// <summary>Gets what gives a font as a block writes it, at the level it was heard.</summary>
    public Func<LiveSound, TakeFont> Font { get; init; } = LiveSounds.Written;

    /// <summary>Gets what gives the effects the keys did not go through, or null.</summary>
    public Func<LiveEffectsReport>? Effects { get; init; }

    /// <summary>Gets the file name of the song the take was played for, when it goes into another one; else null. A block of the same name there is not the block that sounded.</summary>
    public string? From { get; init; }

    /// <summary>Gets the song the take was played in, as it was then, or null when it is not known any more.</summary>
    public TakeOrigin? Origin { get; init; }

    /// <summary>Gets the blocks of that song that came into this one before.</summary>
    public IReadOnlyList<BroughtBlock> Brought { get; init; } = [];

    /// <summary>The block that Keep brings along from the song of the take: one of another song, or one that is not in this song any more.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="part">The part.</param>
    /// <returns>Its name there, or null when the sound is here, or is no block.</returns>
    public string? Brings(AmpleDocument doc, KeptPart part) =>
        Origin is { } origin && BlockOf(part) is { } block && Here(doc, block) is null && !(part.Sound?.Font is not null && origin.Find(block)?.Type is "midi" or "midi-render") ? block : null;

    /// <summary>Why a part cannot be kept with its sound, when its block is not here and cannot come along; never another sound in its place.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="part">The part.</param>
    /// <returns>What a person can do, or null when it can.</returns>
    public string? Missing(AmpleDocument doc, KeptPart part)
    {
        if (BlockOf(part) is not { } block || Here(doc, block) is not null || Brings(doc, part) is not null || part.Sound?.Font is not null) return null;
        return From is null ? $"{block} is not in this song any more: Clip only." : $"{block} is in {Path.GetFileNameWithoutExtension(From)}: Keep there, or Clip only.";
    }

    /// <summary>What is not known of a SoundFont sound whose song is gone.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="part">The part.</param>
    /// <returns>A line, or null.</returns>
    public string? Lost(AmpleDocument doc, KeptPart part) =>
        Origin is null && part.Sound is { Block: { } block, Font: not null } && Here(doc, block) is null ? $"Without the settings and the effects of {block}: its song was not found." : null;

    /// <summary>The name in this song of a block of the song of the take, or null when it is not here.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">Its name there.</param>
    /// <returns>The name.</returns>
    public string? NameHere(AmpleDocument doc, string block) => Here(doc, block)?.Name;

    private static string? BlockOf(KeptPart part) => part.Sound is { } sound ? sound.Block : part.Block;

    // the block that sounded, in this song: itself, or the copy that came along with an earlier take; never a block that only has the same name
    private BlockNode? Here(AmpleDocument doc, string block)
    {
        if (From is null && doc.Blocks.FirstOrDefault(b => b.Name == block && !b.Skipped) is { } same) return same;
        return Brought.Where(b => b.Block == block).Reverse().Select(b => doc.Blocks.FirstOrDefault(n => n.Name == b.Name && n.Type == b.Type && !n.Skipped)).FirstOrDefault(n => n is not null);
    }

    /// <summary>What a part of a take was played with.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="part">The part.</param>
    /// <returns>The block that sounded, or null for a sound of the keyboard; and the font for a block that takes no notes.</returns>
    public (string? Block, TakeFont Font) Of(AmpleDocument doc, KeptPart part)
    {
        if (part.Sound is { } taken) return Taken(doc, part, taken);
        bool drums = part.Target == LiveTarget.Drums;
        LiveSound own = drums ? LiveSounds.Kit() : LiveSounds.Own(OwnProgram);
        LiveSound sound = part.Block is null || Here(doc, part.Block) is not { } here ? own : LiveSounds.Choose(part.Target, doc, here.Name, OwnProgram);
        // beside the sound files of the pads the General MIDI kit was heard
        if (drums && !part.Own && PadSoundEdits.IsOwnOnly(sound.Block)) return (null, Font(own));
        return (sound.Block?.Name, Font(sound is { Block.Type: "midi" or "midi-render", Font: not null } ? sound : own));
    }

    // what the take remembers, not what is chosen now. A SoundFont sound can be made again when its block is gone or in another song; of any other block the name goes along, and the plan says it
    private (string? Block, TakeFont Font) Taken(AmpleDocument doc, KeptPart part, TakenSound taken)
    {
        LiveSound own = part.Target == LiveTarget.Drums ? LiveSounds.Kit() : LiveSounds.Own(OwnProgram);
        if (taken.Block is null) return (null, taken.Font is { } font ? Font(new LiveSound(null, font, taken.Name)) : new TakeFont(taken.Name, string.Empty, 0, 0, part.Target == LiveTarget.Drums));
        if (Here(doc, taken.Block) is { } block)
        {
            if (part.Target == LiveTarget.Drums && !part.Own && PadSoundEdits.IsOwnOnly(block)) return (null, Font(own));   // the General MIDI kit beside the sound files
            LiveSound now = LiveSounds.Choose(part.Target, doc, block.Name, OwnProgram);
            return (block.Name, Font(block.Type is "midi" or "midi-render" && now.Font is not null ? now : own));
        }

        return taken.Font is { } had ? (null, Font(new LiveSound(null, had, taken.Name))) : (From is null ? taken.Block : null, Font(own));
    }

    /// <summary>What the song adds to the sound of a take: effects the keys left out.</summary>
    /// <param name="parts">What is kept.</param>
    /// <returns>One line, or null.</returns>
    public string? LeftOut(IReadOnlyList<KeptPart> parts)
    {
        if (From is not null) return null;
        if (Effects?.Invoke() is not { InSong: false, LeftOut: { Count: > 0 } left } report) return null;
        if (!parts.Any(p => p.Target == LiveTarget.Melody && p.PlayedOn == report.Block)) return null;
        return $"The song adds {string.Join(", ", left.Select(b => b.Shown))}: the keys left out {(left.Count == 1 ? "that effect" : "those effects")}.";
    }
}
