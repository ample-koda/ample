using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Plugins.Standard;

/// <summary>
/// The tempo, the meter and the place in the song of a plugin block: the host puts one <c>transport</c> event at frame 0 of every block it sends, in the events of
/// the <c>process</c> message, so a plugin that syncs to the host (an arpeggiator, a delay in beats, an LFO in bars) sees the same time in Build and live. A glue
/// that does not know the kind ignores it. In a song with later tempos or meters (<see cref="Song"/>) every event says the tempo, the meter and the beat at its own frame:
/// a plugin that follows its host turns with the song, one block of frames late at the most.
/// </summary>
/// <param name="Tempo">Quarter notes per minute.</param>
/// <param name="BeatsPerBar">Quarter notes in a bar (4 in 4/4, 3 in 6/8).</param>
/// <param name="SamplesPerBeat">Frames in a quarter note.</param>
/// <param name="FirstFrame">The frame of the song where frame 0 of the block lies.</param>
internal sealed record PluginTimeline(double Tempo, double BeatsPerBar, double SamplesPerBeat, long FirstFrame)
{
    /// <summary>Gets the clock of a song with later tempos or meters, from the bar where the block starts, or null: the other values are then those of its start.</summary>
    public Ample.Language.SongClock? Song { get; init; }

    /// <summary>The timeline of a render request, as the tempo of the set-up message is worked out.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The timeline.</returns>
    public static PluginTimeline Of(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Span is { } span)
        {
            double quarter = span.Clock.FramesPerQuarterAt(0);
            return new PluginTimeline(span.Clock.TempoAt(0), span.Clock.BeatsInBar(1), quarter, 0) { Song = span.Clock };
        }

        double perBeat = (double)request.SamplesPerBar / request.BeatsPerBar;
        return new PluginTimeline(
            60.0 * request.SampleRate / perBeat, request.BeatsPerBar, perBeat, (long)Math.Max(0, request.FirstBar - 1) * request.SamplesPerBar);
    }

    /// <summary>The time signature a bar of this many quarter notes is written as.</summary>
    /// <param name="beatsPerBar">The quarter notes in a bar.</param>
    /// <returns>The numerator and the denominator.</returns>
    public static (int Num, int Den) Signature(double beatsPerBar)
    {
        if (beatsPerBar <= 0 || double.IsNaN(beatsPerBar) || double.IsInfinity(beatsPerBar)) return (4, 4);
        if (beatsPerBar == Math.Floor(beatsPerBar)) return ((int)Math.Min(beatsPerBar, 64), 4);
        double eighths = beatsPerBar * 2;
        if (eighths == Math.Floor(eighths)) return ((int)Math.Min(eighths, 64), 8);
        return ((int)Math.Clamp(Math.Round(beatsPerBar * 4), 1, 64), 16);
    }

    /// <summary>The <c>transport</c> event for a block that starts at a frame of the block's own time.</summary>
    /// <param name="frame">The frame of the block's time where the block starts (0 at the first frame of the render).</param>
    /// <returns>The event.</returns>
    public JsonObject At(long frame)
    {
        long song = FirstFrame + frame;
        (double tempo, double beats, (int num, int den)) = Song is { } clock
            ? (clock.TempoAt(song), clock.QuartersAt(song), clock.MeterAt(clock.BarAt(song)))
            : (Tempo, song / SamplesPerBeat, Signature(BeatsPerBar));
        return new JsonObject
        {
            ["at"] = 0,
            ["type"] = "transport",
            ["tempo"] = tempo,
            ["num"] = num,
            ["den"] = den,
            ["frame"] = song,
            ["beats"] = beats,
            ["playing"] = 1,
        };
    }
}

/// <summary>
/// The controllers of a clip that a plugin instrument is given as <c>cc</c> events (note = the controller, value = 0 to 127): the same list in Build and live. Volume,
/// pan and expression (7, 10, 11) are left out: the build applies them to the sound of every block after it (ClipControls.Apply), so the plugin must not do it twice.
/// The pitch bend of a clip is also applied to the sound by the build (PitchBend.Apply), so no <c>bend</c> event is sent from a clip either (a glue still plays one).
/// </summary>
internal static class PluginExpression
{
    private static readonly HashSet<int> AppliedToTheSound = [7, 10, 11];


    /// <summary>The controller changes of the notes input of a request inside a block of <paramref name="length"/> frames, by frame then controller.</summary>
    /// <param name="request">The request.</param>
    /// <param name="length">The frames of the block.</param>
    /// <returns>The frame, the controller and the value.</returns>
    public static List<(int At, int Number, int Value)> Of(RenderRequest request, int length)
    {
        ArgumentNullException.ThrowIfNull(request);
        List<(int At, int Number, int Value)> found = request.Inputs.TryGetValue("notes", out byte[]? notes)
            ? Of(notes, request.FirstBar, request.SamplesPerBar, request.SampleRate, length) : [];
        // the pressure written on a single note is a poly pressure of that pitch one frame after the note starts (the note on comes first at its own frame)
        foreach ((int at, int note, int percent) in NoteEvents.Pressures(request, length))
        {
            if (at + 1 < length) found.Add((at + 1, PolyBase + note, (int)Math.Round(percent * 127 / 100.0)));
        }

        return [.. found.OrderBy(e => e.At).ThenBy(e => e.Number)];
    }

    /// <summary>
    /// The rule of which expression a clip sends to a plugin, in one place for Build and the live twin. A volume, pan or expression controller (7, 10, 11) and the
    /// pitch bend are applied to the sound after the plugin by the build (<c>ClipControls.Apply</c>, <c>PitchBend.Apply</c>), so sending them too would apply
    /// them twice: they are not sent. Every other controller and the pressure of a single note are not applied by anyone, so the plugin gets them.
    /// </summary>
    /// <param name="kind">The kind: <c>cc</c>, <c>bend</c>, <c>pressure</c> or <c>poly</c>.</param>
    /// <param name="number">The controller number for a <c>cc</c>.</param>
    /// <returns>True when the plugin is sent it.</returns>
    public static bool SendsToPlugin(string kind, int number) => kind switch
    {
        "cc" => !AppliedToTheSound.Contains(number),
        "poly" => true,
        _ => false,   // bend: bent in the sound; channel pressure: no clip source
    };

    /// <summary>The first number of the poly pressure entries of <see cref="Of(RenderRequest, int)"/>: <c>PolyBase + pitch</c>.</summary>
    internal const int PolyBase = 256;

    /// <summary>The controller changes of a notes input.</summary>
    /// <param name="notes">The JSON of the notes input.</param>
    /// <param name="firstBar">The first bar of the block.</param>
    /// <param name="samplesPerBar">The frames of a bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="length">The frames of the block.</param>
    /// <returns>The frame, the controller and the value.</returns>
    public static List<(int At, int Number, int Value)> Of(byte[] notes, int firstBar, int samplesPerBar, int sampleRate, int length)
        => Of(notes, firstBar, samplesPerBar, sampleRate, length, MaxControllerEvents);

    /// <summary>The most controller changes one block of a plugin takes from its clip: a clip that writes more is refused, not cut (cut changes would sound differently live and built).</summary>
    internal const int MaxControllerEvents = 4_000_000;

    /// <summary>The controller changes of a notes input, refusing a clip that has more than <paramref name="maxEvents"/>.</summary>
    /// <param name="notes">The JSON of the notes input.</param>
    /// <param name="firstBar">The first bar of the block.</param>
    /// <param name="samplesPerBar">The frames of a bar.</param>
    /// <param name="sampleRate">The sample rate.</param>
    /// <param name="length">The frames of the block.</param>
    /// <param name="maxEvents">The most changes.</param>
    /// <returns>The frame, the controller and the value.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">AMP5351: the clip writes more changes than <paramref name="maxEvents"/>.</exception>
    internal static List<(int At, int Number, int Value)> Of(byte[] notes, int firstBar, int samplesPerBar, int sampleRate, int length, int maxEvents)
    {
        CcLanes? lanes = CcLanes.Read(notes, firstBar, samplesPerBar, sampleRate, length);
        if (lanes is null) return [];
        List<(int At, int Number, int Value)> found = [];
        foreach ((int frame, int number, int value) in lanes.Events())
        {
            if (!SendsToPlugin("cc", number) || frame >= length) continue;
            if (found.Count >= maxEvents)
            {
                throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"The clip writes more than {maxEvents} controller changes for one plugin block.");
            }

            found.Add((frame, number, value));
        }

        found.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Number.CompareTo(b.Number));
        return found;
    }

    /// <summary>The event of one controller change.</summary>
    /// <param name="at">The frame inside the block.</param>
    /// <param name="number">The controller.</param>
    /// <param name="value">The value, 0 to 127.</param>
    /// <returns>The event.</returns>
    public static JsonObject Event(int at, int number, int value) => number >= PolyBase
        ? new JsonObject { ["at"] = at, ["type"] = "poly", ["note"] = number - PolyBase, ["value"] = value / 127.0 }
        : new JsonObject { ["at"] = at, ["type"] = "cc", ["note"] = number, ["value"] = value };
}
