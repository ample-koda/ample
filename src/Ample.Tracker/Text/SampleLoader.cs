using Ample.Tracker.Formats;

namespace Ample.Tracker.Text;

/// <summary>Gives a sample of a text its sound.</summary>
internal static class SampleLoader
{
    /// <summary>Asks for the file once; what it says is kept with the sample.</summary>
    internal static TrackerSample Load(string text, SampleText t, TrackerSampleSource samples)
    {
        if (t.Loaded is not null) return t.Loaded;
        t.Loaded = t.Path.Length == 0 ? t.Sample : Sound(text, t, samples);
        return t.Loaded;
    }

    private static void Put(string text, SampleText t, string code, TrackerSeverity severity, string message, string? fix = null) =>
        t.Issues.Add(new TrackerIssue(code, severity, message, WordCursor.PlaceOf(text, t.At!.Start, t.At.End), fix));

    private static TrackerSample Sound(string text, SampleText t, TrackerSampleSource samples)
    {
        TrackerSample s = t.Sample with { TextPath = t.Path };
        TrackerSampleBytes? file = samples(t.Path);
        if (file is null)
        {
            Put(text, t, "AMP7021", TrackerSeverity.Error, $"The sample file {t.Path} is not there.", "put the file back, or choose another one");
            return s with { Missing = true };
        }

        // The caller knows that it is not there and goes on without it.
        if (file.Wav.Length == 0) return s with { Missing = true };
        WavSound wav = WavFile.Read(file.Wav.ToArray());
        if (wav.Error.Length > 0)
        {
            Put(text, t, "AMP7024", TrackerSeverity.Error, $"{t.Path} cannot be used: {wav.Error}.");
            return s with { Missing = true };
        }

        if (wav.Rounded) Put(text, t, "AMP7022", TrackerSeverity.Info, $"{t.Path} has more than 16 bits; it is rounded to 16.");
        bool wide = t.Bits == 0 ? wav.Wide : t.Bits == 16;
        short[] data = wav.Data;
        if (wide != wav.Wide)
        {
            data = new short[wav.Data.Length];
            for (int i = 0; i < data.Length; i++) data[i] = (short)(wide ? wav.Data[i] * 256 : wav.Data[i] >> 8);
        }

        int frames = data.Length / wav.Channels;
        string hash = Hashing.OfSamples(data);
        if (t.Hash.Length > 0 && t.Hash != hash)
        {
            Put(text, t, "AMP7025", TrackerSeverity.Error, $"{t.Path} is not the sound that this text was made with: its fingerprint is {hash}.", "remove the sha256 to take the new sound");
        }

        s = s with
        {
            Missing = false,
            Encoding = wide ? SampleEncoding.Pcm16 : SampleEncoding.Pcm8,
            Channels = wav.Channels,
            Frames = frames,
            Data = data,
            Sha256 = hash,
            C5Rate = t.HasRate ? s.C5Rate : Math.Max(1, wav.Rate),
        };
        if (!t.HasLoop && (wav.Loop is not null || wav.Sustain is not null))
        {
            Put(text, t, "AMP7023", TrackerSeverity.Info, $"{t.Path} has a loop of its own, and the text names none: it is used.");
            return s with { Loop = wav.Loop, Sustain = wav.Sustain };
        }

        if (Outside(s.Loop, frames) || Outside(s.Sustain, frames))
        {
            Put(text, t, "AMP7003", TrackerSeverity.Error, $"A loop of this sample goes on behind its end: {t.Path} has {frames} frames.");
            return s with { Loop = Fit(s.Loop, frames), Sustain = Fit(s.Sustain, frames) };
        }

        return s;
    }

    private static bool Outside(TrackerLoop? loop, int frames) => loop is not null && (loop.Value.End > frames || loop.Value.Start >= loop.Value.End);

    private static TrackerLoop? Fit(TrackerLoop? loop, int frames) => loop is null ? null : SampleCoding.Fit(loop.Value.Start, loop.Value.End, frames, loop.Value.Kind);
}
