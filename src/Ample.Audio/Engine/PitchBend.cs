using System.Text.Json.Nodes;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The pitch bend of notes: the curve of a midi-clip (<c>bend auto(1:0, 2:100)</c>, percent of <c>bend_range</c> semitones, 2 when not given;
/// a value counts to a hundredth of a percent) and the bend of single notes
/// (<c>;bend=200</c> on a note: a glide from its own pitch at the start to 2 semitones higher at its end) bend the sound of the block that plays the notes. The audio of that block
/// is moved by the curve with the spectral phase vocoder of the autotune (the colour moves along, like a pitch wheel on a sampler). Every sound at that moment bends: on a single
/// line the bend of a note is exactly that note; under a chord the whole chord bends.
/// The bend of a note lies on its note in every meter from ample 4 on (<see cref="MeterKey"/>); up to 0.3.1 it counted four quarters in every bar of a song with one tempo.
/// A piece of a tied note carries the part of the bend it plays (<see cref="FromKey"/>, <see cref="ToKey"/>; <see cref="TiedBends"/>), so the note has one glide.
/// </summary>
public static class PitchBend
{
    /// <summary>The field of a note with the part of its bend that is done when it starts (0 when not there).</summary>
    public const string FromKey = "bend_from";

    /// <summary>The field of a note with the part of its bend that is done when it ends (1 when not there).</summary>
    public const string ToKey = "bend_to";

    /// <summary>
    /// The field of a bent note that says that its bend counts in the bar its note counts in. A midi-clip writes it in a song that is not in 4/4, unless it says
    /// <c>bends ample-legacy-v0.3.1</c> (<see cref="TiedBends"/>). In 4/4 there is nothing to say, and on the clock of a song with later tempos or meters the bend is on its note anyway.
    /// </summary>
    public const string MeterKey = "bend_meter";

    /// <summary>The bend of one note in samples: a straight glide over the part <paramref name="From"/> to <paramref name="To"/> of <paramref name="Cents"/>.</summary>
    /// <param name="Start">The first sample.</param>
    /// <param name="Length">The number of samples.</param>
    /// <param name="Cents">The whole bend in cents.</param>
    /// <param name="From">The part that is done at the start.</param>
    /// <param name="To">The part that is done at the end.</param>
    internal readonly record struct NoteBend(long Start, long Length, int Cents, double From = 0, double To = 1)
    {
        /// <summary>Adds the bend in semitones to a curve.</summary>
        /// <param name="curve">The curve, one value a sample.</param>
        public void AddTo(double[] curve)
        {
            long length = Math.Max(1, Length);
            bool whole = From == 0 && To == 1;   // a note by itself: the same steps as always, so the same bits
            double semitones = Math.Clamp(Cents, -2400, 2400) / 100.0;
            for (long i = Math.Max(0, Start); i < Math.Min(curve.Length, Start + Length); i++)
            {
                curve[i] += whole ? semitones * (i - Start) / length : semitones * (From + ((To - From) * (i - Start) / length));
            }
        }
    }

    /// <summary>The bend in semitones per sample of the notes that reach a block, or null when nothing bends.</summary>
    /// <param name="notes">The notes JSON of the midi input.</param>
    /// <param name="firstBar">The first bar of the block.</param>
    /// <param name="samplesPerBar">Samples in one bar at <paramref name="rate"/>.</param>
    /// <param name="beatsPerBar">Quarter notes in one bar (4 in 4/4), for a note that does not say <see cref="MeterKey"/>.</param>
    /// <param name="rate">Samples per second of the audio.</param>
    /// <param name="length">Samples of the audio.</param>
    /// <param name="noteBeats">Quarter notes in the bar in which the block places its notes, for a note that says <see cref="MeterKey"/>; null for <paramref name="beatsPerBar"/>.</param>
    public static double[]? Curve(byte[] notes, int firstBar, int samplesPerBar, int rate, int length, decimal beatsPerBar = 4m, decimal? noteBeats = null)
    {
        if (length <= 0 || JsonNode.Parse(notes) is not JsonObject root)
        {
            return null;
        }

        double[] curve = new double[length];
        bool any = false;
        if (root["bend"] is JsonValue bendValue && bendValue.TryGetValue(out string? text) && Automation.Is(text))
        {
            int range = root["bend_range"] is JsonValue r && r.TryGetValue(out int given) ? Math.Clamp(given, 1, 48) : 2;
            int scale = Scale(text);
            int[] cents = Automation.CurveAt(
                Automation.ParseSamples(text, samplesPerBar, rate, scale), firstBar, samplesPerBar, length, value => Math.Clamp(value, -100 * scale, 100 * scale) * range);
            for (int i = 0; i < length; i++)
            {
                curve[i] = cents[i] / (100.0 * scale);
                any |= cents[i] != 0;
            }
        }

        foreach (JsonObject note in (root["notes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            if (note["bend"] is not JsonValue b || !b.TryGetValue(out int bend) || bend == 0)
            {
                continue;
            }

            int bar = note["bar"]?.GetValue<int>() ?? 1;
            decimal beat = note["beat"] is JsonValue bv && bv.TryGetValue(out decimal bd) ? bd : 0m;
            decimal beats = note["beats"] is JsonValue lv && lv.TryGetValue(out decimal ld) ? ld : 1m;
            decimal quarters = noteBeats is { } own && note[MeterKey] is JsonValue ? own : beatsPerBar;
            long from = ((long)(bar - firstBar) * samplesPerBar) + (long)(beat * samplesPerBar / quarters);
            long to = from + Math.Max(1, (long)(beats * samplesPerBar / quarters));
            new NoteBend(from, to - from, bend, Part(note, FromKey, 0), Part(note, ToKey, 1)).AddTo(curve);
            any = true;
        }

        return any ? curve : null;
    }

    /// <summary>Whether notes carry a bend, of a note or of the whole clip.</summary>
    /// <param name="notes">The notes JSON.</param>
    internal static bool Has(byte[] notes) => notes.AsSpan().IndexOf("\"bend\""u8) >= 0;

    /// <summary>The curve that bends the take of a block: one rule for the build and for a live instrument.</summary>
    /// <param name="notes">The notes JSON.</param>
    /// <param name="r">The request of the block.</param>
    /// <param name="rate">Samples per second of the audio.</param>
    /// <param name="length">Samples of the audio.</param>
    internal static double[]? CurveOf(byte[] notes, RenderRequest r, int rate, int length)
    {
        int samplesPerBar = (int)((long)r.SamplesPerBar * rate / Math.Max(1, r.SampleRate));
        return Curve(notes, r.FirstBar, samplesPerBar, rate, length, r.Span is null ? 4m : r.BeatsPerBarDecimal, NoteBeats(r));
    }

    // the quarters of the bar in which the block places its notes: a gm or midi-render can still count the four of ample 1 and 2 (MidiMeter)
    private static decimal NoteBeats(RenderRequest r)
    {
        if (r.Span is not null || !MidiMeter.Types.Contains(r.Block.Type)) return r.BeatsPerBarDecimal;
        (long quarters, long over) = MidiMeter.BarOf(r.Block, r.AmpleVersion, r.BeatsPerBar);
        return (decimal)quarters / over;
    }

    /// <summary>A sample of the bent sound as the take holds it.</summary>
    /// <param name="value">The value on the 16-bit scale.</param>
    internal static short Rounded(double value) => (short)Math.Clamp(Math.Round(value), short.MinValue, short.MaxValue);

    /// <summary>The same notes without their bends: what the instrument itself plays, before its sound is bent.</summary>
    /// <param name="notes">The notes JSON.</param>
    internal static byte[] Without(byte[] notes)
    {
        if (JsonNode.Parse(notes) is not JsonObject root) return notes;
        root.Remove("bend");
        root.Remove("bend_range");
        foreach (JsonObject note in (root["notes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            note.Remove("bend");
            note.Remove(FromKey);
            note.Remove(ToKey);
            note.Remove(MeterKey);
        }

        return System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(root);
    }

    private static double Part(JsonObject note, string key, double without) =>
        note[key] is JsonValue value && value.TryGetValue(out double part) ? Math.Clamp(part, 0, 1) : without;

    /// <summary>Reads the bend curve that comes with the notes of a block, so a mistake in it is said before the block is rendered and not after it.</summary>
    /// <param name="r">The request.</param>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5371 when the curve is malformed.</exception>
    public static void Check(RenderRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (InputOf(r) is not { } notes || JsonNode.Parse(notes) is not JsonObject root) return;
        if (root["bend"] is JsonValue bend && bend.TryGetValue(out string? text) && Automation.Is(text)) Automation.ParseSamples(text, r.SamplesPerBar, r.SampleRate, Scale(text));
    }

    // a curve of whole numbers is joined in whole cents, as it always was; one with decimals in hundredths of a cent (a step is 0.12 cent at a range of 12)
    private static int Scale(string text) => Automation.HasDecimalValues(text) ? 100 : 1;

    // the notes a block is bent by, or null when nothing in them bends (the usual case: the audio is not even read)
    private static byte[]? InputOf(RenderRequest r)
    {
        string? input = r.Template.Inputs.FirstOrDefault(p => p.Type == "midi" && r.Inputs.ContainsKey(p.Name))?.Name;
        if (input is null || r.Block.Type is "delay-llama" or "tracker") return null;
        byte[] notes = r.Inputs[input];
        return Has(notes) ? notes : null;
    }

    /// <summary>Bends the audio outputs of a block whose midi input carries a bend (the other outputs stay as they are).</summary>
    public static IReadOnlyList<RenderOutput> Apply(IReadOnlyList<RenderOutput> outputs, RenderRequest r, CancellationToken cancellationToken)
    {
        if (InputOf(r) is not { } notes) return outputs;
        HashSet<string> audioRoles = [.. r.Template.Outputs.Where(p => p.Type == "audio").Select(p => p.Name)];
        List<RenderOutput> result = [];
        bool changed = false;
        foreach (RenderOutput output in outputs)
        {
            if (!audioRoles.Contains(output.Role))
            {
                result.Add(output);
                continue;
            }

            bool stereo = ChannelAudio.IsStereo(output.Data);
            (StereoBuffer channels, int rate) = ChannelAudio.Decode(output.Data);
            double[]? curve = CurveOf(notes, r, rate, channels.Left.Length);
            if (curve is null)
            {
                return outputs;   // nothing bends: the very same bytes
            }

            short[][] source = stereo ? [channels.Left, channels.Right] : [channels.Left];
            double[][] bent = Autotune.Spectral(source, rate, position => curve[(int)Math.Clamp(position, 0, curve.Length - 1)], false, SampleMath.Of(r), cancellationToken);
            short[][] clipped = [.. bent.Select(channel => channel.Select(Rounded).ToArray())];
            result.Add(output with { Data = stereo ? StereoWav.Encode(new StereoBuffer(clipped[0], clipped[1]), rate) : Wav.Encode(clipped[0], rate, cancellationToken) });
            changed = true;
        }

        return changed ? result : outputs;
    }

    /// <summary>The same bend on a wide channel sum (ample 3): the samples are not rounded or clamped back to 16 bits.</summary>
    internal static double[] NotesWide(double[] buffer, int rate, IReadOnlyList<NoteBend> bends, SampleMath math, CancellationToken cancellationToken)
    {
        double[] plain = [.. buffer];
        if (bends.Count == 0) return plain;
        double[] curve = new double[buffer.Length];
        foreach (NoteBend bend in bends) bend.AddTo(curve);

        return Autotune.SpectralD([plain], rate, position => curve[(int)Math.Clamp(position, 0, curve.Length - 1)], false, math, cancellationToken)[0];
    }

    /// <summary>Bends one channel buffer of the sequencer by the bends of its notes.</summary>
    internal static short[] Notes(short[] buffer, int rate, IReadOnlyList<NoteBend> bends, SampleMath math, CancellationToken cancellationToken)
    {
        if (bends.Count == 0)
        {
            return buffer;
        }

        double[] curve = new double[buffer.Length];
        foreach (NoteBend bend in bends) bend.AddTo(curve);

        double[] bent = Autotune.Spectral([buffer], rate, position => curve[(int)Math.Clamp(position, 0, curve.Length - 1)], false, math, cancellationToken)[0];
        return [.. bent.Select(Rounded)];
    }
}
