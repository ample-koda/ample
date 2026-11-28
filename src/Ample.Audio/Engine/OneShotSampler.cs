using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The sampler block: one WAV file of the project played on the notes it receives, moved up or down in pitch from a root note (the note at which the file sounds as recorded).
/// A <c>oneshot</c> sample plays to its end whatever the note length; a <c>hold</c> sample is cut with a short fade when the note ends.
/// </summary>
internal sealed class OneShotSamplerRenderer : IBlockRenderer
{
    public string BlockType => "sampler";

    public string Id => "builtin.sampler";

    public string Version => "2";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        // a stereo file is played once per channel and the two renders are joined (A02)
        if (r.Probe is null && r.SampleChannel == 0) return SampledInstruments.Stereo(r, pass => RenderAsync(pass, cancellationToken));
        short[] buffer = new short[r.BarCount * r.SamplesPerBar];
        ToneHit.AddInto(buffer, HitsOf(r));
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buffer, r.SampleRate, cancellationToken))]);
    }

    /// <summary>
    /// The notes of the sampler in the order the take adds them (W21): the file of the channel the request plays, moved to each note's pitch. A stereo file
    /// tells the request's probe, as the render does.
    /// </summary>
    /// <param name="r">The request (one channel of the file: 0 the mono mix, 1 left, 2 right).</param>
    /// <returns>The hits; none when the block is off.</returns>
    internal static List<ToneHit> HitsOf(RenderRequest r) => HitsOf(r, out _);

    /// <summary>The notes of the sampler, and what a live note needs of it.</summary>
    /// <param name="r">The request.</param>
    /// <param name="live">What a live note needs: the file, its root, the hold mode, the fade and the gain; null when the block is off.</param>
    /// <returns>The hits.</returns>
    internal static List<ToneHit> HitsOf(RenderRequest r, out LiveSample? live)
    {
        live = null;
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int Number(string name, int fallback) => AudioEffects.Read(Text(name), fallback);
        List<ToneHit> hits = [];
        if (Text("enabled") == "off") return hits;
        long total = (long)r.BarCount * r.SamplesPerBar;
        string value = Text("file");
        string path = ImportAudioRenderer.FileOf(r.ProjectRoot, r.Block) ?? throw new AmpleException("AMP5350", string.IsNullOrEmpty(value) ? "The sampler block has no file: choose a WAV file of the project." : $"The audio file '{value}' is not in the project.");
        short[] sample;
        try
        {
            byte[] wav = AudioFile.ReadWav(path);
            if (ChannelAudio.IsStereo(wav) && r.Probe is { } probe) probe.Seen = true;
            sample = SampleSet.ReadWav(wav, r.SampleRate, r.SampleChannel);
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The audio file '{value}' cannot be used: {ex.Message}");
        }

        int root = Math.Clamp(Number("root", 60), 0, 127);
        bool hold = Text("mode") == "hold";
        int fade = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(Text("release"), 3000), 100, 200000), r.SampleRate));
        int gain = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(Text("gain"), 0), -3600, FixedAudio.WideMaxDb * 100));
        Dictionary<int, short[]> shifted = [];
        JsonObject notes = r.Inputs.TryGetValue("notes", out byte[]? bytes) && JsonNode.Parse(bytes) is JsonObject parsed ? parsed : [];
        foreach (JsonObject note in (notes["notes"] as JsonArray ?? []).OfType<JsonObject>())
        {
            int bar = note["bar"]?.GetValue<int>() ?? 1;
            if (bar < r.FirstBar || bar >= r.FirstBar + r.BarCount)
            {
                continue;
            }

            int semitones = Math.Clamp((note["pitch"]?.GetValue<int>() ?? root) - root, -36, 36);
            int velocity = Math.Clamp(note["velocity"]?.GetValue<int>() ?? 96, 1, 127);
            decimal beat = note["beat"] is JsonValue b && b.TryGetValue(out decimal bd) ? bd : 0m;
            decimal beats = note["beats"] is JsonValue l && l.TryGetValue(out decimal ld) ? ld : 1m;
            long start = ((long)(bar - r.FirstBar) * r.SamplesPerBar) + (long)(beat * r.SamplesPerBar / r.BeatsPerBarDecimal);
            if (!shifted.TryGetValue(semitones, out short[]? pitched))
            {
                shifted[semitones] = pitched = semitones == 0 ? sample : SampleSet.Shift(sample, semitones);
            }

            int length = hold ? Math.Min(pitched.Length, Math.Max(1, (int)(beats * r.SamplesPerBar / r.BeatsPerBarDecimal))) : pitched.Length;
            long noteGain = (long)velocity * gain / 127;
            if (start < total) hits.Add(new SamplerHit(start, pitched, length, noteGain, hold, fade, root + semitones));
        }

        live = new LiveSample(sample, root, hold, fade, gain);
        return hits;
    }

    /// <summary>A live note of the sampler (W21), made off the audio thread: the file moved to the pitch, held until it is let go (a one-shot plays to its end).</summary>
    /// <param name="live">The sampler's file and settings.</param>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127.</param>
    /// <returns>The hit.</returns>
    internal static SamplerHit LiveHit(LiveSample live, int pitch, int velocity)
    {
        int semitones = Math.Clamp(pitch - live.Root, -36, 36);
        short[] pitched = semitones == 0 ? live.Sample : SampleSet.Shift(live.Sample, semitones);
        return new SamplerHit(0, pitched, pitched.Length, (long)Math.Clamp(velocity, 1, 127) * live.Gain / 127, false, live.Fade, pitch);
    }

    /// <summary>The file of a sampler and what a live note needs of its settings.</summary>
    internal sealed record LiveSample(short[] Sample, int Root, bool Hold, int Fade, int Gain);
}
