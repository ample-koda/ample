using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Engine.Engine;

/// <summary>
/// The sound of a <c>synth</c> block of the song played at one note, for a lane of a drums block (<c>voice cowbell { source synth:bell  note C5  length 300 ms }</c>).
/// The block is rendered on its own with one note, with the seed it has in a build, and mixed down to mono.
/// </summary>
internal static class DrumSynthSounds
{
    /// <summary>The longest sound, in frames at the song rate.</summary>
    private const int MaxFrames = 10 * 192_000;

    /// <summary>Makes the function a drums block asks for a sound with.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="spec">The specification.</param>
    /// <param name="renderers">The renderers by block type.</param>
    /// <param name="rate">The sample rate.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The AMPLE folder, or null.</param>
    /// <param name="samplesPerBar">The samples per bar of the song: the synth runs at the tempo of the song.</param>
    /// <param name="beatsPerBar">The quarter notes of that bar.</param>
    /// <param name="cancellationToken">The token of the build.</param>
    /// <returns>The function (block name, MIDI note, frames) to the samples, or null when the block is not a synth of the song.</returns>
    public static Func<string, int, int, short[]?> For(
        AmpleDocument doc, SpecData spec, IReadOnlyDictionary<string, IBlockRenderer> renderers, int rate, string projectRoot, string? ampleRoot,
        int samplesPerBar, double beatsPerBar, CancellationToken cancellationToken)
    {
        Dictionary<(string, int, int), short[]?> made = [];
        return (name, pitch, frames) =>
        {
            (string, int, int) key = (name, pitch, frames);
            if (made.TryGetValue(key, out short[]? known)) return known;
            BlockNode? block = doc.Blocks.FirstOrDefault(b => !b.Skipped && b.Type == "synth" && b.Name == name);
            if (block is null || frames < 1 || frames > MaxFrames || !renderers.TryGetValue("synth", out IBlockRenderer? renderer)) return made[key] = null;
            cancellationToken.ThrowIfCancellationRequested();
            int tail = rate / 2;   // room for the release of the note
            int length = frames + tail;
            int spb = Math.Max(1, samplesPerBar);
            int bars = (int)Math.Min(int.MaxValue, ((long)length + spb - 1) / spb);
            double beats = beatsPerBar * frames / spb;
            string notes = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{{\"ppq\":960,\"notes\":[{{\"bar\":1,\"beat\":0,\"beats\":{beats:R},\"pitch\":{pitch},\"velocity\":100}}]}}");
            TemplateSpec template = spec.Templates["synth"];
            RenderRequest request = new(UnitValues.Normalize(block, template.Sections), template, rate, spb, 1, bars, Enumerable.Range(1, bars).ToHashSet(),
                new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, BuildEngine.SongSeed(doc, block), projectRoot)
            {
                BeatsPerBar = beatsPerBar,
                AmpleRoot = ampleRoot,
            };
            IReadOnlyList<RenderOutput> outputs = renderer.RenderAsync(request, cancellationToken).AsTask().GetAwaiter().GetResult();
            byte[] wav = outputs.First(o => o.Role == "audio").Data;
            if (wav.Length >= 24 && BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2)
            {
                StereoBuffer both = StereoWav.Decode(wav).Buffer;
                short[] mono = new short[both.Left.Length];
                for (int i = 0; i < mono.Length; i++) mono[i] = (short)((both.Left[i] + both.Right[i]) >> 1);
                return made[key] = mono.Length > length ? mono[..length] : mono;
            }

            short[] samples = Wav.Decode(wav).Samples;
            return made[key] = samples.Length > length ? samples[..length] : samples;
        };
    }
}
