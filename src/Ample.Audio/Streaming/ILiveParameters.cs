namespace Ample.Audio.Streaming;

/// <summary>A live twin that takes a changed parameter of its block while it plays, without being made again (a plugin that runs in its own process).</summary>
public interface ILiveParameters
{
    /// <summary>Hands the plugin a new value (any thread but the audio thread; it is heard in the next block that is sent).</summary>
    /// <param name="key">The key the plugin knows the parameter by.</param>
    /// <param name="value">The value.</param>
    /// <returns>False when the change was dropped (the queue was full).</returns>
    bool SetParam(string key, double value);
}
