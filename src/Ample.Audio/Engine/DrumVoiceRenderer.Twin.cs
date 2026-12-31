using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

public sealed partial class DrumVoiceRenderer
{
    /// <summary>What the streaming twin of a drum-voice block plays: the hits of Build's take, the maker of a live note and, in a float song, the notes' double sum.</summary>
    /// <param name="Channels">The hits of each channel (one, or two when a voice of the pattern is panned), in the order Build adds them.</param>
    /// <param name="Live">The maker of the hits of a live note, or null.</param>
    /// <param name="WideNotes">
    /// The notes of a float song that also has a pattern: Build floats the pattern first and adds the notes in double, so the twin adds them after its own float
    /// (see the wrapper in StreamingInstruments), or null.
    /// </param>
    internal sealed record TwinHits(ToneHit[][] Channels, Func<int, int, ulong, ToneHit[]?>? Live, double[]? WideNotes);

    /// <summary>The hits of the pattern of a drum-voice block, as Build's <see cref="SampledInstruments.KitHitsOf"/> makes them.</summary>
    /// <param name="request">The request as Build makes it.</param>
    /// <returns>The hits, with the outputs of the choke groups they cut.</returns>
    internal static SampledInstruments.KitHits PatternHitsOf(RenderRequest request)
    {
        (IReadOnlyDictionary<string, DrumVoiceSpec> voices, _) = DrumKitSources.VoicesOfBlock(request.Block, request.ProjectRoot, request.Blocks);
        SampleSet set = SampleSet.FromSounds("drum-voice " + request.Block.Name, SoundsOf(request, voices, CancellationToken.None),
            DrumKitSources.GainDbOf(DrumKitSources.KitOf(request.Block), request.Blocks));
        return SampledInstruments.KitHitsOf(request.Block.Parameters.Any(p => p.Name == "map") ? request with { Block = WithoutMap(request.Block) } : request, set.Folder, set);
    }

    /// <summary>
    /// The hits of a drum-voice block as <see cref="RenderVoicesAsync"/> adds them, made once off the audio thread (the voices, the pattern's hits and the note sum).
    /// The pattern's hits are Build's <see cref="SampledInstruments.KitHitsOf"/>; the notes are one hit that gives their sum, added after the pattern (Build sums the
    /// notes first and clips once).
    /// </summary>
    /// <param name="request">The request as Build makes it (notes input, song's drum-voice blocks, seed).</param>
    /// <returns>The hits, or null for a block Build refuses (its take says why).</returns>
    internal static TwinHits? TwinHitsOf(RenderRequest request)
    {
        try
        {
            (IReadOnlyDictionary<string, DrumVoiceSpec> voices, _) = DrumKitSources.VoicesOfBlock(request.Block, request.ProjectRoot, request.Blocks);
            Dictionary<string, VoiceSound> sounds = SoundsOf(request, voices, CancellationToken.None);
            SampleSet set = SampleSet.FromSounds("drum-voice " + request.Block.Name, sounds, DrumKitSources.GainDbOf(DrumKitSources.KitOf(request.Block), request.Blocks));
            RenderRequest pattern = request.Block.Parameters.Any(p => p.Name == "map") ? request with { Block = WithoutMap(request.Block) } : request;
            bool hasNotes = request.Inputs.TryGetValue("notes", out byte[]? noteData) && noteData.Length > 0;
            int length = request.BarCount * request.SamplesPerBar;
            if (!hasNotes)
            {
                SampledInstruments.KitHits kit = SampledInstruments.KitHitsOf(pattern, set.Folder, set);
                Func<int, int, ulong, ToneHit?> liveKit = SampledInstruments.LiveKit(pattern, set.Folder, set);
                return new TwinHits(ChannelsOf(kit), (p, v, n) => liveKit(p, v, n) is { } hit ? [hit] : null, null);
            }

            if (Ample.Language.ChokeGroup.Voices(request.Block).Count > 0) return null;
            if (!DrumNoteMap.TryParse(request.Block.Parameters.LastOrDefault(p => p.Name == "map")?.Value, out IReadOnlyDictionary<int, string> map, out _)) return null;
            bool patternWritten = request.Block.Parameters.Any(p => p.Name is "pattern" or "patterns");
            List<ToneHit> left = [];
            List<ToneHit>? right = null;
            if (patternWritten)
            {
                SampledInstruments.KitHits kit = SampledInstruments.KitHitsOf(pattern, set.Folder, set);
                left = kit.Left;
                right = kit.Right;
            }

            Func<int, int, ulong, ToneHit[]?> live = (p, v, _) =>
                sounds.TryGetValue(DrumNoteMap.VoiceOf(p, map), out VoiceSound sound) ? [new NoteHit(sound.Samples, v / 127.0 * NoteLevel * sound.Scale)] : null;
            bool floats = InstrumentOut.Floats(request.Block.Type, request);
            if (floats)
            {
                double[] wide = WideNoteSum(request, noteData!, map, sounds, length);
                if (patternWritten) return new TwinHits(ChannelsOf(new SampledInstruments.KitHits(left, right, [], [])), null, wide);
                left.Add(new NoteSumHit(null, wide));
                return new TwinHits([[.. left]], null, null);
            }

            int[] sum = NoteSum(request, noteData!, map, sounds, length);
            left.Add(new NoteSumHit(sum, null));
            right?.Add(new NoteSumHit(sum, null));
            return new TwinHits(right is null ? [[.. left]] : [[.. left], [.. right]], live, null);
        }
        catch (Exception ex) when (ex is AmpleException or IOException)
        {
            Ample.Audio.Streaming.TwinRefusal.Say(ex.Message);
            return null;
        }
    }

    private static ToneHit[][] ChannelsOf(SampledInstruments.KitHits kit) => kit.Right is null ? [[.. kit.Left]] : [[.. kit.Left], [.. kit.Right]];

    /// <summary>The sum of all the notes of a block, one value per frame from the first to the last that is not zero (an int sum in a 16-bit song, a double sum in a float one).</summary>
    private sealed class NoteSumHit(int[]? ints, double[]? wide) : ToneHit(0, Used(ints, wide), -1)
    {
        private static int Used(int[]? ints, double[]? wide)
        {
            if (ints is not null) return Array.FindLastIndex(ints, v => v != 0) + 1;
            return Array.FindLastIndex(wide!, v => v != 0) + 1;
        }

        protected override int Sample(int step) => ints is not null ? ints[step] : (int)Math.Round(Math.Clamp(wide![step], -(1 << 20), 1 << 20));

        protected override double SampleWide(int step) => ints is not null ? ints[step] : wide![step];

        protected override void Restart()
        {
        }
    }

    /// <summary>A note played live: the voice's sound at the note's velocity, rounded per sample as the notes of the take are.</summary>
    private sealed class NoteHit(short[] sound, double velocity) : ToneHit(0, sound.Length, -1)
    {
        protected override int Sample(int step) => (int)Math.Round(sound[step] * velocity);

        protected override void Restart()
        {
        }
    }
}
