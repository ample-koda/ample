namespace Ample.Tracker.Foundations;

public static partial class VoiceLifecycle
{
    public static partial VoiceFate OnNewNote(NewNoteAction action) => action switch
    {
        NewNoteAction.Continue => VoiceFate.Stay,
        NewNoteAction.Off => VoiceFate.Release,
        NewNoteAction.Fade => VoiceFate.Fade,
        _ => VoiceFate.Cut,
    };

    public static partial VoiceFate OnDuplicate(
        in VoiceView old, int note, int sample, int instrument, DuplicateCheck check, DuplicateAction action)
    {
        if (!old.Sounds) return VoiceFate.Stay;
        bool same = check switch
        {
            DuplicateCheck.Note => old.Note == note && old.Instrument == instrument,
            DuplicateCheck.Sample => old.Sample == sample && old.Instrument == instrument,
            DuplicateCheck.Instrument => old.Instrument == instrument,
            _ => false,
        };
        if (!same) return VoiceFate.Stay;
        return action switch
        {
            DuplicateAction.Off => VoiceFate.Release,
            DuplicateAction.Fade => VoiceFate.Fade,
            _ => VoiceFate.Cut,
        };
    }

    public static partial int Steal(ReadOnlySpan<VoiceView> voices)
    {
        int best = -1, level = 0, age = 0;
        for (int i = 0; i < voices.Length; i++)
        {
            VoiceView v = voices[i];
            if (!v.Sounds) return i;
            int loud = v.Fading && v.Level == 0 ? -1 : v.Level;
            if (best < 0 || loud < level || (loud == level && v.Age > age))
            {
                best = i;
                level = loud;
                age = v.Age;
            }
        }

        return best;
    }
}
