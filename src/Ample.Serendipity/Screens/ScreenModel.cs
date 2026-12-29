namespace Ample.Serendipity.Screens;

/// <summary>What a device screen shows.</summary>
public enum ScreenKind
{
    /// <summary>Nothing.</summary>
    Blank,

    /// <summary>The logo, when a device is connected.</summary>
    Splash,

    /// <summary>The block, the place, the tempo and the level.</summary>
    Rest,

    /// <summary>A parameter that turns.</summary>
    Knob,

    /// <summary>Eight volumes or sends.</summary>
    Bars,

    /// <summary>The beats before a take.</summary>
    Count,

    /// <summary>A take is recorded.</summary>
    Record,

    /// <summary>Play or Stop.</summary>
    Transport,

    /// <summary>The sixteen pads as drums.</summary>
    Drums,

    /// <summary>A clip or a scene that waits or plays.</summary>
    Perform,

    /// <summary>A name and a value: a loop, the zoom, a section, the tempo.</summary>
    Place,

    /// <summary>The sound that was chosen for the keys.</summary>
    Choice,

    /// <summary>A short message.</summary>
    Message,
}

/// <summary>
/// Everything a device screen can show, as plain values, so that it can be copied to the thread of a screen without making anything. See <see cref="ScreenPainter"/>.
/// </summary>
public sealed class ScreenModel
{
    /// <summary>The bars of <see cref="ScreenKind.Bars"/>.</summary>
    public const int MostBars = 8;

    /// <summary>The cells of <see cref="ScreenKind.Drums"/>.</summary>
    public const int MostCells = 16;

    /// <summary>Gets or sets what is shown.</summary>
    public ScreenKind Kind { get; set; }

    /// <summary>Gets or sets the moment it began, in milliseconds: the splash moves from there.</summary>
    public long Since { get; set; }

    /// <summary>Gets or sets where it belongs: the block of a parameter, the lane of a clip.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets what it is.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets its value.</summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>Gets or sets how the splash looks; <see cref="Count"/> is which start it is for <see cref="SplashLook.Hundredth"/>.</summary>
    public SplashLook Look { get; set; }

    /// <summary>Gets or sets when <see cref="Title"/> came on the screen, in milliseconds: a text that is too wide moves from there.</summary>
    public long TitleSince { get; set; }

    /// <summary>Gets or sets when <see cref="Name"/> came on the screen.</summary>
    public long NameSince { get; set; }

    /// <summary>Gets or sets when <see cref="Value"/> came on the screen.</summary>
    public long ValueSince { get; set; }

    /// <summary>Gets or sets a value indicating whether a text that is too wide moves; else it ends in three dots.</summary>
    public bool Scrolls { get; set; }

    /// <summary>Gets or sets the place of a chosen sound in its list, "Song 3 / 12".</summary>
    public string Place { get; set; } = string.Empty;

    /// <summary>Gets or sets how far the sound of the keys is.</summary>
    public MidiLive.LiveStage Stage { get; set; }

    /// <summary>Gets or sets the position of a parameter, 0 to 1.</summary>
    public double Norm { get; set; }

    /// <summary>Gets or sets the tempo.</summary>
    public double Tempo { get; set; } = 120;

    /// <summary>Gets or sets the place in the song, in beats from its start.</summary>
    public double Beat { get; set; }

    /// <summary>Gets or sets the beats of a bar.</summary>
    public double BeatsPerBar { get; set; } = 4;

    /// <summary>Gets or sets the level on the left; 1 is full.</summary>
    public double Left { get; set; }

    /// <summary>Gets or sets the level on the right.</summary>
    public double Right { get; set; }

    /// <summary>Gets or sets a value indicating whether the song plays (Perform: whether the clip does).</summary>
    public bool Playing { get; set; }

    /// <summary>Gets or sets the beats that are left before a take.</summary>
    public int Count { get; set; }

    /// <summary>Gets or sets the length of the take so far, in beats.</summary>
    public double Length { get; set; }

    /// <summary>Gets or sets how many of <see cref="Bars"/> there are.</summary>
    public int BarCount { get; set; }

    /// <summary>Gets or sets the bar that moves, or -1.</summary>
    public int Marked { get; set; } = -1;

    /// <summary>Gets the bars, 0 to 1.</summary>
    public double[] Bars { get; } = new double[MostBars];

    /// <summary>Gets or sets the cells that are lit, a bit each.</summary>
    public int Lit { get; set; }

    /// <summary>Gets or sets the names of the cells, two letters each; not changed after it is set.</summary>
    public IReadOnlyList<string> Cells { get; set; } = [];

    /// <summary>Gets the curve the parameter belongs to.</summary>
    public ScreenCurve Curve { get; } = new();

    /// <summary>Gets or sets a number that goes up when the same picture has to be sent again.</summary>
    public int Fresh { get; set; }

    /// <summary>Gets or sets a number that goes up when the picture is also tried over the one the device shows by itself.</summary>
    public int Over { get; set; }

    /// <summary>Takes everything of another.</summary>
    /// <param name="other">The other.</param>
    public void CopyFrom(ScreenModel other)
    {
        ArgumentNullException.ThrowIfNull(other);
        (Kind, Since, Title, Name, Value, Norm) = (other.Kind, other.Since, other.Title, other.Name, other.Value, other.Norm);
        (Tempo, Beat, BeatsPerBar, Left, Right, Playing) = (other.Tempo, other.Beat, other.BeatsPerBar, other.Left, other.Right, other.Playing);
        (Count, Length, BarCount, Marked, Lit, Cells) = (other.Count, other.Length, other.BarCount, other.Marked, other.Lit, other.Cells);
        (Fresh, Over, Look) = (other.Fresh, other.Over, other.Look);
        (TitleSince, NameSince, ValueSince, Scrolls, Place, Stage) = (other.TitleSince, other.NameSince, other.ValueSince, other.Scrolls, other.Place, other.Stage);
        other.Bars.AsSpan().CopyTo(Bars);
        Curve.CopyFrom(other.Curve);
    }
}
