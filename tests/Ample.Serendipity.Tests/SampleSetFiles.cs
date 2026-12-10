using System.IO;
using Ample.Audio.Engine;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The sample sets and recordings the live tests of the sample-set player and the sources play (W21, W23): keys with a round robin and a release
/// sample, a stereo set, an SFZ set with a pitch LFO and a filter envelope, a kit, a looped recording, a stereo one and a room tone, all at the rate of
/// a song (44.1 kHz, so a stereo recording stays stereo).
/// </summary>
internal static class SampleSetFiles
{
    public const int Rate = 44100;

    /// <summary>Writes the files into a project.</summary>
    /// <param name="project">The project folder.</param>
    public static void WriteInto(string project)
    {
        void Mono(string path, short[] samples) => Save(project, path, Wav.Encode(samples, Rate));
        void Stereo(string path, short[] left, short[] right) => Save(project, path, StereoWav.Encode(new StereoBuffer(left, right), Rate));
        Mono("samples/keys/c4.wav", Tone(Rate * 4 / 5, 37, 9));
        Mono("samples/keys/c4_r2.wav", Tone(Rate * 3 / 5, 41, 8));
        Mono("samples/keys/g4.wav", Tone(Rate / 2, 29, 7));
        Mono("samples/keys/c4_rel.wav", Tone(Rate / 10, 53, 4));
        Stereo("samples/keyst/c4.wav", Tone(Rate / 2, 37, 9), Tone(Rate / 2, 31, 5));
        Stereo("samples/keyst/g3.wav", Tone(Rate / 3, 43, 9), Tone(Rate / 3, 47, 3));
        Mono("samples/kit/kick.wav", Tone(Rate / 4, 11, 12));
        Mono("samples/kit/kick_r2.wav", Tone(Rate / 5, 13, 11));
        Mono("samples/kit/snare.wav", Tone(Rate / 5, 97, 9));
        Mono("samples/kit/hat.wav", Tone(Rate / 9, 211, 6));
        Mono("samples/kit/open.wav", Tone(Rate / 2, 199, 6));
        Mono("samples/sfz/a4.wav", Tone(Rate / 2, 31, 9));
        Mono("samples/sfz/c4.wav", Tone(Rate / 2, 37, 9));
        File.WriteAllText(
            Path.Combine(project, "samples/moving.sfz"),
            "<region> sample=sfz/a4.wav lokey=0 hikey=63 pitch_keycenter=57 lfo01_freq=6 lfo01_pitch=40 lfo01_delay=0.05\n"
            + "<region> sample=sfz/c4.wav lokey=64 hikey=127 pitch_keycenter=60 cutoff=400 fileg_attack=0.05 fileg_decay=0.2 fileg_sustain=30 "
            + "fileg_depth=3600 fil_type=lpf_2p\n");
        Mono("audio/loop.wav", Tone(Rate * 3 / 2, 37, 9));
        Stereo("audio/wide.wav", Tone(Rate * 5 / 4, 37, 9), Tone(Rate * 5 / 4, 51, 6));
        Stereo("audio/room.wav", Tone(Rate * 4, 89, 6), Tone(Rate * 4, 101, 4));
    }

    // a ringing integer tone that fades out: a saw of the given step, loud enough for notes to clip when they overlap
    private static short[] Tone(int length, int step, int loud) =>
        [.. Enumerable.Range(0, length).Select(i => (short)(((i * step % 4000) - 2000) * loud * (length - i) / length))];

    private static void Save(string project, string path, byte[] bytes)
    {
        string full = Path.Combine(project, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }
}
