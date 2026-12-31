using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sound of a key in the piano roll when no General MIDI instrument plays the roll: the live twin of the instrument that reads the notes
/// (<see cref="RollAudition"/>), rendered off the UI thread and kept by the instrument's own text and the pitch (<see cref="RollTwinPlayer"/>);
/// the plain tone while it renders for the first time, and when the instrument has no twin.
/// </summary>
public sealed partial class SongDocument
{
    private static readonly TimeSpan RollToneAfter = TimeSpan.FromMilliseconds(400);
    private readonly RollTwinPlayer rollPlayer = new((wav, pitch) => NotePreview.Shared.PlaySound(wav, pitch, 100), pitch => NotePreview.Shared.Play(pitch, 100));

    /// <summary>Plays a key with the instrument of the block that is chosen on the board (the letters of the computer keyboard while the song stands still).</summary>
    /// <param name="pitch">The pitch.</param>
    public void PlayKey(int pitch)
    {
        // fire-and-forget-ok: a key that makes no sound says so in the status line; the next key is tried again
        _ = PreviewNoteAsync(Math.Clamp(pitch, 0, 127), null, ChosenBlock);
    }

    private async Task PreviewTwinAsync(int pitch, long mine, string? block)
    {
        AmpleDocument? doc = AsPlayed;
        SpecData spec = Spec;
        if (doc is null || block is null || RollAudition.RouteOf(doc, block, spec) is not { } route)
        {
            if (!rollPlayer.Current(mine)) return;
            NotePreview.Shared.Play(pitch, 100);
            roll.AuditionHeard = $"{pitch} tone";
            if (doc is not null && block is not null) StatusChanged?.Invoke("Plain tone: no instrument reads these notes.");
            return;
        }

        BlockNode instrument = route.Instrument;
        string root = session.ProjectRoot;
        int rate = BuildEngine.Clock(doc).Rate;
        string key = await Task.Run(() => RollAudition.Key(doc, route, root, pitch, rate));   // the sample files are hashed off the UI thread
        (RollTwinPlayer.Heard heard, RollTwinPlayer.Render? made) = await rollPlayer.PlayAsync(key, pitch, mine, () =>
        {
            RollAudition.Voice found = RollAudition.For(spec, root, doc, block, pitch, 100, rate);
            return new RollTwinPlayer.Render(found.Twin is null ? null : RollAudition.Wav(found.Twin, rate), found);
        }, RollToneAfter);
        if (heard == RollTwinPlayer.Heard.Dropped) return;
        roll.AuditionHeard = heard == RollTwinPlayer.Heard.Twin ? $"{pitch} {instrument.Type} {instrument.Name}" : $"{pitch} tone";
        if (heard == RollTwinPlayer.Heard.Tone && made is not null)
            StatusChanged?.Invoke($"Plain tone: {instrument.Name} has no live voice ({made.Voice.Why}).");
    }
}
