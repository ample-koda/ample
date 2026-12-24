namespace Ample.Tracker.Formats;

/// <summary>A sample that a decoder unpacked.</summary>
internal sealed class VorbisSample
{
    /// <summary>Makes it.</summary>
    internal VorbisSample(short[] data, int channels)
    {
        Data = data;
        Channels = channels;
    }

    /// <summary>The values, the channels next to each other.</summary>
    internal short[] Data { get; }

    /// <summary>One or two.</summary>
    internal int Channels { get; }
}
