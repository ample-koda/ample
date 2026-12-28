using System.Windows.Threading;
using Ample.Audio.Live;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Plugins;

/// <summary>
/// The sound of a plugin that is played in its own window (its keys, the teeth of a music box) while the song stands still. A plugin sounds only in the blocks it is
/// asked for; with the window open they are asked for all the time. When the keys play the same block, their voice has the sound and this one is silent.
/// </summary>
internal sealed class PluginWindowSound : IDisposable
{
    private readonly StudioAudioOutput output;
    private readonly PluginSharedKeys keys;
    private readonly int rate;
    private readonly DispatcherTimer look;
    private LiveVoice? voice;
    private bool busy;
    private bool ended;

    /// <summary>Initializes a new instance of the <see cref="PluginWindowSound"/> class.</summary>
    /// <param name="output">The output.</param>
    /// <param name="root">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="session">The running plugin.</param>
    /// <param name="rate">The rate it runs at.</param>
    public PluginWindowSound(StudioAudioOutput output, string root, string block, PluginLiveSession session, int rate)
    {
        (this.output, this.rate) = (output, rate);
        keys = new PluginSharedKeys(root, block, _ => session, rate, PluginLiveInstrument.LeadFramesFor(root), forWindow: true);
        // the output takes the voice away when it opens again for another device or another buffer
        look = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Place(), Dispatcher.CurrentDispatcher);
        Place();
    }

    /// <summary>Gets a value indicating whether the output plays it.</summary>
    internal bool Placed => voice is { } now && output.Has(now);

    /// <inheritdoc/>
    public void Dispose()
    {
        if (ended) return;
        ended = true;
        look.Stop();
        if (voice is { } last) output.Remove(last);
        voice = null;
        keys.Dispose();
    }

    private async void Place()
    {
        if (ended || busy || Placed) return;
        busy = true;
        try
        {
            (int deviceRate, int channels) = await Task.Run(output.ProbeFormat).ConfigureAwait(true);
            if (ended) return;
            LiveVoice made = new(new LiveShared(keys, rate), deviceRate, channels, "plugin window", level: StudioLevel.Keys);
            if (!await output.AddAsync(made).ConfigureAwait(true)) return;
            if (ended) output.Remove(made);
            else voice = made;
        }
        finally
        {
            busy = false;
        }
    }
}
