namespace Ample.Tracker.Text;

/// <summary>A word that a tracker text knows, where it can stand, and what it does.</summary>
internal sealed class TextWord
{
    /// <summary>Makes it.</summary>
    internal TextWord(string place, string name, string form, string help)
    {
        Place = place;
        Name = name;
        Form = form;
        Help = help;
    }

    /// <summary>The statement it stands in; empty for a word that starts one.</summary>
    internal string Place { get; }

    /// <summary>The word.</summary>
    internal string Name { get; }

    /// <summary>What comes after it.</summary>
    internal string Form { get; }

    /// <summary>One sentence for a person.</summary>
    internal string Help { get; }
}

/// <summary>Every word of the text form: one table for the parser, the formatter, the colours, the completion and the help.</summary>
internal static class TextWords
{
    /// <summary>The formats, by number.</summary>
    internal static readonly string[] Formats = ["mod", "s3m", "xm", "it", "mptm"];

    /// <summary>The laws of pitch, by number.</summary>
    internal static readonly string[] Pitches = ["amiga", "ft2-amiga", "ft2-linear", "st3", "it-linear", "it-amiga", "hertz"];

    /// <summary>The ways a tempo makes ticks, by number.</summary>
    internal static readonly string[] Tempos = ["classic", "alternative", "modern"];

    /// <summary>The mix levels, by number.</summary>
    internal static readonly string[] Mixes = ["original", "rc1", "rc2", "rc3", "compatible", "compatible-ft2"];

    /// <summary>The ways a sample is read, by number.</summary>
    internal static readonly string[] Resamplings = ["default", "nearest", "linear", "cubic", "sinc8", "sinc8-low-pass", "amiga"];

    /// <summary>The ways a volume glides, by number.</summary>
    internal static readonly string[] Ramps = ["standard", "ft2", "none"];

    /// <summary>What a new note does to the one before it, by number.</summary>
    internal static readonly string[] NewNotes = ["cut", "continue", "off", "fade"];

    /// <summary>Which notes count as the same, by number.</summary>
    internal static readonly string[] Checks = ["none", "note", "sample", "instrument", "plugin"];

    /// <summary>What happens to a note that is the same, by number.</summary>
    internal static readonly string[] Actions = ["cut", "off", "fade"];

    /// <summary>Where velocity comes from, by number.</summary>
    internal static readonly string[] Velocities = ["channel-volume", "note-volume"];

    /// <summary>What volume does to a plugin, by number.</summary>
    internal static readonly string[] PluginVolumes = ["midi", "dry-wet", "ignore", "custom"];

    /// <summary>The waves of the vibrato of a sample, by number.</summary>
    internal static readonly string[] Waves = ["sine", "ramp-down", "square", "random", "ramp-up"];

    /// <summary>How a file packs a sample, by number.</summary>
    internal static readonly string[] Storages = ["raw", "delta", "it214", "it215", "adpcm", "vorbis"];

    /// <summary>The places of kept parts, by number.</summary>
    internal static readonly string[] Places = ["header", "instruments", "song", "container", "end", "orders", "reserved"];

    /// <summary>The kinds of tunings, by number.</summary>
    internal static readonly string[] Tunings = ["general", "group-geometric", "geometric"];

    /// <summary>The global macros, by number.</summary>
    internal static readonly string[] Globals = ["start", "stop", "tick", "note-on", "note-off", "volume", "pan", "bank", "program"];

    /// <summary>The bits of the routing of a plugin, from the lowest.</summary>
    internal static readonly string[] Routings = ["master", "bypass", "wet", "expand", "auto-suspend"];

    /// <summary>The flags of a song.</summary>
    internal static readonly string[] Flags =
    [
        "stereo", "linear-slides", "amiga-limits", "fast-volume-slides", "old-effects", "compatible-gxx", "extended-filter", "vblank", "instruments", "silent-notes",
    ];

    /// <summary>The words that set a value of the whole song.</summary>
    internal static readonly string[] SongKeys =
    [
        "speed", "tempo", "volume", "mix", "sample-gain", "synth-gain", "separation", "rows-per-beat", "rows-per-measure", "tempo-mode", "mix-levels", "resampling", "swing", "highlight",
        "pitch-wheel", "pitch-law", "ramp",
    ];

    /// <summary>The words that start a statement and no value of the song.</summary>
    internal static readonly string[] Statements =
    [
        "tracker", "title", "artist", "made-with", "origin", "format", "profile", "flags", "message", "channel", "sample", "instrument", "pattern", "sequence", "tuning", "plugin",
        "macros", "midi-map", "history", "chunk", "raw-periods",
    ];

    /// <summary>Everything that can be written, with its help.</summary>
    internal static readonly TextWord[] All =
    [
        new("", "tracker", "1", "The version of this text; it is always the first line."),
        new("", "title", "\"text\"", "The title of the song."),
        new("", "artist", "\"text\"", "Who made the song."),
        new("", "made-with", "\"text\" saved-with \"text\"", "The program that made the module, and the one that saved it last."),
        new("", "origin", "\"file\" sha256=...", "The file this text came from. Only to know; nothing is read from it."),
        new("", "format", "mod | s3m | xm | it | mptm", "The family whose rules and effect letters hold."),
        new("", "profile", "name +quirk -quirk", "The program whose playing is copied, with behaviours switched on or off."),
        new("", "speed", "1 to 255", "Ticks per row."),
        new("", "tempo", "1 to 1000", "The tempo. In the classic mode a tick is 2.5 seconds divided by it."),
        new("", "volume", "0 to 256", "The global volume the song starts with."),
        new("", "mix", "0 to 2000", "The gain of the samples; 48 is usual."),
        new("", "sample-gain", "0 to 2000", "The same as mix."),
        new("", "synth-gain", "0 to 2000", "The gain of the plugins; 48 is usual."),
        new("", "separation", "0 to 128", "How far left and right are apart; 0 is mono."),
        new("", "rows-per-beat", "0 to 1024", "Rows of a beat, for the colours and the modern tempo mode."),
        new("", "rows-per-measure", "0 to 1024", "Rows of a measure, for the colours."),
        new("", "highlight", "beat/measure", "Rows per beat and rows per measure in one."),
        new("", "tempo-mode", "classic | alternative | modern", "How speed and tempo make the length of a tick."),
        new("", "mix-levels", "original | rc1 | rc2 | rc3 | compatible | compatible-ft2", "How loud and how wide voices add up."),
        new("", "resampling", "default | nearest | linear | cubic | sinc8 | sinc8-low-pass | amiga", "How samples are read between their frames."),
        new("", "swing", "weight,weight,...", "The length of each row of a beat; 16777216 is even."),
        new("", "pitch-wheel", "0 to 255", "The bend range that the head of an IT file gives."),
        new("", "pitch-law", "amiga | ft2-amiga | ft2-linear | st3 | it-linear | it-amiga | hertz", "What a pitch is and how slides move it."),
        new("", "ramp", "standard | ft2 | none", "How fast volumes glide to a new value."),
        new("", "flags", "name no-name ...", "Switches of the song; no- in front switches one off."),
        new("", "message", "{ | lines }", "The message of the song; every line starts with a bar."),
        new("", "channel", "number \"name\" ...", "A channel: its name, pan, volume and plugin."),
        new("", "sample", "number \"name\" file \"path\" ...", "A sound: a WAV file, an FM patch, or nothing."),
        new("", "instrument", "number \"name\" { }", "How samples are played: note map, envelopes, fade, filter, plugin."),
        new("", "pattern", "number \"name\" rows 64 { }", "A grid of notes. Rows without notes can be left out."),
        new("", "sequence", "number \"name\" { orders }", "The order in which patterns play. + is passed over, - ends the song."),
        new("", "tuning", "number \"name\" type ... { ratios }", "A scale for instruments."),
        new("", "plugin", "slot \"name\" { }", "An effect or instrument that channels, instruments or the master use."),
        new("", "macros", "{ }", "MIDI macros for the Z and S F effects; only those that differ from the usual ones."),
        new("", "midi-map", "{ base64 }", "The MIDI map of an MPTM file, as it was."),
        new("", "history", "{ | lines }", "When the module was edited."),
        new("", "chunk", "\"id\" at place { base64 }", "A part of a file that is kept and not played."),
        new("", "raw-periods", "pattern { row:channel=value }", "Periods of a MOD that are no notes."),
        new("made-with", "saved-with", "\"text\"", "The program that saved the module last."),
        new("origin", "sha256", "=64 hex digits", "The fingerprint of the file."),
        new("origin", "bytes", "number", "The length of the file."),
        new("origin", "dialect", "\"text\"", "What the reader took the file for."),
        new("origin", "edited", "", "The text is not what the file was any more."),
        new("channel", "pan", "0 to 256 | surround", "Where the channel stands: 0 is left, 128 the middle, 256 right."),
        new("channel", "surround", "", "Behind the listener: the right side is turned over."),
        new("channel", "volume", "0 to 64", "The volume of the channel."),
        new("channel", "muted", "", "The channel starts silent."),
        new("channel", "plugin", "slot", "The plugin that the channel goes through."),
        new("channel", "color", "#RRGGBB", "The colour of the channel."),
        new("channel", "s3m-type", "0 to 255", "The channel byte of an S3M file."),
        new("sample", "file", "\"path\"", "The WAV file, relative to this text."),
        new("sample", "sha256", "=64 hex digits", "The fingerprint of the sound in the file: it is refused when it changed."),
        new("sample", "file-name", "\"text\"", "The file name that the module had for it."),
        new("sample", "name", "\"text\"", "The same as file-name."),
        new("sample", "opl", "12 or 24 hex bytes", "A sound for the FM chip."),
        new("sample", "external", "\"path\"", "A file outside the module. It is only named, never opened."),
        new("sample", "empty", "", "A number with only a name."),
        new("sample", "missing", "", "The sound could not be read from the module."),
        new("sample", "stereo", "", "Two channels, for a sound that is missing."),
        new("sample", "bits", "8 | 16", "The bits of the sound."),
        new("sample", "rate", "Hz", "The rate at which C-5 plays the sound as it is."),
        new("sample", "transpose", "-128 to 127", "Semitones up (XM)."),
        new("sample", "finetune", "-128 to 127", "Fine tune: eighths of a semitone in MOD, 128ths in XM."),
        new("sample", "volume", "0 to 64", "The volume a note starts with."),
        new("sample", "global", "0 to 64", "A volume on top of that."),
        new("sample", "pan", "0 to 256", "Where a note of this sample stands."),
        new("sample", "loop", "from..to", "The frames that repeat; the last number is the first frame behind the loop."),
        new("sample", "sustain", "from..to", "The frames that repeat while the key is down."),
        new("sample", "ping-pong", "", "The loop goes forth and back."),
        new("sample", "first-whole", "", "The whole sample plays once before the loop starts (ProTracker)."),
        new("sample", "vibrato", "speed 5 depth 6 sweep 30 wave sine", "A vibrato that the sample has by itself."),
        new("sample", "speed", "0 to 255", "The speed of the vibrato."),
        new("sample", "depth", "0 to 255", "The depth of the vibrato."),
        new("sample", "sweep", "0 to 255", "How fast the vibrato comes in."),
        new("sample", "wave", "sine | ramp-down | square | random | ramp-up", "The wave of the vibrato."),
        new("sample", "cues", "frames", "Up to nine places where a note can start."),
        new("sample", "stored", "raw | delta | it214 | it215 | adpcm | vorbis", "How the module packed it; only an export looks at it."),
        new("sample", "unsigned", "", "Stored without a sign."),
        new("sample", "big-endian", "", "Stored with the high byte first."),
        new("instrument", "map", "C-0..B-9 = sample", "Which sample the keys play; note or transpose changes the pitch."),
        new("instrument", "note", "C-5", "The note that the keys play."),
        new("instrument", "transpose", "semitones", "How much higher the keys play."),
        new("instrument", "volume-envelope", "on { tick:value }", "The volume over time, 0 to 64."),
        new("instrument", "pan-envelope", "on { tick:value }", "The pan over time, -32 to 32."),
        new("instrument", "pitch-envelope", "on { tick:value }", "The pitch over time, -32 to 32 half semitones."),
        new("instrument", "filter-envelope", "on { tick:value }", "The filter over time, -32 to 32."),
        new("instrument", "on", "", "The envelope works."),
        new("instrument", "carry", "", "A new note goes on in the envelope where the last one was."),
        new("instrument", "loop", "from..to", "The points that repeat, counted from 0."),
        new("instrument", "sustain", "from..to", "The points that repeat while the key is down."),
        new("instrument", "release", "point", "The point where the release starts."),
        new("instrument", "nna", "cut | continue | off | fade", "What the next note does to this one."),
        new("instrument", "dct", "none | note | sample | instrument | plugin", "Which older notes count as the same."),
        new("instrument", "dca", "cut | off | fade", "What happens to an older note that is the same."),
        new("instrument", "fadeout", "0 to 65535", "How fast a released note fades: out of 32768 per tick."),
        new("instrument", "volume", "0 to 128", "The volume of the instrument."),
        new("instrument", "pan", "0 to 256", "Where its notes stand."),
        new("instrument", "filter", "cutoff 0 to 127 resonance 0 to 127", "The filter a note starts with."),
        new("instrument", "cutoff", "0 to 127", "The cutoff of the filter."),
        new("instrument", "resonance", "0 to 127", "The resonance of the filter."),
        new("instrument", "low-pass", "", "The filter lets low sound through."),
        new("instrument", "high-pass", "", "The filter lets high sound through."),
        new("instrument", "random", "volume 0 to 100 pan 0 to 64", "How much every note differs."),
        new("instrument", "pitch-pan", "-32 to 32", "How far the pan follows the key."),
        new("instrument", "center", "C-5", "The key that stays in place."),
        new("instrument", "plugin", "slot", "The plugin that plays this instrument."),
        new("instrument", "velocity", "channel-volume | note-volume", "What the plugin takes as velocity."),
        new("instrument", "plugin-volume", "midi | dry-wet | ignore | custom", "What volume does to the plugin."),
        new("instrument", "midi", "channel 1 program 1 bank 1 bend 2", "The MIDI settings."),
        new("instrument", "channel", "0 to 17", "The MIDI channel; 17 is the channel of the pattern."),
        new("instrument", "program", "0 to 128", "The MIDI program."),
        new("instrument", "bank", "0 to 16384", "The MIDI bank."),
        new("instrument", "bend", "-128 to 127", "The semitones of a full bend."),
        new("instrument", "ramp", "0 to 65535", "The attack in 1/100000 second; 0 is the song's."),
        new("instrument", "resampling", "default | nearest | linear | cubic | sinc8 | sinc8-low-pass | amiga", "How its samples are read."),
        new("instrument", "tuning", "number", "The scale it plays in."),
        new("instrument", "lock-tempo", "tempo", "The tempo at which its pitch is right; pitch then follows the tempo."),
        new("instrument", "file-name", "\"text\"", "The file name that the module had for it."),
        new("instrument", "xm-type", "0 to 255", "The type byte of an XM file."),
        new("pattern", "rows", "1 to 1024", "How many rows it has."),
        new("pattern", "color", "#RRGGBB", "The colour of the pattern."),
        new("pattern", "rows-per-beat", "0 to 1024", "Rows of a beat in this pattern."),
        new("pattern", "rows-per-measure", "0 to 1024", "Rows of a measure in this pattern."),
        new("pattern", "swing", "weight,weight,...", "The length of each row of a beat in this pattern."),
        new("pattern", "absent", "", "The module has no such pattern; it plays as empty rows."),
        new("sequence", "restart", "order", "Where the song goes on after its end."),
        new("sequence", "tempo", "1 to 1000", "The tempo this sequence starts with."),
        new("sequence", "speed", "1 to 255", "The speed this sequence starts with."),
        new("tuning", "type", "general | group-geometric | geometric", "How the ratios go on outside the list."),
        new("tuning", "first", "note", "The note of the first ratio; 0 is C-5."),
        new("tuning", "group", "notes", "How many notes a group has."),
        new("tuning", "ratio", "number", "The ratio between two groups; 2 is an octave."),
        new("tuning", "fine", "steps", "Fine steps between two notes."),
        new("tuning", "name", "number \"text\"", "The name of a note that has no ratio in the list."),
        new("plugin", "id", "8 and 8 hex digits", "The two numbers that name the plugin in a module."),
        new("plugin", "library", "\"text\"", "The name of the plugin's file."),
        new("plugin", "to", "master | slot", "Where its sound goes."),
        new("plugin", "mix", "0 to 255", "How its sound joins the rest."),
        new("plugin", "gain", "0 to 255", "Its gain times ten."),
        new("plugin", "routing", "master bypass wet expand auto-suspend", "Its switches."),
        new("plugin", "dry", "0 to 1", "The part of the sound that passes it by."),
        new("plugin", "program", "number", "Its preset, from 0."),
        new("plugin", "reserved", "hex", "Spare bytes of the slot."),
        new("plugin", "values", "numbers", "The parameters of a built-in effect, 0 to 1."),
        new("plugin", "data", "{ base64 } | file \"path\"", "The plugin's own data."),
        new("plugin", "file", "\"path\"", "The data stands in a file."),
        new("macros", "global", "start | stop | tick | note-on | note-off | volume | pan | bank | program \"text\"", "What is sent at that moment."),
        new("macros", "sfx", "0 to F \"text\"", "The macro that S F selects for Z 00 to Z 7F."),
        new("macros", "zxx", "80 to FF \"text\"", "The macro of one value of Z."),
        new("chunk", "at", "header | instruments | song | container | end | orders | reserved", "Where the part stood."),
        new("chunk", "order", "number", "Its place among the others there."),
        new("chunk", "file", "\"path\"", "The part stands in a file."),
    ];

    /// <summary>What the flags do, in the order of the flags.</summary>
    internal static readonly string[] FlagHelps =
    [
        "Left and right are apart.", "Slides move the pitch in equal steps, not in periods.", "The pitch stays in the three octaves of an Amiga.",
        "Volume slides move on the first tick too (ScreamTracker 3.00).", "The effects of the first versions of Impulse Tracker.", "G has a memory of its own.",
        "The filter goes up to 20 kHz.", "F sets only the speed.", "The numbers in the cells are instruments, not samples.", "Silent notes keep playing.",
    ];

    /// <summary>The help of a word in a statement; null when it is not known there.</summary>
    internal static TextWord? Find(string place, string name)
    {
        foreach (TextWord w in All)
        {
            if (w.Place == place && w.Name == name) return w;
        }

        return null;
    }

    /// <summary>Whether a word sets a value of the whole song.</summary>
    internal static bool IsSongKey(string word) => Array.IndexOf(SongKeys, word) >= 0;

    /// <summary>Whether a word starts a statement.</summary>
    internal static bool IsStatement(string word) => Array.IndexOf(Statements, word) >= 0 || IsSongKey(word);

    /// <summary>The word of a list that a mistyped one most likely stands for; empty when none is near.</summary>
    internal static string Near(string word, string[] words)
    {
        string best = "";
        int least = word.Length < 4 ? 2 : 3;
        foreach (string w in words)
        {
            int far = Distance(word, w, least);
            if (far >= least) continue;
            least = far;
            best = w;
        }

        return best;
    }

    // How many letters differ, are too many or are missing; most when it is more.
    private static int Distance(string a, string b, int most)
    {
        if (Math.Abs(a.Length - b.Length) >= most) return most;
        int[] row = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++) row[j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int corner = row[0];
            row[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int up = row[j];
                row[j] = Math.Min(Math.Min(up, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = up;
            }
        }

        return Math.Min(row[b.Length], most);
    }
}
