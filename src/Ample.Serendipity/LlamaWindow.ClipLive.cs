namespace Ample.Serendipity;

/// <summary>S3: while recording, the notes of the clip are sung by the live voice, so every move on the pad is heard; the built take runs silent for the time.</summary>
public sealed partial class LlamaWindow
{
    private readonly Dictionary<int, int> clipHeld = [];   // pitch to velocity of the notes the live voice holds now
    private bool clipLive;

    /// <summary>The notes that sound at a beat, one per pitch.</summary>
    internal static Dictionary<int, int> SoundingAt(IReadOnlyList<SungNote> notes, double beat) =>
        notes.Where(n => n.From <= beat && beat < n.To).GroupBy(n => n.Pitch).ToDictionary(g => g.Key, g => g.Last().Velocity);

    private void StartClipLive()
    {
        clipHeld.Clear();
        clipLive = sung.Count > 0 && Live() is not null;
        if (!clipLive) return;   // no clip or no device: the built take is heard, as before
        live!.Apply(LiveSettings());
        player.Volume = 0;
    }

    private void FollowClip(double beat)
    {
        if (!clipLive || live is null) return;
        Dictionary<int, int> now = SoundingAt(sung, beat);
        foreach (int pitch in clipHeld.Keys.Where(p => !now.ContainsKey(p)).ToList())
        {
            live.NoteOff(pitch, 0);
            clipHeld.Remove(pitch);
        }

        foreach ((int pitch, int velocity) in now)
        {
            if (clipHeld.TryAdd(pitch, velocity)) live.NoteOn(pitch, velocity, 0);
        }

        if (pad.Dragging)
        {
            live.SetParameter("vowel", Place.Vowel * 100);
            live.SetParameter("mouth", Place.Mouth * 100);
        }
    }

    private void EndClipLive()
    {
        if (!clipLive) return;
        clipLive = false;
        foreach (int pitch in clipHeld.Keys) live?.NoteOff(pitch, 0);
        clipHeld.Clear();
        player.Volume = 1;
    }
}
