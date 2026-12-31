using System.Globalization;
using System.IO;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The sound of a key in the piano roll from the instrument that plays the roll's notes: its live twin (the one Fuse and Pulse make,
/// <see cref="FuseInstruments.Create"/>) plays one note and the first seconds become a WAV. A General MIDI instrument keeps its own path
/// (<see cref="GmNoteSounds"/>); an instrument without a twin gets the plain tone, and <see cref="Voice.Why"/> says why.
/// </summary>
public static class RollAudition
{
    /// <summary>The length of the auditioned note in beats.</summary>
    public const double NoteBeats = 1;

    /// <summary>The longest audition in seconds (the note and its release).</summary>
    public const double MaxSeconds = 3;

    /// <summary>The instrument that plays a block of the roll, and its twin for one note, or why it has none.</summary>
    /// <param name="Block">The instrument block, or null when no instrument reads the roll's notes.</param>
    /// <param name="Twin">The twin with the note at its first frame, or null.</param>
    /// <param name="Why">Why there is no twin, or null.</param>
    public sealed record Voice(BlockNode? Block, IStreamingInstrument? Twin, string? Why);

    /// <summary>The category of the note steps (transpose, chord, arpeggiator...) that sit between a clip and its instrument.</summary>
    public const string NoteSteps = "MIDI effects";

    /// <summary>The instrument that plays the roll's notes and the note steps between them, in the order the notes go through them.</summary>
    /// <param name="Instrument">The instrument block.</param>
    /// <param name="Steps">The note steps from the roll's block to the instrument (empty when it reads the block directly).</param>
    public sealed record Route(BlockNode Instrument, IReadOnlyList<BlockNode> Steps);

    /// <summary>
    /// The instrument that plays the notes of the roll's block: the block itself when it is an instrument, else the nearest instrument that reads it,
    /// directly or through note steps (<see cref="NoteSteps"/>), with the steps on the way.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block of the roll.</param>
    /// <param name="spec">The templates, to know the note steps; null finds only an instrument that reads the block directly.</param>
    /// <returns>The route, or null.</returns>
    public static Route? RouteOf(AmpleDocument? doc, string? block, SpecData? spec = null)
    {
        if (doc is null || block is null) return null;
        BlockNode? own = doc.Blocks.FirstOrDefault(b => b.Name == block);
        if (own is null) return null;
        if (StreamingInstruments.Types.Contains(own.Type)) return new Route(own, []);
        Dictionary<string, BlockNode?> cameFrom = new(StringComparer.Ordinal) { [block] = null };
        List<string> wave = [block];
        while (wave.Count > 0)
        {
            List<string> next = [];
            foreach (string from in wave)
            {
                foreach (BlockNode reader in doc.Blocks.Where(b => b.Froms.Any(f => f.Block == from)))
                {
                    if (StreamingInstruments.Types.Contains(reader.Type)) return new Route(reader, StepsTo(doc, cameFrom, from));
                    if (IsNoteStep(spec, reader.Type) && cameFrom.TryAdd(reader.Name, doc.Blocks.First(b => b.Name == from))) next.Add(reader.Name);
                }
            }

            wave = next;
        }

        return null;
    }

    // the steps that lead to `last` (a step, or the roll's block itself), first step first
    private static List<BlockNode> StepsTo(AmpleDocument doc, Dictionary<string, BlockNode?> cameFrom, string last)
    {
        List<BlockNode> steps = [];
        for (string at = last; cameFrom[at] is { } before; at = before.Name) steps.Insert(0, doc.Blocks.First(b => b.Name == at));
        return steps;
    }

    /// <summary>The instrument of <see cref="RouteOf"/>.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block of the roll.</param>
    /// <param name="spec">The templates, to know the note steps.</param>
    /// <returns>The instrument, or null.</returns>
    public static BlockNode? InstrumentOf(AmpleDocument? doc, string? block, SpecData? spec = null) => RouteOf(doc, block, spec)?.Instrument;

    private static bool IsNoteStep(SpecData? spec, string type) =>
        spec is not null && spec.Templates.TryGetValue(type, out TemplateSpec? template) && template.Category == NoteSteps;

    /// <summary>
    /// The notes a key gives the instrument: one note at the key's pitch, through every note step on the way as the build runs them
    /// (<see cref="MidiEffects"/>, the seed the build gives the step), so a transpose of +12 is heard an octave up and a chord step plays the chord.
    /// </summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The song.</param>
    /// <param name="steps">The note steps (<see cref="Route.Steps"/>).</param>
    /// <param name="pitch">The pitch of the key.</param>
    /// <param name="velocity">The velocity (1-127).</param>
    /// <param name="rate">The rate of the audition.</param>
    /// <param name="beats">The length of the note in beats (the hover of a note plays it at its own length).</param>
    /// <returns>The notes as the instrument reads them (JSON).</returns>
    public static byte[] Notes(SpecData spec, string projectRoot, AmpleDocument doc, IReadOnlyList<BlockNode> steps, int pitch, int velocity, int rate, double beats = NoteBeats)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(steps);
        double length = beats > 0 && double.IsFinite(beats) ? beats : NoteBeats;
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"{{\"notes\":[{{\"bar\":1,\"beat\":0,\"beats\":{length},\"pitch\":{Math.Clamp(pitch, 0, 127)},\"velocity\":{Math.Clamp(velocity, 1, 127)}}}]}}"));
        foreach (BlockNode step in steps)
        {
            if (MidiEffects.All.FirstOrDefault(r => r.BlockType == step.Type) is not { } renderer || !spec.Templates.TryGetValue(step.Type, out TemplateSpec? template)) continue;
            RenderRequest request = RollClipNotes.Request(doc, step, template, rate, 1, notes, projectRoot);
            IReadOnlyList<RenderOutput> made = renderer.RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            notes = made.FirstOrDefault(o => o.Role == "notes")?.Data ?? notes;
        }

        return notes;
    }

    /// <summary>
    /// What a sound of a key is made from: the lines of the instrument and of the note steps on the way, the files the instrument plays from (their content,
    /// as the twins' keys name them), the song's clock and seed, the rate and the pitch. The notes of the roll are not in it, so an edit of the roll keeps the
    /// sounds; an edit of the instrument, a step or a sample makes new ones.
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="route">The instrument and its steps.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="rate">The rate of the audition.</param>
    /// <returns>The key.</returns>
    public static string Key(AmpleDocument doc, Route route, string projectRoot, int pitch, int rate)
    {
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(route);
        IEnumerable<string> Own(BlockNode b)
        {
            int last = Math.Min(Math.Max(b.CloseLine, b.Line), doc.Lines.Count - 1);
            return b.Line >= 0 && b.Line <= last ? doc.Lines.Skip(b.Line).Take(last - b.Line + 1) : [];
        }

        // the words an older song is played with stand in no line of its text, and can come from another block
        static IEnumerable<string> Carried(BlockNode b) =>
            b.AsWritten is { } written ? b.Parameters.Where(v => !written.Parameters.Contains(v)).Select(v => v.Name + " " + v.Value) : [];

        string files;
        try
        {
            files = StreamingInstruments.SampleFilesIdentity(route.Instrument, projectRoot);
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or UnauthorizedAccessException)
        {
            files = "unkeyed:" + Guid.NewGuid().ToString("N");   // files that cannot be named are never taken from the memory
        }

        ProjectInfo? p = doc.Project;
        string head = string.Create(CultureInfo.InvariantCulture,
            $"{p?.Name}|{p?.Tempo}|{p?.MasterSeed}|{p?.MeterNumerator}/{p?.MeterDenominator}|{p?.Ample}|{rate}|{pitch}|{route.Instrument.Name}");
        return string.Join('\n', [head, files, .. route.Steps.SelectMany(b => Own(b).Concat(Carried(b))), "--", .. Own(route.Instrument), .. Carried(route.Instrument)]);
    }

    /// <summary>The twin of the roll's instrument with the key's note (through the note steps) at its start, or why there is none.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The song.</param>
    /// <param name="block">The block of the roll.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity (1-127).</param>
    /// <param name="rate">The rate of the audition.</param>
    /// <param name="beats">The length of the note in beats.</param>
    /// <returns>The voice.</returns>
    public static Voice For(SpecData spec, string projectRoot, AmpleDocument? doc, string? block, int pitch, int velocity, int rate, double beats = NoteBeats)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (doc is null || RouteOf(doc, block, spec) is not { } route) return new Voice(null, null, "no instrument reads these notes");
        BlockNode instrument = route.Instrument;
        if (StreamingInstruments.TakeReason(instrument, projectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks)) is { } reason) return new Voice(instrument, null, reason);
        try
        {
            byte[] notes = Notes(spec, projectRoot, doc, route.Steps, pitch, velocity, rate, beats);
            IStreamingInstrument? twin = FuseInstruments.Create(spec, projectRoot, doc, instrument, notes, rate, oneKey: true);
            return twin is null ? new Voice(instrument, null, "no live twin") : new Voice(instrument, twin, null);
        }
        catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or IOException or InvalidDataException or ArgumentException)
        {
            return new Voice(instrument, null, ex.Message);
        }
    }

    /// <summary>The first seconds of a twin as a WAV (16 bit, stereo when the twin is).</summary>
    /// <param name="twin">The twin.</param>
    /// <param name="rate">Its rate.</param>
    /// <param name="seconds">How many seconds at most (<see cref="MaxSeconds"/> for a key of the roll).</param>
    /// <returns>The WAV bytes.</returns>
    public static byte[] Wav(IStreamingInstrument twin, int rate, double seconds = MaxSeconds)
    {
        ArgumentNullException.ThrowIfNull(twin);
        int frames = (int)Math.Min(twin.LengthFrames, (long)(rate * Math.Clamp(seconds, 0.05, 30)));
        int channels = Math.Clamp(twin.Channels, 1, 2);
        int[] buffer = new int[frames * channels];
        const int Chunk = 1024;
        for (int at = 0; at < frames; at += Chunk)
        {
            int count = Math.Min(Chunk, frames - at);
            twin.Render(buffer.AsSpan(at * channels, count * channels), count, channels);
        }

        short[] left = new short[frames], right = new short[frames];
        for (int i = 0; i < frames; i++)
        {
            left[i] = (short)Math.Clamp(buffer[i * channels], short.MinValue, short.MaxValue);
            right[i] = (short)Math.Clamp(buffer[(i * channels) + channels - 1], short.MinValue, short.MaxValue);
        }

        return channels == 2 ? StereoWav.Encode(new StereoBuffer(left, right), rate) : Ample.Audio.Engine.Wav.Encode(left, rate);
    }
}
