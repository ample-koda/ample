using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Ample.Engine.Tracker;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Patterns and instruments of another module, as the commands that put them in this one.</summary>
/// <param name="Commands">The commands, in order: one step of Undo.</param>
/// <param name="Files">The samples, by their path in the project; they are written first.</param>
/// <param name="Notes">What a person should know.</param>
public sealed record TrackerTake(IReadOnlyList<TrackerEditCommand> Commands, IReadOnlyList<(string Path, byte[] Bytes)> Files, IReadOnlyList<string> Notes)
{
    /// <summary>Plans it. Everything gets a new number behind what is there.</summary>
    /// <param name="into">The module that gets them.</param>
    /// <param name="from">The other module.</param>
    /// <param name="patterns">Its patterns, from 0.</param>
    /// <param name="instruments">Its instruments that must come along although the patterns do not use them, from 1.</param>
    /// <param name="folder">The folder for the samples in the project.</param>
    /// <param name="free">Gives a path that no file has.</param>
    /// <param name="written">Says a path as the text writes it.</param>
    /// <returns>The plan.</returns>
    public static TrackerTake Plan(
        TrackerModule into, TrackerModule from, IReadOnlyList<int> patterns, IReadOnlyList<int> instruments, string folder, Func<string, string?> free, Func<string, string> written)
    {
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(free);
        ArgumentNullException.ThrowIfNull(written);
        List<TrackerEditCommand> commands = [];
        List<(string, byte[])> files = [];
        List<string> notes = [];
        bool theirs = from.ByInstruments, ours = into.ByInstruments;
        if (theirs && !ours)
        {
            commands.Add(new TrackerEditCommand.ToInstruments());
            notes.Add("This module gets instruments, one per sample, because the other one has them.");
        }

        // what the patterns name, and what was asked for
        SortedSet<int> used = [.. instruments];
        foreach (int p in patterns) foreach (TrackerCell cell in from.Patterns[p].Cells) if (cell.Instrument > 0) used.Add(cell.Instrument);
        used.RemoveWhere(i => i > (theirs ? from.Instruments.Length : from.Samples.Length));
        SortedSet<int> samples = [];
        foreach (int i in used)
        {
            if (!theirs) samples.Add(i);
            else foreach (NoteMapEntry e in from.Instruments[i - 1].Map) if (e.Sample > 0 && e.Sample <= from.Samples.Length) samples.Add(e.Sample);
        }

        Dictionary<int, int> sampleNumbers = [], sounds = [];
        int nextSample = into.Samples.Length, nextInstrument = ours ? into.Instruments.Length : theirs ? into.Samples.Length : 0;
        foreach (int number in samples)
        {
            TrackerSample s = from.Samples[number - 1];
            sampleNumbers[number] = ++nextSample;
            if (s.Opl is not null) notes.Add($"Sample {N(number)} is an FM sound: load its patch in the new place.");
            if (free($"{folder}/{nextSample.ToString("00", CultureInfo.InvariantCulture)}-{TrackerNewFiles.SafeStem(s.Name.Length > 0 ? s.Name : "sample")}.wav") is not { } path) continue;
            files.Add((path, TrackerSongActions.WavOf(s.Frames > 0 ? s : s with { Data = new short[1], Frames = 1, Channels = 1 })));
            commands.Add(new TrackerEditCommand.SampleAdd(written(path), s.Name, nextSample));
            Fields(from, into, "sample", number, (field, value) => commands.Add(new TrackerEditCommand.SampleSet(sampleNumbers[number], field, value)), ["name", "stored"]);
            if (s.Loop is { } loop) commands.Add(new TrackerEditCommand.LoopSet(nextSample, loop.Start, loop.End, loop.Kind == LoopKind.PingPong, false, loop.OneShotFirst));
            if (s.Sustain is { } sustain) commands.Add(new TrackerEditCommand.LoopSet(nextSample, sustain.Start, sustain.End, sustain.Kind == LoopKind.PingPong, true));
            if (!s.Cues.IsDefaultOrEmpty) commands.Add(new TrackerEditCommand.CuesSet(nextSample, s.Cues));
        }

        bool lastlyInstruments = ours || theirs;
        foreach (int number in used)
        {
            if (!lastlyInstruments)
            {
                sounds[number] = sampleNumbers[number];
                continue;
            }

            int now = sounds[number] = ++nextInstrument;
            TrackerInstrument i = theirs ? from.Instruments[number - 1] : TrackerInstrument.Empty;
            commands.Add(new TrackerEditCommand.InstrumentAdd(theirs ? i.Name : from.Samples[number - 1].Name, theirs ? 0 : sampleNumbers[number], now));
            if (!theirs) continue;
            foreach ((int first, int last, int sample, int shift) in TrackerSongActions.Ranges(i.Map))
            {
                if (!sampleNumbers.TryGetValue(sample, out int there)) continue;
                string a = CellCodec.NoteName((byte)first), b = CellCodec.NoteName((byte)last);
                commands.Add(new TrackerEditCommand.MapSet(now, a, b, there, string.Empty));
                if (shift != 0) commands.Add(new TrackerEditCommand.MapTranspose(now, shift, a, b));
            }

            Fields(from, into, "instrument", number, (field, value) => commands.Add(new TrackerEditCommand.InstrumentSet(now, field, value)), ["name", "plugin", "tuning"]);
            if (i.Plugin > 0) notes.Add($"Instrument {N(number)} plays a plugin; that did not come along.");
            if (i.Tuning is not null) notes.Add($"Instrument {N(number)} has a tuning; that did not come along.");
            foreach ((string name, TrackerEnvelope e) in new[] { ("volume", i.VolumeEnvelope), ("pan", i.PanEnvelope), (i.PitchEnvelope.IsFilter ? "filter" : "pitch", i.PitchEnvelope) })
            {
                if (e.Points.Length > 0) commands.Add(new TrackerEditCommand.EnvelopeSet(now, name, EnvelopeText(e)));
            }
        }

        int channels = into.Channels.Length, most = patterns.Count == 0 ? 0 : from.Channels.Length;
        for (; channels < most; channels++) commands.Add(new TrackerEditCommand.ChannelAdd(null, from.Channels[channels].Name));
        int nextPattern = into.Patterns.Length;
        foreach (int number in patterns)
        {
            TrackerPattern p = from.Patterns[number];
            commands.Add(new TrackerEditCommand.PatternAdd(p.Rows, p.Name, nextPattern));
            TrackerPattern numbered = p with { Cells = [.. p.Cells.Select(c => c.Instrument > 0 && sounds.TryGetValue(c.Instrument, out int s) ? c with { Instrument = (byte)Math.Min(255, s) } : c)] };
            TrackerModule other = @from with { Patterns = from.Patterns.SetItem(number, numbered) };
            string block = CellCodec.WriteBlock(other, new TrackerSelection(number, 0, 1, TrackerColumn.Note, p.Rows - 1, p.Channels, TrackerColumn.Param));
            commands.Add(new TrackerEditCommand.Paste(nextPattern++, 0, 1, block));
        }

        if (nextInstrument > 255) notes.Add("A cell can name 255 instruments; the ones above that are not reached.");
        return new TrackerTake(commands, files, notes);
    }

    /// <summary>An envelope as the text behind its name.</summary>
    /// <param name="e">The envelope.</param>
    /// <returns>For example <c>on sustain 1..1 { 0:64 10:48 }</c>.</returns>
    public static string EnvelopeText(TrackerEnvelope e)
    {
        ArgumentNullException.ThrowIfNull(e);
        StringBuilder text = new();
        if (e.On) text.Append("on ");
        if (e.Carry) text.Append("carry ");
        if (e.Loop is { } loop) text.Append($"loop {N(loop.Start)}..{N(loop.End)} ");
        if (e.Sustain is { } sustain) text.Append($"sustain {N(sustain.Start)}..{N(sustain.End)} ");
        if (e.ReleaseNode is { } release) text.Append($"release {N(release)} ");
        text.Append('{');
        foreach (EnvelopePoint p in e.Points) text.Append($" {N(p.Tick)}:{N(p.Value)}");
        return text.Append(" }").ToString();
    }

    // the values that are not what a new one has
    private static void Fields(TrackerModule from, TrackerModule into, string place, int number, Action<string, string> set, string[] without)
    {
        TrackerModule fresh = place == "sample" ? into with { Samples = [TrackerSample.Empty] } : into with { Instruments = [TrackerInstrument.Empty] };
        IReadOnlyDictionary<string, string> usual = TrackerPanelValues.Of(fresh, place, 1);
        IReadOnlyDictionary<string, string> theirs = TrackerPanelValues.Of(from, place, number);
        HashSet<string> done = [];
        foreach (TrackerField field in TrackerCommandTable.Panel(place).Fields)
        {
            string value = theirs.GetValueOrDefault(field.Name, string.Empty);
            if (without.Contains(field.Name) || value == usual.GetValueOrDefault(field.Name)) continue;
            // the panel's own way gives the words that the text has (vibrato is one statement)
            TrackerEditCommand? made = TrackerCommands.SetValue(from, place, number, field.Name, value, out _);
            (string name, string text) = made switch
            {
                TrackerEditCommand.SampleSet s => (s.Field, s.Value),
                TrackerEditCommand.InstrumentSet i => (i.Field, i.Value),
                _ => (string.Empty, string.Empty),
            };
            if (name.Length > 0 && done.Add(name)) set(name, text);
        }
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);
}
