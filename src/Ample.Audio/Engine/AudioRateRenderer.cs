namespace Ample.Audio.Engine;

/// <summary>Normalizes effect inputs to the song's sample rate before DSP and timeline automation.</summary>
internal sealed class AudioRateRenderer(IBlockRenderer renderer) : IBlockRenderer
{
    public string BlockType => renderer.BlockType;
    public string Id => renderer.Id;
    public string Version => renderer.Version + "/audio-rate-1";
    public string Determinism => renderer.Determinism;
    public string ToolprintJson => renderer.ToolprintJson;

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        Dictionary<string, byte[]> inputs = new(request.Inputs, StringComparer.Ordinal);
        foreach (var port in request.Template.Inputs.Where(port => port.Type == "audio"))
        {
            if (!inputs.TryGetValue(port.Name, out byte[]? audio)) continue;
            // a float take stays float: resampled in double, no step of 16 bit on the way (ample 3)
            // the rate is read from the header: a take at the song's rate (nearly always) is never decoded here (plan D step 10)
            if (FloatTake.Is(audio))
            {
                if (new FloatTake.FloatView(audio).SampleRate == request.SampleRate) continue;
                (float[] floatLeft, float[] floatRight, bool floatStereo, int floatRate) = FloatTake.Decode(audio);
                if (floatRate == request.SampleRate) continue;
                float[] outLeft = ResampleFloat(floatLeft, floatRate, request.SampleRate, cancellationToken);
                float[]? outRight = floatStereo ? ResampleFloat(floatRight, floatRate, request.SampleRate, cancellationToken) : null;
                inputs[port.Name] = FloatTake.Encode(outLeft, outRight, request.SampleRate);
                continue;
            }

            if (Wav.SampleRate(audio) == request.SampleRate) continue;
            (StereoBuffer channels, int rate) = ChannelAudio.Decode(audio);
            short[] left = Resample(channels.Left, rate, request.SampleRate, cancellationToken);
            inputs[port.Name] = ChannelAudio.IsStereo(audio)
                ? StereoWav.Encode(new StereoBuffer(left, Resample(channels.Right, rate, request.SampleRate, cancellationToken)), request.SampleRate)
                : Wav.Encode(left, request.SampleRate, cancellationToken);
        }
        return renderer.RenderAsync(request with { Inputs = inputs }, cancellationToken);
    }

    /// <summary>The linear resampling of <see cref="Resample"/> for a float take: the same taps, the fraction in double, no rounding and no clip.</summary>
    private static float[] ResampleFloat(float[] samples, int sourceRate, int targetRate, CancellationToken cancellationToken)
    {
        if (samples.Length == 0) return [];
        float[] result = new float[checked((int)(((long)samples.Length * targetRate + sourceRate / 2) / sourceRate))];
        for (int i = 0; i < result.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            long position = (long)i * sourceRate;
            int index = (int)(position / targetRate);
            double fraction = (double)(position % targetRate) / targetRate;
            double first = samples[Math.Min(index, samples.Length - 1)];
            double second = samples[Math.Min(index + 1, samples.Length - 1)];
            result[i] = (float)((first * (1 - fraction)) + (second * fraction));
        }

        return result;
    }

    private static short[] Resample(short[] samples, int sourceRate, int targetRate, CancellationToken cancellationToken)
    {
        short[] result = new short[checked((int)(((long)samples.Length * targetRate + sourceRate / 2) / sourceRate))];
        for (int i = 0; i < result.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            long position = (long)i * sourceRate;
            int index = (int)(position / targetRate);
            long fraction = position % targetRate;
            int first = samples[Math.Min(index, samples.Length - 1)];
            int second = samples[Math.Min(index + 1, samples.Length - 1)];
            result[i] = (short)((first * (targetRate - fraction) + second * fraction) / targetRate);
        }
        return result;
    }
}
