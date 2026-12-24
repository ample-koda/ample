using Ample.Tracker.Foundations;
using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>A module while a command changes it: what it was, what it is now, which numbers moved, and why the command is
/// refused.</summary>
internal sealed class EditState
{
    private readonly TrackerSampleSource samples;
    private readonly Dictionary<string, int[]> moves = [];
    private readonly HashSet<int> sounds = [];

    /// <summary>Makes it for a text that was read without its samples.</summary>
    internal EditState(TextReading reading, TrackerSampleSource samples)
    {
        Reading = reading;
        Before = reading.Module;
        Now = reading.Module;
        this.samples = samples;
    }

    /// <summary>The text.</summary>
    internal TextReading Reading { get; }

    /// <summary>What the module was.</summary>
    internal TrackerModule Before { get; private set; }

    /// <summary>What it is.</summary>
    internal TrackerModule Now { get; set; }

    /// <summary>What a person has to know.</summary>
    internal List<TrackerIssue> Issues { get; } = [];

    /// <summary>New sample files.</summary>
    internal List<TextFile> Files { get; } = [];

    /// <summary>What is selected afterwards; null leaves it.</summary>
    internal TrackerSelection? Selection { get; set; }

    /// <summary>Whether the command cannot be done.</summary>
    internal bool Refused { get; private set; }

    /// <summary>The samples whose sound was read.</summary>
    internal HashSet<int> Sounds => sounds;

    /// <summary>The format of the cells.</summary>
    internal TrackerFormat Format => Now.Profile.Format;

    /// <summary>Refuses the command; the first reason counts.</summary>
    internal void Refuse(string code, string message, TrackerPlace place)
    {
        if (Refused) return;
        Refused = true;
        Issues.Clear();
        Issues.Add(new TrackerIssue(code, TrackerSeverity.Error, message, place));
    }

    /// <summary>Refuses it because a place is not there.</summary>
    internal void NotThere(string what) => Refuse("AMP7090", $"There is no {what}.", TrackerPlace.None);

    /// <summary>Refuses it because a value cannot be.</summary>
    internal void Bad(string what) => Refuse("AMP7093", what, TrackerPlace.None);

    /// <summary>Refuses it because it goes over a limit.</summary>
    internal void Over(string what) => Refuse("AMP7091", what, TrackerPlace.None);

    /// <summary>Says that something that went is still used.</summary>
    internal void StillUsed(string what) => Issues.Add(new TrackerIssue("AMP7094", TrackerSeverity.Warning, what, TrackerPlace.None));

    /// <summary>Whether a number is in a range; the command is refused when it is not.</summary>
    internal bool Within(string what, double value, double low, double high)
    {
        if (value >= low && value <= high) return true;
        Bad($"{what} is {Num.Shortest(low)} to {Num.Shortest(high)}, not {Num.Shortest(value)}.");
        return false;
    }

    /// <summary>The number of one of some words, or -1 and the command is refused.</summary>
    internal int Choice(string what, string value, string[] choices)
    {
        int at = Array.IndexOf(choices, value);
        if (at < 0) Bad($"{what} is one of: {string.Join(", ", choices)}; not \"{value}\".");
        return at;
    }

    /// <summary>A pattern that is there, or null and the command is refused.</summary>
    internal TrackerPattern? Pattern(int number)
    {
        if (number >= 0 && number < Now.Patterns.Length && Now.Patterns[number].Exists) return Now.Patterns[number];
        NotThere($"pattern {number}");
        return null;
    }

    /// <summary>Whether a channel is there.</summary>
    internal bool HasChannel(int number)
    {
        if (number >= 1 && number <= Now.Channels.Length) return true;
        NotThere($"channel {number}");
        return false;
    }

    /// <summary>Whether a row of a pattern is there.</summary>
    internal bool HasRow(TrackerPattern p, int row)
    {
        if (row >= 0 && row < p.Rows) return true;
        NotThere($"row {row}: this pattern has the rows 0 to {p.Rows - 1}");
        return false;
    }

    /// <summary>A sample, or null and the command is refused.</summary>
    internal TrackerSample? Sample(int number)
    {
        if (number >= 1 && number <= Now.Samples.Length) return Now.Samples[number - 1];
        NotThere($"sample {number}");
        return null;
    }

    /// <summary>An instrument, or null and the command is refused.</summary>
    internal TrackerInstrument? Instrument(int number)
    {
        if (number >= 1 && number <= Now.Instruments.Length) return Now.Instruments[number - 1];
        NotThere($"instrument {number}");
        return null;
    }

    /// <summary>A selection inside its pattern, or null and the command is refused.</summary>
    internal TrackerSelection? Inside(TrackerSelection s)
    {
        TrackerPattern? p = Pattern(s.Pattern);
        if (p is null) return null;
        if (Math.Max(s.Row1, s.Row2) >= 0 && Math.Min(s.Row1, s.Row2) < p.Rows && Math.Max(s.Channel1, s.Channel2) >= 1 && Math.Min(s.Channel1, s.Channel2) <= p.Channels)
        {
            return CellBlocks.Sorted(s, p.Rows, p.Channels);
        }

        NotThere($"cell of pattern {s.Pattern} in this selection");
        return null;
    }

    /// <summary>Puts a pattern in its place.</summary>
    internal void SetPattern(int number, TrackerPattern p)
    {
        TrackerPattern[] all = [.. Now.Patterns];
        all[number] = p;
        Now = Now with { Patterns = [.. all] };
    }

    /// <summary>Puts cells in a pattern.</summary>
    internal void SetCells(int number, TrackerCell[] cells) => SetPattern(number, Now.Patterns[number] with { Cells = [.. cells] });

    /// <summary>Puts a sample in its place.</summary>
    internal void SetSample(int number, TrackerSample s)
    {
        TrackerSample[] all = [.. Now.Samples];
        all[number - 1] = s;
        Now = Now with { Samples = [.. all] };
    }

    /// <summary>Puts an instrument in its place.</summary>
    internal void SetInstrument(int number, TrackerInstrument i)
    {
        TrackerInstrument[] all = [.. Now.Instruments];
        all[number - 1] = i;
        Now = Now with { Instruments = [.. all] };
    }

    /// <summary>Remembers where the numbers of a kind of statement went: by old number the new one, or -1.</summary>
    internal void Move(string kind, int[] to) => moves[kind] = to;

    /// <summary>Where a number went; -1 when it is gone.</summary>
    internal int Moved(string kind, int number)
    {
        if (!moves.TryGetValue(kind, out int[]? to)) return number;
        return number < to.Length ? to[number] : number;
    }

    /// <summary>Reads the sound of a sample; false and refused when its file cannot be used.</summary>
    /// <param name="number">The sample, from 1.</param>
    /// <param name="replaced">The file gets another one in its place, so it need not be there.</param>
    internal bool Load(int number, bool replaced = false)
    {
        TrackerSample? now = Sample(number);
        if (now is null) return false;
        TextSection? s = Reading.Map.Find("sample", number);
        if (sounds.Contains(number) || s is null || s.Result is null || s.Result.Sample is null || s.Result.Sample.Path.Length == 0) return true;
        SampleText t = s.Result.Sample;
        t.Loaded = null;
        t.Issues.Clear();
        TrackerSample loaded = SampleLoader.Load(s.Text, t, samples);
        foreach (TrackerIssue i in t.Issues)
        {
            if (i.Severity != TrackerSeverity.Error) continue;
            if (replaced)
            {
                SetSample(number, now with { Loop = t.Sample.Loop, Sustain = t.Sample.Sustain });   // the loops of the text stay with the sample
                return true;
            }

            Refuse("AMP7092", $"Sample {number} has an error in the text; repair it first: {i.Message}", i.Place with { Line = s.Line + i.Place.Line });
            return false;
        }

        sounds.Add(number);
        TrackerSample[] all = [.. Before.Samples];
        all[number - 1] = loaded;
        Before = Before with { Samples = [.. all] };
        SetSample(number, loaded);
        return true;
    }

    /// <summary>The bytes of a file: a new one, or one beside the text; null when it is not there.</summary>
    internal TrackerSampleBytes? File(string path)
    {
        foreach (TextFile f in Files)
        {
            if (f.Path == path) return new TrackerSampleBytes(f.Bytes, "");
        }

        return samples(path);
    }

    /// <summary>A sample of a WAV file, with a name; null and refused when the file cannot be used.</summary>
    internal TrackerSample? Take(string path, string name)
    {
        string wrong = SamplePaths.Wrong(path);
        if (wrong.Length > 0)
        {
            Bad(wrong);
            return null;
        }

        SampleText t = new SampleText { Path = path, At = new Word(WordKind.Text, 0, 0, path, false), Sample = new TrackerSample { Name = name } };
        TrackerSample s = SampleLoader.Load("", t, samples);
        foreach (TrackerIssue i in t.Issues)
        {
            if (i.Severity != TrackerSeverity.Error) continue;
            Refuse(i.Code == "AMP7021" ? "AMP7090" : "AMP7093", i.Message, TrackerPlace.None);
            return null;
        }

        return s;
    }

    /// <summary>Puts a changed sound in a new file, and says so in the sample.</summary>
    internal TrackerSample Write(TrackerSample s, string beside)
    {
        int slash = beside.LastIndexOf('/'), dot = beside.LastIndexOf('.');
        string folder = slash < 0 ? "" : beside.Substring(0, slash + 1), stem = beside.Substring(slash + 1, (dot > slash ? dot : beside.Length) - slash - 1);
        int dash = stem.LastIndexOf('-');
        if (dash > 0 && Num.Int(stem.Substring(dash + 1), -1) >= 2) stem = stem.Substring(0, dash);
        if (stem.Length == 0) stem = "sample";
        int n = 2;
        while (IsTaken($"{folder}{stem}-{Num.Text(n)}.wav")) n++;
        string path = $"{folder}{stem}-{Num.Text(n)}.wav";
        TrackerSample made = s with { TextPath = path, Sha256 = Hashing.OfSamples(s.Data.Span), Missing = false, ExternalPath = null };
        Files.Add(new TextFile(path, WavFile.Write(made)));
        return made;
    }

    private bool IsTaken(string path)
    {
        foreach (TrackerSample s in Now.Samples)
        {
            if (s.TextPath == path) return true;
        }

        return File(path) is not null;
    }
}
