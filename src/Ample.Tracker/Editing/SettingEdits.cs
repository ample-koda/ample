using Ample.Tracker.Formats;
using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes what holds for the whole song: its values, rules, message and macros.</summary>
internal static class SettingEdits
{
    // The longest macro that a file holds.
    private const int MacroLength = 31;

    // The flags as words of their line, without one of them.
    private static List<string> FlagWords(TrackerModule m, string without)
    {
        List<string> words = [];
        foreach (string word in Statements.Flags(m).Split(' '))
        {
            if (word.Length > 0 && word != "flags" && word != without && word != "no-" + without) words.Add(word);
        }

        return words;
    }

    /// <summary>Sets a value of the song with the words of the text; an empty value puts the default of the profile back.</summary>
    internal static void Set(EditState state, string key, string value)
    {
        if (key == "title" || key == "artist")
        {
            if (EditRun.IsLine(state, key == "title" ? "The title" : "The artist", value)) state.Now = key == "title" ? state.Now with { Title = value } : state.Now with { Artist = value };
            return;
        }

        bool flag = Array.IndexOf(TextWords.Flags, key) >= 0;
        string word = value.Trim(), name = key == "sample-gain" ? "mix" : key;
        if (!flag && (Array.IndexOf(TextWords.SongKeys, key) < 0 || key == "highlight"))
        {
            state.Bad($"\"{key}\" is no value of a song.");
            return;
        }

        if (flag && state.Choice(key, word, ["on", "off", ""]) < 0) return;
        if (key == "swing") word = word.Replace(", ", ",", StringComparison.Ordinal).Replace(' ', ',');
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] > ' ' && word[i] != '#' && word[i] != '"' && word[i] != '{' && word[i] != '}') continue;
            state.Bad($"The value of {key} is one word or number, not \"{value}\".");
            return;
        }

        // The values are said once more in a small text with the new one among them: the text has the rules of what a value can be.
        List<string> flags = FlagWords(state.Now, flag ? key : "");
        List<string> lines = ["tracker 1", "format " + TextWords.Formats[(int)state.Format], Statements.Once(state.Now, "profile")[0]];
        foreach (SongPair p in Statements.Song(state.Now))
        {
            if (p.Key != name && (p.Key != "pitch-law" || key != "linear-slides")) lines.Add($"{p.Key} {p.Value}");
        }

        if (flag && word.Length > 0) flags.Add(word == "on" ? key : "no-" + key);
        if (flags.Count > 0) lines.Add("flags " + string.Join(" ", flags));
        if (!flag && word.Length > 0) lines.Add($"{name} {word}");
        TextReading read = TextParser.Read(string.Join("\n", lines), null, path => null, TrackerLimits.Default, CancellationToken.None);
        foreach (TrackerIssue i in read.Issues.Items)
        {
            if (i.Severity == TrackerSeverity.Error)
            {
                state.Bad(i.Message);
                return;
            }

            if (i.Severity == TrackerSeverity.Warning) state.Issues.Add(i with { Place = TrackerPlace.None });
        }

        Give(state, read.Module.Profile, read.Module.Sequences[0].Tempo, read.Module.Sequences[0].Speed);
    }

    // The profile, and the tempo and speed of the first order list. Lists that had the same go on having the same.
    private static void Give(EditState state, TrackerProfile profile, int tempo, int speed)
    {
        List<TrackerSequence> sequences = [];
        foreach (TrackerSequence s in state.Now.Sequences)
        {
            TrackerSequence first = state.Now.Sequences[0];
            sequences.Add(s with { Tempo = s.Tempo == first.Tempo ? tempo : s.Tempo, Speed = s.Speed == first.Speed ? speed : s.Speed });
        }

        state.Now = state.Now with { Profile = profile, Sequences = [.. sequences] };
    }

    /// <summary>Makes the module one of another format; what is lost becomes issues.</summary>
    internal static void Convert(EditState state, string to)
    {
        int format = state.Choice("to", to, TextWords.Formats);
        if (format < 0) return;
        LossList losses = new();
        TrackerModule made = FormatConversion.Convert(state.Now, Profiles.DefaultName((TrackerFormat)format), losses, CancellationToken.None);
        if (losses.Refusals.Count > 0)
        {
            state.Over(losses.Refusals[0].Message);
            return;
        }

        state.Now = made;
        state.Issues.AddRange(losses.Issues());
    }

    /// <summary>Gives the module the rules of another program. What the song itself says (volumes, gains, rows, swing, and every
    /// flag that was not as usual) stays.</summary>
    internal static void SetProfile(EditState state, string name)
    {
        TrackerProfile? next = Profiles.Of(name);
        if (next is null)
        {
            state.Choice("The profile", name, [.. Profiles.Names]);
            return;
        }

        TrackerProfile p = state.Now.Profile, usual = Profiles.Of(p.Name) ?? Profiles.Of(Profiles.DefaultName(p.Format))!;
        bool family = Profiles.FormatOf(name) == Profiles.FormatOf(usual.Name);
        state.Now = state.Now with
        {
            Profile = p with
            {
                Name = name,
                Quirks = next.Quirks,
                Mix = next.Mix,
                Resampling = next.Resampling,
                Ramp = next.Ramp,
                Pitch = family || p.Pitch != usual.Pitch ? p.Pitch : next.Pitch,
                Tempo = p.Tempo != usual.Tempo ? p.Tempo : next.Tempo,
                AmigaLimits = p.AmigaLimits != usual.AmigaLimits ? p.AmigaLimits : next.AmigaLimits,
                FastVolumeSlides = p.FastVolumeSlides != usual.FastVolumeSlides ? p.FastVolumeSlides : next.FastVolumeSlides,
                OldEffects = p.OldEffects != usual.OldEffects ? p.OldEffects : next.OldEffects,
                CompatibleGxx = p.CompatibleGxx != usual.CompatibleGxx ? p.CompatibleGxx : next.CompatibleGxx,
                ExtendedFilterRange = p.ExtendedFilterRange != usual.ExtendedFilterRange ? p.ExtendedFilterRange : next.ExtendedFilterRange,
                VBlank = p.VBlank != usual.VBlank ? p.VBlank : next.VBlank,
                PlayZeroVolume = p.PlayZeroVolume != usual.PlayZeroVolume ? p.PlayZeroVolume : next.PlayZeroVolume,
            },
        };
    }

    /// <summary>Switches one behaviour on or off.</summary>
    internal static void SetQuirk(EditState state, string quirk, bool on)
    {
        int number = Quirk.Of(quirk);
        if (number < 0)
        {
            string near = TextWords.Near(quirk, [.. Quirk.Names]);
            state.Bad($"{quirk} is no behaviour that AMPLE knows{(near.Length > 0 ? $"; {near} was meant?" : ".")}");
            return;
        }

        state.Now = state.Now with { Profile = Profiles.With(state.Now.Profile, number, on) };
    }

    /// <summary>Sets the message.</summary>
    internal static void SetMessage(EditState state, string text)
    {
        string message = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (state.Within("The length of the message", message.Length, 0, 65535)) state.Now = state.Now with { Message = message };
    }

    /// <summary>Sets a MIDI macro; an empty value puts the default back.</summary>
    internal static void SetMacro(EditState state, string macro, string value)
    {
        if (!EditRun.IsLine(state, "A macro", value) || !state.Within("The length of a macro", value.Length, 0, MacroLength)) return;
        TrackerMidiMacros m = state.Now.Macros, usual = ModuleFacts.Macros;
        string[] global = [.. m.Global], parametered = [.. m.Parametered], single = [.. m.Fixed], words = macro.Trim().Split(' ');
        int which = words.Length == 1 ? Array.IndexOf(TextWords.Globals, words[0]) : -1;
        long number = words.Length == 2 ? Num.Hex(words[1]) : -1;
        if (which >= 0) global[which] = value.Length > 0 ? value : usual.Global[which];
        else if (words[0] == "sfx" && number >= 0 && number < 16) parametered[(int)number] = value.Length > 0 ? value : usual.Parametered[(int)number];
        else if (words[0] == "zxx" && number >= 128 && number < 256) single[(int)number - 128] = value.Length > 0 ? value : usual.Fixed[(int)number - 128];
        else state.Bad($"\"{macro}\" is no macro: it is one of {string.Join(", ", TextWords.Globals)}, sfx 0 to sfx F, or zxx 80 to zxx FF.");
        if (!state.Refused) state.Now = state.Now with { Macros = new TrackerMidiMacros([.. global], [.. parametered], [.. single]) };
    }
}
