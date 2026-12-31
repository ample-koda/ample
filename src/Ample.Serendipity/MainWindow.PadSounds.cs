using Ample.Audio.Live;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The sound files of the pads: into the project, and into the drums block of the song as one step of Undo.</summary>
public partial class MainWindow
{
    private IReadOnlyDictionary<int, DrumLook> padLooks = new Dictionary<int, DrumLook>();   // the pads that look otherwise than their drums; asked ten times a second

    private void LookAtPads()
    {
        (BlockNode? block, string kit) = KitOfPads();
        padLooks = PadLooks.Of(block, kit, settings.Midi, HasPadSound, KeysOfPads().Keys is { } keys ? new VoiceLooks(keys) : null);
    }

    private (AmpleDocument Of, string Block, DrumKeys? Keys, string Stamp)? padKeys;   // of the song as it was read last: read again only when its text changed

    // the voice of each key of the drum-voice block the pads play, and what tells that it changed; null and an empty text for another kit
    private (DrumKeys? Keys, string Stamp) KeysOfPads()
    {
        if (KitOfPads().Block is not { Type: "drum-voice" } block || (ActiveSong ?? lastSong)?.Parsed is not { } song) return (null, string.Empty);
        if (padKeys is not { } had || !ReferenceEquals(had.Of, song) || had.Block != block.Name)
        {
            DrumKeys? keys = KeysOfDrums(song, block);
            padKeys = had = (song, block.Name, keys, KitPads.StampOf(keys));
        }

        return (had.Keys, had.Stamp);
    }

    private bool HasPadSound(PadSound sound) => session is { } project && PadSoundFile.IsThere(project.ProjectRoot, sound);

    private string? AskPadSound() => AskOpenFile("Choose a sound for the pad", "Sound files|*" + string.Join(";*", Playback.SoundFiles.Extensions));

    // what makes the kit another one for the panel: its block, or the sounds of its pads
    private string PadsNow()
    {
        (BlockNode? block, string kit) = KitOfPads();
        return kit + "\n" + string.Join(';', PadSoundEdits.Of(block).Select(s => $"{s.Pitch}:{s.Folder}/{s.Sample}"));
    }

    // replaces: the note of the sound the pad had, when nothing else plays it; a new sound is always a voice of its own
    private async Task<PadSoundMade> UsePadSoundAsync(string path, int? replaces)
    {
        if (LookOnly) return PadSoundMade.Refused("An older checkpoint is shown. Go back to now first.");   // before a file is written
        if ((ActiveSong ?? lastSong) is not { } song || session is not { } project) return PadSoundMade.Refused("Open a song first.");
        (BlockNode? block, string kitBefore) = KitOfPads();
        if (block is not null && block.Type != "drums") return PadSoundMade.Refused($"{block.Name} ({block.Type}) takes no sound files. A drums block does.");
        if (PadSoundEdits.FreePitch(block, settings.Midi.PadsOf(kitBefore).Values) is not { } note) return PadSoundMade.Refused("The kit has a sound of its own on every note there is.");
        string root = project.ProjectRoot;
        (PadSoundCopy? copy, string? error) = await Task.Run(() => PadSoundFile.Copy(root, block?.Name ?? "pads", path));
        if (copy is null) return PadSoundMade.Refused(error ?? "The file was not copied.");
        if (windowClosed || !ReferenceEquals(session, project) || !ReferenceEquals(ActiveSong ?? lastSong, song)) return PadSoundMade.Refused("Another song is shown now. The file is in the project.");

        SongEditResult? tried = null;
        song.EditSong((text, context) => tried = NewSound(text, context, block?.Name, note, copy, replaces), $"{copy.Sample} is a sound of the pads.");
        if (tried is not { Ok: true, Text: { } made }) return PadSoundMade.Refused(tried?.Error ?? "The song is read-only. The file is in the project.");
        string after = song.Text;
        string name = project.Parse(made).Blocks.First(b => PadSoundEdits.Of(b).Any(s => s.Pitch == note && s.Sample == copy.Sample)).Name;
        string kit = KitPads.KeyOf(root, song.Path, name);
        if (block is null) settings.Midi.CopyKit(kitBefore, kit);   // the pads of the General MIDI kit keep their drums on the new block
        return new PadSoundMade(null, copy.Sample, note, kit, copy.Seconds, () => TakePadSoundBack(song, after));
    }

    // the new sound first and then the old one away, so the block stays when that was its only one
    private static SongEditResult NewSound(string text, SongEditContext context, string? block, int note, PadSoundCopy copy, int? replaces)
    {
        SongEditResult made = PadSoundEdits.Set(text, context, block, note, copy.Folder, copy.Sample);
        return made.Ok && block is not null && replaces is { } old ? PadSoundEdits.Remove(made.Text!, context, block, old) : made;
    }

    // Undo of the panel takes the step of the song back, when nothing came after it
    private bool TakePadSoundBack(SongDocument song, string after)
    {
        if (song.Text != after)
        {
            Say("The song changed since. Undo in the editor goes back step by step.");
            return false;
        }

        song.Undo();
        return true;
    }

    private PadSoundMade RemovePadSound(int pitch)
    {
        if ((ActiveSong ?? lastSong) is not { } song || KitOfPads() is not ({ } block, var kit)) return PadSoundMade.Refused("Open a song first.");
        if (PadSoundEdits.Of(block).FirstOrDefault(s => s.Pitch == pitch) is not { } own) return PadSoundMade.Refused("The pad has no sound of its own.");
        SongEditResult? tried = null;
        song.EditSong((text, context) => tried = PadSoundEdits.Remove(text, context, block.Name, pitch), $"{own.Sample} is no sound of the pads any more. Its file stays.");
        if (tried is not { Ok: true }) return PadSoundMade.Refused(tried?.Error ?? "The song is read-only.");
        string after = song.Text;
        return new PadSoundMade(null, own.Sample, pitch, kit, 0, () => TakePadSoundBack(song, after));
    }
}
