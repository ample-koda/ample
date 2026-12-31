using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The notes of the whole clip the roll shows as the instrument reads them, for the roll's own Play (the web roll's transport): the notes in bars and
/// beats, through every note step on the way as the build runs them, as <see cref="RollAudition.Notes"/> does for one key.
/// </summary>
public static class RollClipNotes
{
    /// <summary>The notes as the JSON the instruments read (<c>{"notes":[{"bar":1,"beat":0,"beats":1,"pitch":60,"velocity":100}]}</c>).</summary>
    /// <param name="notes">The notes, in beats from the start of the clip.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The JSON bytes.</returns>
    public static byte[] Json(IEnumerable<ToolNote> notes, double beatsPerBar) =>
        Json(notes, ClipBars.Of(beatsPerBar > 0 && double.IsFinite(beatsPerBar) ? beatsPerBar : 4));

    /// <summary>The same for a clip whose bars are not all as long (a song with a later meter).</summary>
    /// <param name="notes">The notes, in beats from the start of the clip.</param>
    /// <param name="bars">The bars of the clip.</param>
    /// <returns>The JSON bytes.</returns>
    public static byte[] Json(IEnumerable<ToolNote> notes, ClipBars bars)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(bars);
        StringBuilder text = new("{\"notes\":[");
        bool first = true;
        foreach (ToolNote n in notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
        {
            if (n.Length <= 0 || !double.IsFinite(n.Start) || n.Start < 0) continue;
            (int bar, long into) = bars.Place((long)Math.Round(n.Start * 1_000_000));
            double beat = into / 1_000_000.0;
            if (!first) text.Append(',');
            first = false;
            text.Append(CultureInfo.InvariantCulture,
                $"{{\"bar\":{bar},\"beat\":{beat:0.######},\"beats\":{n.Length:0.######},\"pitch\":{Math.Clamp(n.Pitch, 0, 127)},\"velocity\":{Math.Clamp(n.Velocity, 1, 127)}}}");
        }

        return Encoding.UTF8.GetBytes(text.Append("]}").ToString());
    }

    /// <summary>
    /// Puts notes written in the bars of the clip at other places: the roll's Play of a song with later tempos or meters runs its steps on the bars as written
    /// and only then places the notes where their seconds lie in the one tempo of its live voice.
    /// </summary>
    /// <param name="notes">The notes (JSON), as the steps left them.</param>
    /// <param name="bars">The bars they are written in.</param>
    /// <param name="place">Where a number of beats from the start of the clip lies in the new time.</param>
    /// <param name="beatsPerBar">The beats of a bar of the new time.</param>
    /// <returns>The notes in bars of one length.</returns>
    public static byte[] Placed(byte[] notes, ClipBars bars, Func<double, double> place, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(bars);
        ArgumentNullException.ThrowIfNull(place);
        JsonNode root = JsonNode.Parse(notes)!;
        foreach (JsonObject note in root["notes"]!.AsArray().OfType<JsonObject>())
        {
            int bar = note["bar"]?.GetValue<int>() ?? 1;
            double beat = Number(note["beat"], 0), from = (bars.Start(bar) / 1_000_000.0) + beat;
            double length = Number(note["beats"], bars.Beats(bar) - beat);
            double at = Math.Round(place(from), 6), end = place(from + length);
            int index = (int)Math.Floor(at / beatsPerBar);
            note["bar"] = index + 1;
            note["beat"] = Math.Round(at - (index * beatsPerBar), 6);
            note["beats"] = Math.Round(end - at, 6);
            note.Remove("tick");
            note.Remove("ticks");
        }

        return Encoding.UTF8.GetBytes(root.ToJsonString());
    }

    private static double Number(JsonNode? value, double fallback) => value is JsonValue v && v.TryGetValue(out decimal d) ? (double)d : fallback;

    /// <summary>
    /// The request a note step gets outside a build, with what the build gives it about the song: its version and its bars (a later tempo or meter too).
    /// </summary>
    /// <param name="doc">The song.</param>
    /// <param name="step">The step.</param>
    /// <param name="template">Its template.</param>
    /// <param name="rate">The rate.</param>
    /// <param name="bars">How many bars the clip lasts.</param>
    /// <param name="notes">The notes (JSON).</param>
    /// <param name="projectRoot">The project.</param>
    /// <returns>The request.</returns>
    internal static RenderRequest Request(AmpleDocument doc, BlockNode step, TemplateSpec template, int rate, int bars, byte[] notes, string projectRoot)
    {
        ulong seed = Ample.Engine.Engine.BuildEngine.IsSeedFree(step.Type) ? 0 : Ample.Engine.Engine.BuildEngine.SongSeed(doc, step);
        HashSet<int> active = [.. Enumerable.Range(1, bars)];
        Dictionary<string, byte[]> inputs = new() { ["notes"] = notes };
        SongClock clock = Ample.Engine.Engine.BuildEngine.SongClockOf(doc, step);
        SongSpan? span = clock.IsConstant ? null : new SongSpan(clock, bars, active, inputs);
        return new RenderRequest(step, template, rate, Ample.Engine.Engine.BuildEngine.Clock(doc).SamplesPerBar, 1, bars, active, inputs, seed, projectRoot)
        {
            Span = span,
            BeatsPerBar = span is null ? doc.Project?.BeatsPerBar ?? 4.0 : 0,   // song-clock-ok: only a song with one meter has no span
            AmpleVersion = AmpleVersions.Of(doc.Project),
        };
    }

    /// <summary>The notes through the note steps between the clip and its instrument (a transpose, a chord, an arpeggio), with the seed the build gives each step.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="doc">The song.</param>
    /// <param name="steps">The steps (<see cref="RollAudition.Route.Steps"/>).</param>
    /// <param name="notes">The notes (JSON).</param>
    /// <param name="rate">The rate.</param>
    /// <param name="bars">How many bars the clip lasts.</param>
    /// <returns>The notes the instrument reads.</returns>
    public static byte[] Through(SpecData spec, string projectRoot, AmpleDocument doc, IReadOnlyList<BlockNode> steps, byte[] notes, int rate, int bars)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(doc);
        ArgumentNullException.ThrowIfNull(steps);
        int count = Math.Clamp(bars, 1, 512);
        foreach (BlockNode step in steps)
        {
            if (MidiEffects.All.FirstOrDefault(r => r.BlockType == step.Type) is not { } renderer || !spec.Templates.TryGetValue(step.Type, out TemplateSpec? template)) continue;
            RenderRequest request = Request(doc, step, template, rate, count, notes, projectRoot);
            IReadOnlyList<RenderOutput> made = renderer.RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            notes = made.FirstOrDefault(o => o.Role == "notes")?.Data ?? notes;
        }

        return notes;
    }
}
