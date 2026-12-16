using Ample.Audio.Engine;
using Ample.Storage.Takes;

namespace Ample.Engine.Engine;

/// <summary>
/// A take of a song with <c>tail on</c> exported on its own (a mixer, a bus, an effect after them): it is made over the song and the tail bars, so it ends
/// where the build cut the song's master take (<see cref="MasterTail"/>). A take that is not longer (an instrument, a song with <c>tail off</c>) stays as it is.
/// </summary>
public static class TailExport
{
    /// <summary>The plugin id of the take the build's tail cut makes (BuildEngine.TailCutAsync).</summary>
    public const string CutPlugin = "tail-cut";

    /// <summary>Gets the length and the rate of the master take the build cut, or null when <paramref name="tailOf"/> names no such take (no tail, or not given).</summary>
    /// <param name="bank">The take bank.</param>
    /// <param name="tailOf">The take id of the song's master as the build made it, or null.</param>
    /// <returns>The frames and the sample rate, or null.</returns>
    public static (long Frames, int Rate)? Cut(Takebank bank, string? tailOf)
    {
        ArgumentNullException.ThrowIfNull(bank);
        if (string.IsNullOrWhiteSpace(tailOf)) return null;
        TakeRead cut = bank.ReadTake(bank.ResolveTakeId(tailOf));
        if (cut.Plan.Plan.PluginId != CutPlugin || cut.Take.Data.Count == 0) return null;
        TakeDataRef data = cut.Take.Data[0];
        using Stream read = bank.OpenData(data.DataId);
        using MemoryStream copy = new();
        read.CopyTo(copy);
        (StereoBuffer both, int rate) = ChannelAudio.Decode(copy.ToArray());
        return (both.Left.Length, rate);
    }

    /// <summary>Cuts a take (16-bit WAV, mono or stereo) to the master's length when it is longer and has the master's rate.</summary>
    /// <param name="wav">The take.</param>
    /// <param name="cut">The master's frames and rate (<see cref="Cut(Takebank, string?)"/>).</param>
    /// <returns>The take, cut, or the same bytes.</returns>
    public static byte[] CutTo(byte[] wav, (long Frames, int Rate) cut)
    {
        ArgumentNullException.ThrowIfNull(wav);
        if (FloatTake.Is(wav))
        {
            // a float take (ample 3) is cut as floats and stays a float take
            (float[] fl, float[] fr, bool floatStereo, int floatRate) = FloatTake.Decode(wav);
            if (floatRate != cut.Rate || fl.Length <= cut.Frames) return wav;
            int floatEnd = (int)cut.Frames;
            return FloatTake.Encode(fl.AsSpan(0, floatEnd).ToArray(), floatStereo ? fr.AsSpan(0, floatEnd).ToArray() : null, floatRate);
        }

        (StereoBuffer both, int rate) = ChannelAudio.Decode(wav);
        if (rate != cut.Rate || both.Left.Length <= cut.Frames) return wav;
        int end = (int)cut.Frames;
        return ChannelAudio.IsStereo(wav)
            ? StereoWav.Encode(new StereoBuffer(both.Left.AsSpan(0, end).ToArray(), both.Right.AsSpan(0, end).ToArray()), rate)
            : Wav.Encode(both.Left.AsSpan(0, end).ToArray(), rate);
    }
}
