using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The times of the notes or hits that cut a choke group, read from an input (the notes of a clip, or the output <c>choke~&lt;group&gt;</c> of a drum block),
/// and written by a drum block for the voices that cut a group. A hit is written with its bar and its frame in the bar, so it is read back on the same sample.
/// </summary>
internal static class ChokeTimes
{
    /// <summary>The most cutting notes one input may hold.</summary>
    internal const int MaxNotes = 100000;

    /// <summary>Reads the start frames of the notes of an input, counted from the first frame of the render; tied pieces are no new note.</summary>
    /// <param name="r">The request.</param>
    /// <param name="bytes">The notes (JSON: notes with bar, beat and, from a drum block, frame).</param>
    /// <param name="before">Whether notes of the bars before the render count too (a hit before a range can still sound in it).</param>
    internal static List<long> Read(RenderRequest r, byte[] bytes, bool before)
    {
        List<long> found = [];
        if (JsonNode.Parse(bytes) is not JsonObject parsed) return found;
        foreach (JsonObject note in (parsed["notes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            int bar = note["bar"]?.GetValue<int>() ?? 1;
            bool tied = note["tie"] is JsonValue tie && tie.TryGetValue(out bool isTie) && isTie;
            if (tied || (!before && bar < r.FirstBar) || bar >= r.FirstBar + r.BarCount) continue;
            if (found.Count >= MaxNotes) throw new AmpleException("AMP5351", $"{r.Block.Name}: more than {MaxNotes} choke notes");
            long inBar = note["frame"] is JsonValue f && f.TryGetValue(out long frame) ? frame
                : (long)((note["beat"] is JsonValue b && b.TryGetValue(out decimal bd) ? bd : 0m) * r.SamplesPerBar / r.BeatsPerBarDecimal);
            found.Add(((long)(bar - r.FirstBar) * r.SamplesPerBar) + inBar);
        }

        return found;
    }

    /// <summary>Writes the hits of the voices that cut each group as the output <c>choke~&lt;group&gt;</c>, at their bar and frame in the bar.</summary>
    /// <param name="r">The request.</param>
    /// <param name="hits">The hits of the block: start (from the first frame of the render) and voice.</param>
    internal static List<RenderOutput> Outputs(RenderRequest r, IEnumerable<(int At, string Voice)> hits)
    {
        IReadOnlyDictionary<string, ChokeGroup.VoiceChoke> voices = ChokeGroup.Voices(r.Block);
        List<RenderOutput> outputs = [];
        foreach (string group in ChokeGroup.GroupsCut(r.Block))
        {
            StringBuilder json = new("{\"notes\":[");
            bool first = true;
            foreach (long at in hits.Where(h => voices.TryGetValue(h.Voice, out ChokeGroup.VoiceChoke? v) && v.Cuts == group).Select(h => (long)h.At).Distinct().Order())
            {
                long absolute = ((long)(r.FirstBar - 1) * r.SamplesPerBar) + at;
                long bar = (long)Math.Floor((double)absolute / r.SamplesPerBar);
                long frame = absolute - (bar * r.SamplesPerBar);
                decimal beat = Math.Round(frame * r.BeatsPerBarDecimal / r.SamplesPerBar, 6);
                json.Append(first ? string.Empty : ",").Append(CultureInfo.InvariantCulture, $"{{\"bar\":{bar + 1},\"beat\":{beat},\"frame\":{frame}}}");
                first = false;
            }

            outputs.Add(new RenderOutput(ChokeGroup.OutputName(group), Encoding.UTF8.GetBytes(json.Append("]}").ToString())));
        }

        return outputs;
    }
}
