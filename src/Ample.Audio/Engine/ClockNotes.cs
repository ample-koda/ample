using System.Buffers;
using System.Text.Json;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// Writes the notes of a song with later tempos or meters on the span an instrument plays as one bar (<see cref="RenderClock"/>). The bar and beat of a note become the
/// frame the clock of the song gives, and that frame is written as a beat of the span, rounded so that an instrument that rounds it down and one that rounds it to the
/// nearest both find the same frame. Everything else a note says stays.
/// </summary>
internal static class ClockNotes
{
    private const long Micro = 1_000_000;

    /// <summary>The notes on the span.</summary>
    /// <param name="notes">The notes as a clip gives them.</param>
    /// <param name="span">The bars and the clock.</param>
    /// <param name="frames">The frames of the span.</param>
    /// <param name="beats">The beats the span has.</param>
    /// <returns>The notes; the same bytes when they are not notes.</returns>
    public static byte[] Rewrite(byte[] notes, SongSpan span, long frames, int beats)
    {
        using JsonDocument doc = JsonDocument.Parse(notes);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) return notes;
        ArrayBufferWriter<byte> made = new(notes.Length + 256);
        using (Utf8JsonWriter writer = new(made))
        {
            writer.WriteStartObject();
            foreach (JsonProperty property in doc.RootElement.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "notes" when property.Value.ValueKind == JsonValueKind.Array:
                        writer.WriteStartArray("notes");
                        foreach (JsonElement note in property.Value.EnumerateArray()) Note(writer, note, span, frames, beats);
                        writer.WriteEndArray();
                        break;
                    case "bend" when property.Value.ValueKind == JsonValueKind.String:
                        writer.WriteString("bend", ClockText.Rewrite(property.Value.GetString() ?? string.Empty, span.Clock));
                        break;
                    case "controls" when property.Value.ValueKind == JsonValueKind.Array:
                        writer.WriteStartArray("controls");
                        foreach (JsonElement control in property.Value.EnumerateArray()) Control(writer, control, span.Clock);
                        writer.WriteEndArray();
                        break;
                    default:
                        property.WriteTo(writer);
                        break;
                }
            }

            writer.WriteEndObject();
        }

        return made.WrittenSpan.ToArray();
    }

    private static void Control(Utf8JsonWriter writer, JsonElement control, SongClock clock)
    {
        if (control.ValueKind != JsonValueKind.Object)
        {
            control.WriteTo(writer);
            return;
        }

        writer.WriteStartObject();
        foreach (JsonProperty property in control.EnumerateObject())
        {
            if (property.Name == "value" && property.Value.ValueKind == JsonValueKind.String) writer.WriteString("value", ClockText.Rewrite(property.Value.GetString() ?? string.Empty, clock));
            else property.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    private static void Note(Utf8JsonWriter writer, JsonElement note, SongSpan span, long frames, int beats)
    {
        int bar = note.TryGetProperty("bar", out JsonElement b) && b.TryGetInt32(out int number) ? number : 1;
        if (bar < 1 || bar > span.Bars || !span.Active.Contains(bar)) return;   // a bar the block does not play
        long at = Micros(note, "beat") ?? 0;
        long length = Micros(note, "beats") ?? Math.Max(0, (long)Math.Round(span.Clock.BeatsInBar(bar) * Micro) - at);
        long start = span.Clock.FrameOf(bar, Math.Max(0, at)), end = Math.Max(start + 1, span.Clock.FrameOf(bar, Math.Max(0, at) + Math.Max(0, length)));
        if (start >= frames) return;
        writer.WriteStartObject();
        writer.WriteNumber("bar", 1);
        writer.WriteNumber("beat", OnSpan(start, frames, beats) / (decimal)Micro);
        writer.WriteNumber("beats", OnSpan(end - start, frames, beats) / (decimal)Micro);
        foreach (JsonProperty property in note.EnumerateObject())
        {
            // the exact ticks of an imported file count bars of the file: the beats above say the same place on this clock
            if (property.Name is "bar" or "beat" or "beats" or "tick" or "ticks" or "ppq") continue;
            if (property.Name == "curves" && property.Value.ValueKind == JsonValueKind.Object) Curves(writer, property.Value, span.Clock, bar, Math.Max(0, at), start, frames, beats);
            else property.WriteTo(writer);
        }

        writer.WriteEndObject();
    }

    // the curves inside a note count beats from its start: the same frames as beats of the span
    private static void Curves(Utf8JsonWriter writer, JsonElement curves, SongClock clock, int bar, long at, long start, long frames, int beats)
    {
        long Place(long micro) => OnSpan(clock.FrameOf(bar, at + micro) - start, frames, beats);
        writer.WriteStartObject("curves");
        foreach (JsonProperty lane in curves.EnumerateObject())
        {
            if (lane.Value.ValueKind != JsonValueKind.String)
            {
                lane.WriteTo(writer);
                continue;
            }

            string text = lane.Value.GetString() ?? string.Empty, made = NoteCurves.Scale(text, Place);

            // sixteen long places can pass the longest text of a curve: three decimals of a beat are then exact enough
            writer.WriteString(lane.Name, made == text ? NoteCurves.Scale(text, m => (Place(m) + 500) / 1000 * 1000) : made);
        }

        writer.WriteEndObject();
    }

    private static long? Micros(JsonElement note, string name) =>
        note.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out decimal beats) && Math.Abs(beats) < 1_000_000m
            ? (long)Math.Round(beats * Micro)
            : null;

    /// <summary>
    /// A number of frames as millionths of a beat of the span: a quarter of a millionth above the exact place, rounded up. The place is then above the frame by more than the
    /// error of a double and by less than half a frame, so rounding down and rounding to the nearest give the frame.
    /// </summary>
    /// <param name="frame">The frames.</param>
    /// <param name="frames">The frames of the span.</param>
    /// <param name="beats">The beats of the span.</param>
    /// <returns>The millionths; 0 for 0.</returns>
    internal static long OnSpan(long frame, long frames, int beats)
    {
        if (frame <= 0) return 0;
        Int128 fourth = ((Int128)4 * frame * beats * Micro) + frames;
        Int128 whole = 4 * (Int128)frames;
        return (long)((fourth + whole - 1) / whole);
    }
}
