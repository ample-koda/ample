using System.Collections.Immutable;
using Ample.Tracker.Formats;
using Ample.Tracker.Text;

namespace Ample.Tracker;

/// <summary>Puts the sample files that lie outside a module into it. A file that many samples name is read once and its sound is shared; all samples of the
/// module together, each counted for itself as a reader counts them, stay under the limit.</summary>
public sealed class TrackerOutsideSamples
{
    private readonly Dictionary<string, Known> sounds = [];
    private readonly TrackerLimits limits;
    private long bytes;

    /// <summary>Begins with a module.</summary>
    /// <param name="module">The module.</param>
    /// <param name="limits">What its samples may cost.</param>
    public TrackerOutsideSamples(TrackerModule module, TrackerLimits limits)
    {
        ArgumentNullException.ThrowIfNull(module);
        ArgumentNullException.ThrowIfNull(limits);
        Module = module;
        this.limits = limits;
        foreach (TrackerSample s in module.Samples) bytes += s.Data.Length * 2L;
    }

    /// <summary>The module with the sounds that were put in.</summary>
    public TrackerModule Module { get; private set; }

    /// <summary>Puts a sound in, cut to the length that the module gives.</summary>
    /// <param name="sample">The sample, from 1.</param>
    /// <param name="name">What names the file: the same name is the same sound, and its bytes are looked at once.</param>
    /// <param name="file">The WAV file; not looked at when the name is known.</param>
    /// <exception cref="ArgumentException">There is no such sample, the file cannot be read, or the samples together pass the limit.</exception>
    public void Put(int sample, string name, TrackerSampleBytes file)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(file);
        if (sample < 1 || sample > Module.Samples.Length) throw new ArgumentException($"There is no sample {sample}.");
        TrackerSample old = Module.Samples[sample - 1];
        if (!sounds.TryGetValue(name, out Known? known))
        {
            known = new Known(WavFile.Read(file.Wav.ToArray()));
            sounds[name] = known;
        }

        if (known.Error.Length > 0) throw new ArgumentException(known.Error);
        WavSound wav = known.Sound;
        int frames = wav.Data.Length / wav.Channels;
        if (old.Frames > 0 && old.Frames < frames) frames = old.Frames;
        long after = bytes - old.Data.Length * 2L + (long)frames * wav.Channels * 2;
        if (ModelLimits.Over(0, 0, 0, 0, 0, 0, after, limits) is { } much)
        {
            known.Refuse(much);
            throw new ArgumentException(much);
        }

        if (!known.Cuts.TryGetValue(frames, out Cut? cut))
        {
            int count = frames * wav.Channels;
            short[] data = count == wav.Data.Length ? wav.Data : wav.Data.AsSpan(0, count).ToArray();
            cut = new Cut(data, Hashing.OfSamples(data));
            known.Cuts[frames] = cut;
        }

        bytes = after;
        TrackerSample made = old with
        {
            Encoding = wav.Wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = wav.Channels,
            Frames = frames,
            Data = cut.Data,
            Sha256 = cut.Sha256,
            Missing = false,
            Loop = Inside(old.Loop, frames),
            Sustain = Inside(old.Sustain, frames),
        };
        ImmutableArray<TrackerSample> all = Module.Samples.SetItem(sample - 1, made);
        Module = Module with { Samples = all };
    }

    private static TrackerLoop? Inside(TrackerLoop? loop, int frames)
    {
        if (loop is null) return null;
        TrackerLoop l = loop.Value;
        return SampleCoding.Fit(l.Start, l.End, frames, l.Kind);
    }

    /// <summary>The sound of a file up to a frame.</summary>
    private sealed record Cut(short[] Data, string Sha256);

    /// <summary>A file that was looked at.</summary>
    private sealed class Known
    {
        internal Known(WavSound sound)
        {
            Sound = sound;
            Error = sound.Error.Length > 0 ? $"The file cannot be used: {sound.Error}." : "";
        }

        internal WavSound Sound { get; private set; }

        internal string Error { get; private set; }

        internal Dictionary<int, Cut> Cuts { get; } = [];

        // what did not fit is let go of, and is not read again for the next sample that names it
        internal void Refuse(string why)
        {
            Sound = new WavSound(why);
            Error = why;
        }
    }
}
