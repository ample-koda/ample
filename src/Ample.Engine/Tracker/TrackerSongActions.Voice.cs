using System.Globalization;
using System.Text;
using Ample.Tracker;
using Ample.Tracker.Foundations;

namespace Ample.Engine.Tracker;

/// <content>The voice of an instrument in the words of a sampler: what a new note does to the one before it, the loop of a held key and the tuning.</content>
public sealed partial class TrackerSongActions
{
    /// <summary>The key a tuning of a module counts from: its note 0 is the middle C.</summary>
    private const int ScaleRoot = 60;

    private static string Written(string path) => path.Contains(' ', StringComparison.Ordinal) ? $"\"{path}\"" : path;

    private static TrackerTuning? TuningOf(TrackerModule module, TrackerInstrument sound) =>
        sound.Tuning is { } n && n > 0 && n <= module.Tunings.Length ? module.Tunings[n - 1] : null;

    // new-note, duplicate, duplicate-action and fade-out. A fade of an instrument without a fade-out never ends, so there the note goes on
    private static string Rules(TrackerInstrument sound, int tempo, Action<string> lose)
    {
        double tick = 2500.0 / (Math.Max(10000, tempo) / 10000.0), fade = sound.Fadeout > 0 ? 32768.0 / sound.Fadeout * tick : 0;
        string next = sound.Nna switch
        {
            NewNoteAction.Cut => "cut",
            NewNoteAction.Off => "off",
            NewNoteAction.Fade when fade > 0 => "fade",
            _ => "continue",
        };
        string same = sound.Dct switch
        {
            DuplicateCheck.Note => "note",
            DuplicateCheck.Sample => "sample",
            DuplicateCheck.Instrument => "all",
            _ => "off",
        };
        if (sound.Dct is not (DuplicateCheck.None or DuplicateCheck.Note or DuplicateCheck.Sample or DuplicateCheck.Instrument))
            lose("The check for notes of the same plugin.");
        string then = sound.Dca switch
        {
            DuplicateAction.Off => "off",
            DuplicateAction.Fade => "fade",
            _ => "cut",
        };
        if (then == "fade" && fade <= 0) same = "off";
        StringBuilder text = new();
        if (next != "continue") text.Append(CultureInfo.InvariantCulture, $"    new-note {next}\n");
        if (same != "off") text.Append(CultureInfo.InvariantCulture, $"    duplicate {same}\n    duplicate-action {then}\n");
        if (next == "fade" || (same != "off" && then == "fade")) text.Append(CultureInfo.InvariantCulture, $"    fade-out {F(Math.Min(fade, Ample.Audio.Voice.VoiceRules.MaxFadeOutMs))} ms\n");
        return text.ToString();
    }

    // the loop while the key is held; a sampler has one for all its zones, so only when every sample has the same one
    private static string Held(TrackerSample[] samples)
    {
        if (samples.Length == 0) return string.Empty;
        (string Start, string End, LoopKind Kind)? shared = null;
        foreach (TrackerSample s in samples)
        {
            if (s.Sustain is not { } loop || loop.End - loop.Start < 2) return string.Empty;
            (string, string, LoopKind) own = (Ms(loop.Start, s.C5Rate), Ms(loop.End, s.C5Rate), loop.Kind);
            if (shared is { } before && before != own) return string.Empty;
            shared = own;
        }

        (string start, string end, LoopKind kind) = shared!.Value;
        return $"  sustain-loop {{\n    mode {(kind == LoopKind.PingPong ? "ping-pong" : "forward")}\n    start {start}\n    end {end}\n  }}\n";
    }

    // the text of the Scala file of a tuning, or null (told in lose) for one that does not repeat
    private static string? Scale(TrackerTuning tuning, Action<string> lose)
    {
        int count = tuning.Ratios.IsDefault ? 0 : tuning.Ratios.Length, group = tuning.GroupSize;
        if (group is < 1 or > 1024 || group > count || !(tuning.GroupRatio > 1))
        {
            lose("The tuning: it has a pitch for every note and no group that repeats.");
            return null;
        }

        // the ratio of a note counted from the middle C; the first group of the table repeats
        double At(int note)
        {
            int at = note - tuning.FirstNote, turns = (int)Math.Floor((double)at / group);
            double ratio = tuning.Ratios[at - (turns * group)];
            for (int i = 0; i < turns; i++) ratio *= tuning.GroupRatio;
            for (int i = 0; i > turns; i--) ratio /= tuning.GroupRatio;
            return ratio;
        }

        double root = At(0);
        double[] steps = [.. Enumerable.Range(1, group).Select(i => At(i) / root)];
        if (!(root > 0) || steps.Any(r => !(r > 0) || !(r <= 1048576)))
        {
            lose("The tuning: a note of it has no pitch.");
            return null;
        }

        if (Math.Abs(root - 1) > 1e-5) lose("The tuning moves the middle C; the sampler keeps it in place.");
        return TuningTable.FromRatios(steps, TrackerReport.Clean(tuning.Name)).ToScala();
    }
}
