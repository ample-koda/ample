namespace Ample.Tracker.Text;

/// <summary>A value of the whole song as it is written.</summary>
internal sealed class SongValue
{
    /// <summary>Makes it.</summary>
    internal SongValue(string key, double number, string word, Word at)
    {
        Key = key;
        Number = number;
        Word = word;
        At = at;
    }

    /// <summary>The word in front of it.</summary>
    internal string Key { get; }

    /// <summary>The number, or the number of the choice.</summary>
    internal double Number { get; }

    /// <summary>What is written.</summary>
    internal string Word { get; }

    /// <summary>Where.</summary>
    internal Word At { get; }
}

/// <summary>A sample as the text says it: its sound is in a file.</summary>
internal sealed class SampleText
{
    /// <summary>Everything but the sound.</summary>
    internal TrackerSample Sample { get; set; } = TrackerSample.Empty;

    /// <summary>The path of the WAV; empty without one.</summary>
    internal string Path { get; set; } = "";

    /// <summary>The fingerprint that the sound must have; empty is any.</summary>
    internal string Hash { get; set; } = "";

    /// <summary>The bits that the text asks for; 0 is those of the file.</summary>
    internal int Bits { get; set; }

    /// <summary>Whether the text gives a rate.</summary>
    internal bool HasRate { get; set; }

    /// <summary>Whether the text gives a loop.</summary>
    internal bool HasLoop { get; set; }

    /// <summary>Where the path stands.</summary>
    internal Word? At { get; set; }

    /// <summary>The sample with its sound; null until the file was asked for.</summary>
    internal TrackerSample? Loaded { get; set; }

    /// <summary>What loading it said.</summary>
    internal List<TrackerIssue> Issues { get; } = [];
}

/// <summary>What a statement of the text says. Places in its issues count from the first line of the statement.</summary>
internal sealed class SectionResult
{
    /// <summary>Makes it.</summary>
    internal SectionResult(string kind)
    {
        Kind = kind;
    }

    /// <summary>Its first word; <c>song</c> for a line with values of the song.</summary>
    internal string Kind { get; set; }

    /// <summary>The number behind the first word, or -1.</summary>
    internal int Number { get; set; } = -1;

    /// <summary>Where that number stands.</summary>
    internal Word? At { get; set; }

    /// <summary>What is wrong with it.</summary>
    internal List<TrackerIssue> Issues { get; } = [];

    /// <summary>The title, the name of the format, and other texts.</summary>
    internal string Text { get; set; } = "";

    /// <summary>The second text, such as the program that saved the module.</summary>
    internal string Second { get; set; } = "";

    /// <summary>The values of the song, quirks and flags.</summary>
    internal List<SongValue> Values { get; } = [];

    /// <summary>The channel.</summary>
    internal TrackerChannel? Channel { get; set; }

    /// <summary>The sample.</summary>
    internal SampleText? Sample { get; set; }

    /// <summary>The instrument.</summary>
    internal TrackerInstrument? Instrument { get; set; }

    /// <summary>The pattern.</summary>
    internal TrackerPattern? Pattern { get; set; }

    /// <summary>The pattern with the channels of the whole module; made when it is needed.</summary>
    internal TrackerPattern? Wide { get; set; }

    /// <summary>The place of the first character of each row that is written, or -1.</summary>
    internal int[] RowStarts { get; set; } = [];

    /// <summary>The line of each row that is written, from 0, or -1.</summary>
    internal int[] RowLines { get; set; } = [];

    /// <summary>Every instrument number that the pattern or the map uses, and where it was first seen.</summary>
    internal List<SongValue> Uses { get; } = [];

    /// <summary>The sequence; a speed or tempo of 0 is that of the song.</summary>
    internal TrackerSequence? Sequence { get; set; }

    /// <summary>The words of the orders, by order.</summary>
    internal List<Word> Orders { get; } = [];

    /// <summary>The tuning.</summary>
    internal TrackerTuning? Tuning { get; set; }

    /// <summary>The plugin.</summary>
    internal TrackerPlugin? Plugin { get; set; }

    /// <summary>The macros that differ.</summary>
    internal TrackerMidiMacros? Macros { get; set; }

    /// <summary>Raw bytes.</summary>
    internal byte[] Data { get; set; } = [];

    /// <summary>The file that the bytes stand in; empty when they are in the text.</summary>
    internal string DataPath { get; set; } = "";

    /// <summary>Lines of text.</summary>
    internal List<string> Lines { get; } = [];

    /// <summary>The kept part, without its data.</summary>
    internal TrackerExtra? Extra { get; set; }

    /// <summary>Where the file came from.</summary>
    internal TrackerProvenance? Origin { get; set; }

    /// <summary>Raw periods.</summary>
    internal List<RawPeriod> Periods { get; } = [];
}
