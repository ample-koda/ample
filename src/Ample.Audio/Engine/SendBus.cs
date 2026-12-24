namespace Ample.Audio.Engine;

/// <summary>
/// The send block: up to four sounds go in. <c>through</c> is their plain sum (what carries on to the mix) and <c>send</c> is the sum with a send level per input (what goes to a shared
/// effect such as one reverb). Put the effect after <c>send</c> and a mixer after <c>through</c> and the effect, and four tracks share one reverb with their own amount each.
/// </summary>
internal sealed class SendRenderer : IBlockRenderer
{
    public string BlockType => "send";

    public string Id => "builtin.send";

    public string Version => "2";

    // ample 3: the same sums in float; a level of -60 dB or lower sends nothing
    private static IReadOnlyList<RenderOutput> RenderFloat(RenderRequest r, string[] levels, int length)
    {
        // the inputs are read in place and the two sums are built in their takes: no arrays as long as the song (plan D step 10)
        List<(FloatTake.FloatView View, float Send, int Lane)> inputs = [];
        string? Written(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
        ChannelCurves? moving = ChannelCurves.OfSend(Written, r.SamplesPerBar, r.SampleRate);
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        bool stereo = false;
        int rate = r.SampleRate;
        for (int i = 1; i <= 4; i++)
        {
            if (!r.Inputs.TryGetValue("in" + i, out byte[]? input)) continue;
            FloatTake.FloatView view = new(input);
            stereo |= view.Stereo;
            rate = view.SampleRate;
            inputs.Add((view, ChannelCurves.StillSend(Written, levels, i) / 32768f, i));
        }

        byte[] through = FloatTake.Header(length, stereo, rate), sent = FloatTake.Header(length, stereo, rate);
        foreach ((FloatTake.FloatView view, float still, int lane) in inputs)
        {
            bool moves = moving?.LevelMoves(lane) == true;
            float send = still;
            for (int n = 0; n < length && n < view.Frames; n++)
            {
                if (moves) send = moving!.Gain(lane, origin + n, 0) / 32768f;   // level2 follows a curve: its level at every sample
                float left = view.Left(n);
                FloatTake.Write(through, n, 0, stereo, FloatTake.Read(through, n, 0, stereo) + left);
                FloatTake.Write(sent, n, 0, stereo, FloatTake.Read(sent, n, 0, stereo) + (left * send));
                if (!stereo) continue;
                float right = view.Right(n);
                FloatTake.Write(through, n, 1, true, FloatTake.Read(through, n, 1, true) + right);
                FloatTake.Write(sent, n, 1, true, FloatTake.Read(sent, n, 1, true) + (right * send));
            }
        }

        return [new RenderOutput("through", through), new RenderOutput("send", sent)];
    }

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        string[] levels = Text("levels").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        int length = r.BarCount * r.SamplesPerBar;
        if (FloatTake.Makes(BlockType, false, r.FloatMode)) return ValueTask.FromResult(RenderFloat(r, levels, length));
        string? Written(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value;
        ChannelCurves? moving = ChannelCurves.OfSend(Written, r.SamplesPerBar, r.SampleRate);
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        int[] sendLeft = new int[length], sendRight = new int[length], throughLeft = new int[length], throughRight = new int[length];
        bool stereo = false;
        int rate = r.SampleRate;
        for (int i = 1; i <= 4; i++)
        {
            if (!r.Inputs.TryGetValue("in" + i, out byte[]? input))
            {
                continue;
            }

            stereo |= ChannelAudio.IsStereo(input);
            (StereoBuffer buffer, rate) = ChannelAudio.Decode(input);
            int send = ChannelCurves.StillSend(Written, levels, i);
            bool moves = moving?.LevelMoves(i) == true;
            for (int n = 0; n < length && n < buffer.Left.Length; n++)
            {
                if (moves) send = moving!.Gain(i, origin + n, 0);
                throughLeft[n] += buffer.Left[n];
                throughRight[n] += buffer.Right[n];
                sendLeft[n] += (int)((long)buffer.Left[n] * send >> 15);
                sendRight[n] += (int)((long)buffer.Right[n] * send >> 15);
            }
        }

        byte[] Encode(int[] left, int[] right) => stereo
            ? StereoWav.Encode(new StereoBuffer([.. left.Select(v => FixedAudio.Clip(v))], [.. right.Select(v => FixedAudio.Clip(v))]), rate)
            : Wav.Encode([.. left.Select(v => FixedAudio.Clip(v))], rate, cancellationToken);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("through", Encode(throughLeft, throughRight)), new RenderOutput("send", Encode(sendLeft, sendRight))]);
    }
}
