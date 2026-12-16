namespace Ample.Audio.Engine;

/// <summary>
/// The <c>click</c> block: a metronome. One short click per beat over the length of the block (a louder, higher one on the first beat of every bar when <c>accent</c> is on),
/// two or four clicks per beat with <c>per_beat</c>. The clicks are integer square bursts with a linear fade, so the same song gives the same samples on every machine.
/// </summary>
public static class ClickBlock
{
    /// <summary>Gets the renderer of the block.</summary>
    public static IReadOnlyList<IBlockRenderer> All { get; } = [new ClickRenderer()];

    private sealed class ClickRenderer : IBlockRenderer
    {
        public string BlockType => "click";

        public string Id => "builtin.click";

        public string Version => "1";

        public string Determinism => "machine-exact";

        public ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("out", InstrumentOut.Floats(BlockType, r)
                ? FrameSources.EncodeFloat(new ClickTake(r), r.SampleRate, cancellationToken)   // ample 3: the burst without the integer step
                : FrameSources.Encode(new ClickTake(r), r.SampleRate, cancellationToken))]);
    }
}
