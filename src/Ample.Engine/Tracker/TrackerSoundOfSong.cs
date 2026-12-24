using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Ample.Tracker;

namespace Ample.Engine.Tracker;

/// <summary>Builds a song for a sample: with the control store and the plugins of the host, into its takebank.</summary>
/// <param name="doc">The song, with its components expanded.</param>
/// <param name="options">What to build.</param>
/// <param name="token">Cancels.</param>
/// <returns>The report, and the bank its takes are in.</returns>
public delegate Task<(BuildReport Report, Takebank Bank)> TrackerSongBuild(AmpleDocument doc, BuildOptions options, CancellationToken token);

/// <summary>A sound made for a sample.</summary>
/// <param name="Left">The left side, or the only one.</param>
/// <param name="Right">The right side, or null.</param>
/// <param name="Rate">Frames per second.</param>
public sealed record TrackerSongSound(float[] Left, float[]? Right, int Rate)
{
    /// <summary>The sound as a WAV of 16 bits, which every module format can hold.</summary>
    /// <returns>The file.</returns>
    public byte[] ToWav()
    {
        static short[] Steps(float[] side)
        {
            short[] made = new short[side.Length];
            for (int i = 0; i < made.Length; i++) made[i] = (short)Math.Clamp(Math.Round(side[i] * 32768.0, MidpointRounding.AwayFromZero), short.MinValue, short.MaxValue);
            return made;
        }

        return Right is null ? Wav.Encode(Steps(Left), Rate) : StereoWav.Encode(new StereoBuffer(Steps(Left), Steps(Right)), Rate);
    }

    /// <summary>A part of it.</summary>
    /// <param name="from">The first frame.</param>
    /// <param name="frames">How many; what is not there is silent.</param>
    /// <returns>The part.</returns>
    public TrackerSongSound Part(long from, int frames)
    {
        float[] Cut(float[] side)
        {
            float[] made = new float[frames];
            long skip = Math.Max(0, -from), first = Math.Max(0, from), count = Math.Min(frames - skip, side.Length - first);
            if (count > 0) Array.Copy(side, first, made, skip, count);
            return made;
        }

        return new TrackerSongSound(Cut(Left), Right is null ? null : Cut(Right), Rate);
    }

    /// <summary>The same without the silence at its end.</summary>
    /// <param name="keep">The frames that stay at least.</param>
    /// <returns>The sound.</returns>
    public TrackerSongSound WithoutTail(int keep)
    {
        const float quiet = 1f / 16384;   // two steps of 16 bits
        int end = Left.Length;
        while (end > keep && Math.Abs(Left[end - 1]) < quiet && (Right is null || Math.Abs(Right[end - 1]) < quiet)) end--;
        return end == Left.Length ? this : Part(0, end);
    }

    /// <summary>Whether there is nothing to hear.</summary>
    public bool Silent => Array.TrueForAll(Left, v => v == 0) && (Right is null || Array.TrueForAll(Right, v => v == 0));
}

/// <summary>What an instrument is recorded from.</summary>
/// <param name="Low">The lowest note, a MIDI number (60 is C-5).</param>
/// <param name="High">The highest note.</param>
/// <param name="Step">Semitones from one recording to the next.</param>
/// <param name="Hold">How long a key is down, in seconds.</param>
/// <param name="Tail">How long it may ring after that, in seconds.</param>
/// <param name="Velocity">How hard the key is hit, 1 to 127.</param>
public sealed record TrackerRecordOptions(int Low = 36, int High = 84, int Step = 3, double Hold = 2, double Tail = 1, int Velocity = 100)
{
    /// <summary>The notes that are recorded, from low to high.</summary>
    /// <returns>The notes.</returns>
    public IReadOnlyList<int> Notes()
    {
        List<int> all = [];
        for (int note = Low; note <= High; note += Step) all.Add(note);
        return all;
    }

    /// <summary>What is wrong with the choice, or null.</summary>
    /// <returns>One sentence.</returns>
    public string? Problem() =>
        Low < 0 || High > 119 || Low > High ? "The notes go from C-0 to B-9, the lowest first."
        : Step is < 1 or > 12 ? "The step is 1 to 12 semitones."
        : !(Hold is >= 0.05 and <= 30) || !(Tail is >= 0 and <= 30) ? "A note is held for 0.05 to 30 seconds and rings for at most 30."
        : Velocity is < 1 or > 127 ? "The strength of a key is 1 to 127."
        : null;
}

/// <summary>Samples made of the song: some bars of a block or of the whole song, and an instrument recorded note by note. The build engine makes the sound, so it is what the song plays.</summary>
/// <param name="parse">Reads a song with its components expanded.</param>
/// <param name="spec">The block types.</param>
/// <param name="build">Builds.</param>
public sealed class TrackerSoundOfSong(Func<string, AmpleDocument> parse, SpecData spec, TrackerSongBuild build)
{
    private const int MostBars = 256;   // where a placement of the song can end

    /// <summary>The blocks that give a sound, the master first.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>Their names.</returns>
    public IReadOnlyList<string> Sounding(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return [.. doc.Blocks.Where(b => b.Type == "master" || Output(b) is not null).OrderBy(b => b.Type == "master" ? 0 : 1).Select(b => b.Name)];
    }

    /// <summary>The blocks that an instrument can be recorded from: they play notes and give a sound.</summary>
    /// <param name="doc">The song.</param>
    /// <returns>Their names.</returns>
    public IReadOnlyList<string> Playable(AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        return [.. doc.Blocks.Where(b => Output(b) is not null && NotesInput(b) is not null).Select(b => b.Name)];
    }

    /// <summary>The sound of some bars, frame for frame as the song has them.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block, or the master.</param>
    /// <param name="first">The first bar of the song, from 1.</param>
    /// <param name="bars">How many.</param>
    /// <param name="token">Cancels.</param>
    /// <returns>The sound.</returns>
    /// <exception cref="AmpleException">AMP5458: there is no such block, or it was not built.</exception>
    public async Task<TrackerSongSound> BarsAsync(string song, string block, int first, int bars, CancellationToken token)
    {
        AmpleDocument doc = Read(song);
        BlockNode node = doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw Bad($"There is no block '{block}' in the song.");
        if (first < 1 || bars is < 1 or > MostBars || first > 100_000) throw Bad($"The bars go from 1 on, at most {MostBars} at once.");
        SongClock clock = BuildEngine.SongClockOf(doc, "bake");
        int perBar = clock.IsConstant ? BuildEngine.Clock(doc).SamplesPerBar : 0;
        long frames = clock.IsConstant ? (long)bars * perBar : clock.Frames(first, bars);
        if (frames > int.MaxValue / 8) throw Bad("That is too long for a sample.");
        TrackerSongSound sound = await SoundAsync(doc, node, token).ConfigureAwait(false);
        // a block that is not on the time of the song begins with its first part
        int origin = BlockTiming.IsTimeline(node) || BlockTiming.IsArranged(node, doc, []) ? 1 : BlockTiming.Origin(node, doc, []);
        TrackerSongSound cut = sound.Part(
            clock.IsConstant ? (long)(first - Math.Max(1, origin)) * perBar : clock.BarStart(first) - clock.BarStart(Math.Max(1, origin)), (int)frames);
        return cut.Silent ? throw Bad($"{block} is silent in bars {first} to {first + bars - 1}.") : cut;
    }

    /// <summary>Records an instrument block note by note.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="options">The notes.</param>
    /// <param name="token">Cancels.</param>
    /// <returns>A sound per note, from low to high; a note that gives nothing is left out.</returns>
    /// <exception cref="AmpleException">AMP5458: it is no instrument, or it was not built.</exception>
    public async Task<IReadOnlyList<(int Note, TrackerSongSound Sound)>> NotesAsync(string song, string block, TrackerRecordOptions options, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Problem() is { } problem) throw Bad(problem);
        AmpleDocument doc = Read(song);
        (string probe, int slot) = Probe(song, doc, block, options);
        AmpleDocument recorded = Read(probe);
        BlockNode node = recorded.Blocks.First(b => b.Name == block);
        TrackerSongSound all = await SoundAsync(recorded, node, token).ConfigureAwait(false);
        int perBar = BuildEngine.Clock(recorded).SamplesPerBar, frames = checked(slot * perBar), least = Math.Max(1, all.Rate / 100);
        List<(int, TrackerSongSound)> made = [];
        IReadOnlyList<int> notes = options.Notes();
        for (int i = 0; i < notes.Count; i++)
        {
            TrackerSongSound one = all.Part((long)i * frames, frames).WithoutTail(least);
            if (!one.Silent) made.Add((notes[i], one));
        }

        return made.Count > 0 ? made : throw Bad($"{block} gives no sound for these notes.");
    }

    /// <summary>The song in which an instrument plays one note per slot and nothing else.</summary>
    /// <param name="song">The song.</param>
    /// <param name="doc">The same, read.</param>
    /// <param name="block">The instrument.</param>
    /// <param name="options">The notes.</param>
    /// <returns>The text, and the bars of a slot.</returns>
    /// <exception cref="AmpleException">AMP5458: it is no instrument, or the notes take too long.</exception>
    internal (string Text, int Slot) Probe(string song, AmpleDocument doc, string block, TrackerRecordOptions options)
    {
        BlockNode node = doc.Blocks.FirstOrDefault(b => b.Name == block) ?? throw Bad($"There is no block '{block}' in the song.");
        if (NotesInput(node) is not { } input || Output(node) is null) throw Bad($"{block} is no instrument that plays notes.");
        // in a song with later tempos the notes are recorded at the tempo and in the meter that the instrument starts with
        int at = Math.Max(1, BlockTiming.Origin(node, doc, []));
        double beats = SongPlaces.BeatsIn(doc.Project, at), tempo = SongPlaces.TempoAt(doc.Project, at), bar = beats * 60 / tempo;
        int slot = Math.Max(1, (int)Math.Ceiling((options.Hold + options.Tail) / bar - 1e-9)), total = checked(slot * options.Notes().Count);
        if (total > MostBars) throw Bad($"That takes {total} bars at the tempo of this song and at most {MostBars} fit: choose fewer or shorter notes.");
        string hold = Math.Min(options.Hold * tempo / 60, slot * beats).ToString("0.######", CultureInfo.InvariantCulture);
        string name = TrackerSongActions.FreeName(doc, block + "_record");
        StringBuilder clip = new();
        clip.Append(CultureInfo.InvariantCulture, $"midi-clip {Edits.Quote(name)} at 1 for {total} {{\n  notes");
        IReadOnlyList<int> notes = options.Notes();
        for (int i = 0; i < notes.Count; i++) clip.Append(CultureInfo.InvariantCulture, $" {(i * slot) + 1}:0:{hold}:{notes[i]}:{options.Velocity}");
        clip.Append(CultureInfo.InvariantCulture, $"\n  bars {total}\n}}");
        (int top, int bottom) = SongPlaces.MeterAt(doc.Project, at);
        string text = SongPlaces.Changes(doc.Project) ? Edited(song, d => TimelineEdits.All(d, spec, [], tempo, (top, bottom))) : song;
        // the notes that came in go away first: an input that sums two clips would play both
        for (int i = node.Froms.Count(f => f.Input == input.Name); i > 0; i--) text = Edited(text, d => Edits.Disconnect(d, block, input.Name));
        text = Edited(text, d => Edits.SetParts(d, block, [new Part(1, total, string.Empty)]));
        text = Edited(text, d => Edits.InsertBlocks(d, clip.ToString()));
        return (Edited(text, d => Edits.Connect(d, spec, name, "notes", block, input.Name)), slot);
    }

    /// <summary>The commands that make an instrument of recorded notes: a sample per note, and every key plays the nearest one.</summary>
    /// <param name="module">The module that gets it.</param>
    /// <param name="name">The name of the instrument.</param>
    /// <param name="recorded">The notes and the path of each as the module writes it.</param>
    /// <returns>The commands, or why it cannot be.</returns>
    public static (IReadOnlyList<TrackerEditCommand> Commands, string? Problem) Instrument(TrackerModule module, string name, IReadOnlyList<(int Note, string Path, int Rate)> recorded)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(recorded);
        if (recorded.Count == 0) return ([], "There is nothing to make an instrument of.");
        if (!module.ByInstruments) return ([], "This module plays samples only. Use \"Turn into instruments\" first, or change its format to XM, IT or MPTM.");
        List<TrackerEditCommand> all = [];
        int first = module.Samples.Length + 1, instrument = module.Instruments.Length + 1;
        for (int i = 0; i < recorded.Count; i++)
        {
            (int note, string path, int rate) = recorded[i];
            all.Add(new TrackerEditCommand.SampleAdd(path, $"{name} {TrackerNoteName(note)}"));
            // C-5 plays a sample at its rate: with this rate the key of the note plays the recording as it was made
            all.Add(new TrackerEditCommand.SampleSet(first + i, "rate", RateOf(note, rate).ToString(CultureInfo.InvariantCulture)));
        }

        all.Add(new TrackerEditCommand.InstrumentAdd(name, first));
        IReadOnlyList<(int From, int To)> keys = Nearest([.. recorded.Select(r => r.Note)]);
        for (int i = 0; i < keys.Count; i++)
        {
            if (keys[i].From <= keys[i].To) all.Add(new TrackerEditCommand.MapSet(instrument, TrackerNoteName(keys[i].From), TrackerNoteName(keys[i].To), first + i, string.Empty));
        }

        return (all, null);
    }

    /// <summary>The rate at C-5 of a recording of another note.</summary>
    /// <param name="note">The note that was recorded.</param>
    /// <param name="rate">The rate of the recording.</param>
    /// <returns>The rate.</returns>
    public static int RateOf(int note, int rate)
    {
        // sample-math-ok: a whole number of frames for the header of a sample, rounded far above the last bit
        double at = rate * Math.Pow(2, (60 - note) / 12.0);
        return (int)Math.Clamp(Math.Round(at), 1, int.MaxValue / 2);
    }

    /// <summary>The keys, 0 to 119, for which each note is the nearest; halfway goes to the lower recording, which is played faster and so stays bright.</summary>
    /// <param name="notes">The recorded notes from low to high.</param>
    /// <returns>First and last key per note.</returns>
    public static IReadOnlyList<(int From, int To)> Nearest(IReadOnlyList<int> notes)
    {
        ArgumentNullException.ThrowIfNull(notes);
        List<(int, int)> all = [];
        int from = 0;
        for (int i = 0; i < notes.Count; i++)
        {
            int to = i + 1 < notes.Count ? (notes[i] + notes[i + 1]) / 2 : 119;
            all.Add((from, to));
            from = to + 1;
        }

        return all;
    }

    private static string TrackerNoteName(int note) => Names[note % 12] + (note / 12).ToString(CultureInfo.InvariantCulture);

    private static readonly string[] Names = ["C-", "C#", "D-", "D#", "E-", "F-", "F#", "G-", "G#", "A-", "A#", "B-"];

    private static AmpleException Bad(string message) => new("AMP5458", message);

    private AmpleDocument Read(string song)
    {
        AmpleDocument doc = parse(song);
        return doc.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error) is { } error ? throw Bad($"The song has an error on line {error.Line}: {error.Message}") : doc;
    }

    private string Edited(string text, Func<AmpleDocument, EditResult> change)
    {
        EditResult edit = change(Parser.Parse(text, spec));
        return edit.Ok ? Edits.Apply(text, edit.Edits) : throw Bad(edit.Error!);
    }

    private PortSpec? NotesInput(BlockNode block) =>
        spec.Templates.TryGetValue(block.Type, out TemplateSpec? t) && block.Type != "tracker" ? t.Inputs.FirstOrDefault(p => p.Type == "midi" && p.Name == "notes") : null;

    private PortSpec? Output(BlockNode block) => spec.Templates.TryGetValue(block.Type, out TemplateSpec? t) ? t.Outputs.FirstOrDefault(p => p.Type == "audio") : null;

    private async Task<TrackerSongSound> SoundAsync(AmpleDocument doc, BlockNode node, CancellationToken token)
    {
        (BuildReport report, Takebank bank) = await build(doc, new BuildOptions("bake", null, node.Name), token).ConfigureAwait(false);
        BlockResult? made = report.Blocks.FirstOrDefault(b => b.Block == node.Name);
        if (made?.TakeId is not { } take)
        {
            string? why = report.Blocks.FirstOrDefault(b => b.Status == "failed")?.Message ?? made?.Message;
            throw Bad(string.IsNullOrEmpty(why) ? $"{node.Name} was not built." : $"{node.Name} was not built: {why}");
        }

        string role = node.Type == "master" ? "master" : Output(node)?.Name ?? "audio";
        IReadOnlyList<TakeDataRef> data = bank.GetTake(take).Data;
        TakeDataRef sound = data.FirstOrDefault(d => d.Role == role) ?? data.FirstOrDefault(d => d.Role is "audio" or "master") ?? throw Bad($"{node.Name} has no sound.");
        using Stream stream = bank.OpenData(sound.DataId);
        using MemoryStream copy = new();
        await stream.CopyToAsync(copy, token).ConfigureAwait(false);
        (float[] left, float[] right, bool stereo, int rate) = FloatTake.Decode(copy.GetBuffer().AsSpan(0, (int)copy.Length));
        return new TrackerSongSound(left, stereo ? right : null, rate);
    }
}
