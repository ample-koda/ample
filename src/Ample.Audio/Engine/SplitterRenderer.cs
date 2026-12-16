namespace Ample.Audio.Engine;

/// <summary>Splits audio into two mono channel outputs without changing their level or duration.</summary>
internal sealed class SplitterRenderer : IBlockRenderer
{
    public string BlockType => "splitter";
    public string Id => "builtin.splitter";
    public string Version => "1";

    public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        byte[] input = request.Inputs["in"];
        if (FloatTake.Makes(BlockType, false, request.FloatMode))
        {
            (float[] fl, float[] fr, bool _, int floatRate) = FloatTake.Decode(input);
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([
                new RenderOutput("left", FloatTake.Encode(fl, null, floatRate)),
                new RenderOutput("right", FloatTake.Encode(fr, null, floatRate)),
                new RenderOutput("audio", input),
            ]);
        }

        (StereoBuffer channels, int rate) = ChannelAudio.Decode(input);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([
            new RenderOutput("left", Wav.Encode(channels.Left, rate, cancellationToken)),
            new RenderOutput("right", Wav.Encode(channels.Right, rate, cancellationToken)),
            new RenderOutput("audio", input),
        ]);
    }
}
