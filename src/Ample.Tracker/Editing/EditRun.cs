using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Reads the text for a command and makes the changes of the text when the command is done.</summary>
internal static class EditRun
{
    // The changes are made again at most this many times, when one statement took a value from another one.
    private const int Rounds = 4;

    /// <summary>Reads a text for a command. The sound of a sample is only read when the command asks for it.</summary>
    internal static EditState Begin(string text, TrackerSampleSource samples)
    {
        EditState state = Open(text, samples);
        foreach (TrackerIssue i in state.Reading.Issues.Items)
        {
            if (i.Code is "AMP7001" or "AMP7002" or "AMP7030" && i.Severity == TrackerSeverity.Error) state.Refuse("AMP7092", $"The text cannot be edited: {i.Message}", i.Place);
        }

        return state;
    }

    /// <summary>Reads a text for a repair, however wrong it is.</summary>
    internal static EditState Open(string text, TrackerSampleSource samples) => new EditState(
        TextParser.Read(text, null, path => IsWave(path) ? null : samples(path), TrackerLimits.Default, CancellationToken.None), samples);

    private static bool IsWave(string path) => path.Length > 4 && path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);

    // The files of the samples of the module after the command, for the check: those that were read, and the new ones.
    private static HashSet<string> Known(EditState state)
    {
        HashSet<string> known = [];
        foreach (TrackerSample s in state.Now.Samples)
        {
            if (s.TextPath.Length > 0 && !Statements.IsAway(s)) known.Add(s.TextPath);
        }

        return known;
    }

    private static bool SameSounds(TrackerModule a, TrackerModule b)
    {
        for (int i = 0; i < b.Samples.Length; i++)
        {
            if (!Statements.IsAway(b.Samples[i]) && a.Samples[i].Sha256 != b.Samples[i].Sha256) return false;
        }

        return true;
    }

    /// <summary>The changes of the text. They are applied and read again: a text that would not say what the command made is
    /// refused.</summary>
    internal static List<TextPatch> Finish(EditState state)
    {
        HashSet<string> forced = [];
        string what = "";
        for (int round = 0; round < Rounds && !state.Refused; round++)
        {
            TextUpdater updater = new TextUpdater(state, forced);
            HashSet<string> known = Known(state);
            List<TextPatch>? patches = updater.Make();
            if (state.Refused) return [];
            if (patches is null) break;
            string text = PatchList.Patched(state.Reading.Map.Text, patches);
            TextReading again = TextParser.Read(text, state.Reading.Map, path => known.Contains(path) || !IsWave(path) ? state.File(path) : null, TrackerLimits.Default, CancellationToken.None);
            List<string> wrong = Statements.Changes(again.Module, state.Now);
            if (wrong.Count == 0 && SameSounds(again.Module, state.Now)) return patches;
            what = wrong.Count == 0 ? "the sound of a sample" : wrong[0];
            int count = forced.Count;
            foreach (string w in wrong) forced.Add(w);
            if (forced.Count == count) break;
        }

        state.Refuse("AMP7092", $"The changed text would not say what was asked{(what.Length > 0 ? $" ({what})" : "")}; nothing was changed.", TrackerPlace.None);
        return [];
    }

    /// <summary>The words of a value, read as a statement of the text; null and refused when it is not good.</summary>
    internal static SectionResult? Parsed(EditState state, string keyword, string statement)
    {
        TextSection s = new TextSection(keyword, 0, statement.Length, 1, 1, statement, true);
        SectionResult r = SectionParser.Read(s, state.Format);
        foreach (TrackerIssue i in r.Issues)
        {
            if (i.Severity != TrackerSeverity.Error) continue;
            state.Bad(i.Message);
            return null;
        }

        return r;
    }

    /// <summary>Whether a text of a person is one line without a line feed in it.</summary>
    internal static bool IsLine(EditState state, string what, string text)
    {
        if (text.IndexOf('\n', StringComparison.Ordinal) < 0 && text.IndexOf('\r', StringComparison.Ordinal) < 0) return true;
        state.Bad($"{what} is one line.");
        return false;
    }

    /// <summary>A colour of a text such as <c>#3A8FD0</c>: 0xRRGGBB, -1 for an empty text, -2 and refused when it is none.</summary>
    internal static int Color(EditState state, string text)
    {
        if (text.Length == 0) return -1;
        long value = text.Length == 7 && text[0] == '#' ? Num.Hex(text.Substring(1, 6)) : -1;
        if (value >= 0) return (int)value;
        state.Bad($"A colour is # and six hex digits, such as #3A8FD0; not \"{text}\".");
        return -2;
    }
}
