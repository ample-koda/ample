using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.Screens;

/// <summary>What the screens read, as a test sets it. It counts how often it is asked.</summary>
internal sealed class FakeFeed : IScreenFeed
{
    private double tempo = 120;

    /// <summary>Gets how often the tempo was read: something was made for a screen.</summary>
    public int Asked { get; private set; }

    /// <inheritdoc/>
    public string? Block { get; set; } = "bass";

    /// <inheritdoc/>
    public string? Song { get; set; }

    /// <inheritdoc/>
    public string? Sound { get; set; }

    /// <inheritdoc/>
    public Ample.Serendipity.MidiLive.LiveStage Stage { get; set; }

    /// <inheritdoc/>
    public double BeatsPerBar { get; set; } = 4;

    /// <inheritdoc/>
    public double Tempo
    {
        get
        {
            Asked++;
            return tempo;
        }
        set => tempo = value;
    }

    /// <inheritdoc/>
    public double Beat { get; set; }

    /// <inheritdoc/>
    public bool Playing { get; set; }

    /// <inheritdoc/>
    public bool Recording { get; set; }

    /// <inheritdoc/>
    public double CountIn { get; set; }

    /// <inheritdoc/>
    public (double Left, double Right) Level { get; set; }

    /// <inheritdoc/>
    public ScreenClip? Waiting { get; set; }

    /// <summary>Gets or sets the clips and scenes that play.</summary>
    public string[] Plays { get; set; } = [];

    /// <inheritdoc/>
    public bool IsPlaying(string id) => Plays.Contains(id);
}

/// <summary>A screen that keeps what it gets.</summary>
/// <param name="width">The pixels of a row.</param>
/// <param name="height">The rows.</param>
internal sealed class FakeScreen(int width, int height) : IScreenOutput
{
    /// <inheritdoc/>
    public event Action? Ready;

    /// <inheritdoc/>
    public int Width => width;

    /// <inheritdoc/>
    public int Height => height;

    /// <inheritdoc/>
    public bool OwnText { get; init; }

    /// <inheritdoc/>
    public bool Answers { get; init; }

    /// <inheritdoc/>
    public int RefreshMs { get; init; }

    /// <summary>Gets or sets a value indicating whether it was unplugged.</summary>
    public bool Gone { get; set; }

    /// <summary>Gets the frames.</summary>
    public List<PixelCanvas> Frames { get; } = [];

    /// <summary>Gets how often the picture was taken away.</summary>
    public int Cleared { get; private set; }

    /// <summary>Says that it is ready.</summary>
    public void Answer() => Ready?.Invoke();

    /// <inheritdoc/>
    public bool Send(PixelCanvas frame)
    {
        if (Gone) return false;
        PixelCanvas copy = new(width, height);
        copy.CopyFrom(frame);
        Frames.Add(copy);
        return true;
    }

    /// <inheritdoc/>
    public void Clear() => Cleared++;

    /// <summary>Gets how often a frame was tried over what the screen shows by itself.</summary>
    public int Tried { get; private set; }

    /// <inheritdoc/>
    public void Over(PixelCanvas frame) => Tried++;
}

/// <summary>Runs nothing: the test calls <see cref="FramePump.Tick"/>.</summary>
internal sealed class ByHand : IDisposable
{
    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
