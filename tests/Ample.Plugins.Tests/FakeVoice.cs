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

    /// <summary>Gets or sets a value indicating whether it sounds without a note and never stops.</summary>
    public bool Drones { get; set; }

    /// <summary>Gets or sets what the plugin does beside its work, when it is made, when it plays and when it ends.</summary>
    public Action? Does { get; set; }

    /// <summary>Forgets everything.</summary>
    public void Fresh()
    {
        Does = null;
        down.Clear();
        (left, Tail, Drones) = (0, 0, false);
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
        for (int i = 0; i < channel.Length; i++) channel[i] = down.Count > 0 || Drones ? 0.5f : left-- > 0 ? 0.1f : 0;
    }
}
