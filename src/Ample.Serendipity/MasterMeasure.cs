using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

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
        using MemoryStream stream = new(wav, writable: false);
        return Measure(stream, CancellationToken.None);
    }

    /// <summary>Measures a seekable WAV stream piece by piece, so the song is never in memory as a whole.</summary>
    /// <param name="wav">The file, from its start.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The measurement.</returns>
    public static MasterMeasure Measure(Stream wav, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(wav);
        long size = wav.Length;
        byte[] header = new byte[44];
        wav.Position = 0;
        if (wav.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length || !header.AsSpan(0, 4).SequenceEqual("RIFF"u8))
        {
            throw new InvalidDataException("Not a WAV file.");
        }

        if (Ample.Audio.Engine.FloatTake.Is(header))
        {
            // a float take (ample 2 and later): measured as it is, without a step to 16 bits
            using MemoryStream all = new();
            wav.Position = 0;
            wav.CopyTo(all);
            (float[] left, float[] right, bool floatStereo, int floatRate) = Ample.Audio.Engine.FloatTake.Decode(all.ToArray());
            LoudnessMeter floatMeter = new(floatStereo ? 2 : 1, floatRate);
            for (int done = 0; done < left.Length;)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(4096, left.Length - done);
                float[] l = left.AsSpan(done, count).ToArray();
                float[][] chunk = floatStereo ? [l, right.AsSpan(done, count).ToArray()] : [l];
                floatMeter.Add(chunk, count);
                done += count;
            }

            return new MasterMeasure(floatMeter.IntegratedLufs, DbOf(floatMeter.SamplePeakExact / 32768.0), floatMeter.ShortTermMaxLufs, floatMeter.TruePeakDb);
        }

        int channels = BinaryPrimitives.ReadInt16LittleEndian(header.AsSpan(22)) == 2 ? 2 : 1;
        int rate = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(24));
        // the same bytes as StereoWav.Decode and Wav.Decode read: a claimed size never reads past the file
        long start = 44, claimed = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(40));
        if (channels == 2)
        {
            long dataAt = 36;
            byte[] chunk = new byte[8];
            for (long pos = 12; pos + 8 <= size;)
            {
                wav.Position = pos;
                wav.ReadExactly(chunk);
                int length = BinaryPrimitives.ReadInt32LittleEndian(chunk.AsSpan(4));
                if (chunk.AsSpan(0, 4).SequenceEqual("data"u8))
                {
                    dataAt = pos;
                    claimed = Math.Min(length < 0 ? int.MaxValue : length, size - pos - 8);
                    break;
                }

                long next = pos + 8 + length + (length & 1);
                if (length < 0 || next > size) break;
                pos = next;
            }

            start = dataAt + 8;
        }

        int frameBytes = channels * 2;
        long frames = Math.Max(0, Math.Min(claimed, size - start)) / frameBytes;
        LoudnessMeter meter = new(channels, rate);
        byte[] raw = new byte[4096 * frameBytes];
        short[][] pieces = new short[channels][];
        for (int c = 0; c < channels; c++) pieces[c] = new short[4096];
        wav.Position = Math.Min(start, size);
        for (long done = 0; done < frames;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int count = (int)Math.Min(4096, frames - done);
            wav.ReadExactly(raw, 0, count * frameBytes);
            for (int i = 0; i < count; i++)
            {
                for (int c = 0; c < channels; c++) pieces[c][i] = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan((i * frameBytes) + (c * 2)));
            }

            meter.Add(pieces, count);
            done += count;
        }

        return new MasterMeasure(meter.IntegratedLufs, DbOf(meter.SamplePeak / 32768.0), meter.ShortTermMaxLufs, meter.TruePeakDb);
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
