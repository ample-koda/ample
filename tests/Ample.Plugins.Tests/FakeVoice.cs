namespace Ample.Plugins.Tests;

/// <summary>
/// The sound of the stand-in plugins: full while a note or a pedal is down, then a tail. Like Surge XT it plays a held note on after the reset of its format.
/// </summary>
internal sealed class FakeVoice
{
    private readonly HashSet<int> down = [];
    private long left;

    /// <summary>Gets or sets the frames it rings on after the last note, softly.</summary>
    public long Tail { get; set; }

    /// <summary>Gets or sets the frames between two echoes; 0 for none. An echo lasts for one block of 512 frames or fewer.</summary>
    public long EchoEvery { get; set; }

    /// <summary>Gets or sets how long every block takes to make.</summary>
    public TimeSpan Works { get; set; }

    private long echoAt;

    /// <summary>Gets or sets a value indicating whether it sounds without a note and never stops.</summary>
    public bool Drones { get; set; }

    /// <summary>Gets or sets what the plugin does beside its work, when it is made, when it plays and when it ends.</summary>
    public Action? Does { get; set; }

    /// <summary>Forgets everything.</summary>
    public void Fresh()
    {
        Does = null;
        down.Clear();
        (left, Tail, Drones, EchoEvery, Works, echoAt) = (0, 0, false, 0, TimeSpan.Zero, 0);
    }

    /// <summary>A plugin that is made again knows no note and no echo; what it is like stays.</summary>
    public void Made()
    {
        Does?.Invoke();
        down.Clear();
        left = 0;
    }

    /// <summary>A note.</summary>
    /// <param name="note">The note.</param>
    /// <param name="on">Whether it starts.</param>
    public void Note(int note, bool on)
    {
        if (on) down.Add(note);
        else if (down.Remove(note) && down.Count == 0) left = Tail;
    }

    /// <summary>Writes a block.</summary>
    /// <param name="channel">The channel.</param>
    public void Fill(Span<float> channel)
    {
        Does?.Invoke();
        // test-pattern-ok: a slow plugin takes this long for a block; nothing waits for it
        if (Works > TimeSpan.Zero) Thread.Sleep(Works);
        if (EchoEvery > 0)
        {
            for (int i = 0; i < channel.Length; i++) channel[i] = echoAt++ % EchoEvery < 512 ? 0.1f : 0;
            return;
        }

        for (int i = 0; i < channel.Length; i++) channel[i] = down.Count > 0 || Drones ? 0.5f : left-- > 0 ? 0.1f : 0;
    }
}
