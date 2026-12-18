using System.Globalization;
using System.Text;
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
    public static byte[] Json(IEnumerable<ToolNote> notes, double beatsPerBar)
    {
        ArgumentNullException.ThrowIfNull(notes);
        double bar = beatsPerBar > 0 && double.IsFinite(beatsPerBar) ? beatsPerBar : 4;
        StringBuilder text = new("{\"notes\":[");
        bool first = true;
        foreach (ToolNote n in notes.OrderBy(n => n.Start).ThenBy(n => n.Pitch))
        {
            if (n.Length <= 0 || !double.IsFinite(n.Start) || n.Start < 0) continue;
            int index = (int)Math.Floor(n.Start / bar);
            double beat = n.Start - (index * bar);
            if (!first) text.Append(',');
            first = false;
            text.Append(CultureInfo.InvariantCulture,
                $"{{\"bar\":{index + 1},\"beat\":{beat:0.######},\"beats\":{n.Length:0.######},\"pitch\":{Math.Clamp(n.Pitch, 0, 127)},\"velocity\":{Math.Clamp(n.Velocity, 1, 127)}}}");
        }

        return Encoding.UTF8.GetBytes(text.Append("]}").ToString());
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
        int samplesPerBar = Ample.Engine.Engine.BuildEngine.Clock(doc).SamplesPerBar;
        HashSet<int> active = [.. Enumerable.Range(1, count)];
        foreach (BlockNode step in steps)
        {
            if (MidiEffects.All.FirstOrDefault(r => r.BlockType == step.Type) is not { } renderer || !spec.Templates.TryGetValue(step.Type, out TemplateSpec? template)) continue;
            ulong seed = Ample.Engine.Engine.BuildEngine.IsSeedFree(step.Type) ? 0 : Ample.Engine.Engine.BuildEngine.SongSeed(doc, step);
            RenderRequest request = new(step, template, rate, samplesPerBar, 1, count, active, new Dictionary<string, byte[]> { ["notes"] = notes }, seed, projectRoot);
            IReadOnlyList<RenderOutput> made = renderer.RenderAsync(request, CancellationToken.None).AsTask().GetAwaiter().GetResult();
            notes = made.FirstOrDefault(o => o.Role == "notes")?.Data ?? notes;
        }

        return notes;
    }
}
