using System.Buffers.Binary;
using System.Globalization;
using Ample.Audio.Engine;

namespace Ample.Stairway;

/// <summary>What the master of a built song measures (plan/native-studio-gaps.md E5): the integrated loudness and the highest sample.</summary>
/// <param name="Lufs">The integrated loudness in LUFS (ITU-R BS.1770), or null when the sound is too short or silent.</param>
/// <param name="PeakDb">The highest sample in dB below full scale (a sample peak, not an oversampled true peak); minus infinity for silence.</param>
/// <param name="ShortTermLufs">The highest short-term loudness (3 s window), or null when the sound is shorter than 3 s or silent.</param>
/// <param name="TruePeakDb">The true peak in dBTP (4 times oversampled, ITU-R BS.1770); minus infinity for silence.</param>
public sealed record MasterMeasure(double? Lufs, double PeakDb, double? ShortTermLufs = null, double TruePeakDb = double.NegativeInfinity)
{
    /// <summary>The short-term loudness as the mixer shows it ("ST -9.1"), or "ST -" when there is none.</summary>
    public string ShortTermText => ShortTermLufs is { } l ? "ST " + l.ToString("0.0", CultureInfo.InvariantCulture) : "ST -";

    /// <summary>The true peak as the mixer shows it ("TP -1.2 dB"), or "TP -inf".</summary>
    public string TruePeakText => "TP " + DbText(Math.Pow(10, TruePeakDb / 20));

    /// <summary>The loudness as the mixer shows it ("-9.8 LUFS"), or "-" when there is none.</summary>
    public string LufsText => Lufs is { } l ? l.ToString("0.0", CultureInfo.InvariantCulture) + " LUFS" : "- LUFS";

    /// <summary>Measures a WAV (mono or stereo, 16 bit) as the take bank holds it.</summary>
    /// <param name="wav">The file.</param>
    /// <returns>The measurement.</returns>
    public static MasterMeasure Measure(byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(wav);
        bool stereo = wav.Length >= 44 && BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)) == 2;
        IReadOnlyList<short[]> channels;
        int rate;
        if (stereo)
        {
            (StereoBuffer buffer, rate) = StereoWav.Decode(wav);
            channels = [buffer.Left, buffer.Right];
        }
        else
        {
            (short[] samples, rate) = Wav.Decode(wav);
            channels = [samples];
        }

        int peak = 0;
        foreach (short[] channel in channels)
        {
            foreach (short sample in channel) peak = Math.Max(peak, Math.Abs((int)sample));
        }

        return new MasterMeasure(Loudness.IntegratedLufs(channels, rate), DbOf(peak / 32768.0), Loudness.ShortTermMaxLufs(channels, rate), Loudness.TruePeakDb(channels));
    }

    /// <summary>A level (0..1 of full scale) in dB as the mixer shows it: one decimal, or "-inf" below -90 dB.</summary>
    /// <param name="amplitude">The level.</param>
    public static string DbText(double amplitude)
    {
        double db = DbOf(amplitude);
        return double.IsFinite(db) && db > -90 ? db.ToString("0.0", CultureInfo.InvariantCulture) + " dB" : "-inf";
    }

    private static double DbOf(double amplitude) => amplitude > 0 ? 20 * Math.Log10(amplitude) : double.NegativeInfinity;
}
