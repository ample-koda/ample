using System.Buffers.Binary;

namespace Ample.Audio.Engine;

/// <summary>Plays the sound backwards (a reversed hit makes a swell that lands on the beat).</summary>
internal sealed class ReverseRenderer : ExtraEffect
{
    public override string BlockType => "reverse";

    public override string Version => "1";

    public override string Determinism => "exact";

    protected override bool HasFloatPath => true;

    protected override IReadOnlyList<RenderOutput> ProcessFloat(RenderRequest r, CancellationToken cancellationToken)
    {
        // each frame is read at its mirrored place and written: no arrays of the song in between (MEM-3)
        if (!r.Inputs.TryGetValue("in", out byte[]? input)) return Out(FloatTake.Header(r.BarCount * r.SamplesPerBar, false, r.SampleRate));
        FloatTake.FloatView view = new(input);
        byte[] take = FloatTake.Header(view.Frames, view.Stereo, view.SampleRate);
        for (int i = 0, from = view.Frames - 1; from >= 0; i++, from--)
        {
            FloatTake.Write(take, i, 0, view.Stereo, view.Left(from));
            if (view.Stereo) FloatTake.Write(take, i, 1, true, view.Right(from));
        }

        return Out(take);
    }

    protected override IReadOnlyList<RenderOutput> Process(RenderRequest r, CancellationToken cancellationToken)
    {
        if (!r.Inputs.TryGetValue("in", out byte[]? input)) return Out(Wav.Header(r.BarCount * r.SamplesPerBar, r.SampleRate));
        bool stereo = ChannelAudio.IsStereo(input);
        int rate = Wav.SampleRate(input);
        Pcm16 pcm = Wav.Read(input, mono: false);
        byte[] take = stereo ? StereoWav.Header(pcm.Frames, rate) : Wav.Header(pcm.Frames, rate);
        int stride = stereo ? 4 : 2;
        for (int at = 44, from = pcm.Frames - 1; from >= 0; at += stride, from--)
        {
            BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(at), pcm.Left(from));
            if (stereo) BinaryPrimitives.WriteInt16LittleEndian(take.AsSpan(at + 2), pcm.Right(from));
        }

        return Out(take);
    }
}
