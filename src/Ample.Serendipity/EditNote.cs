namespace Ample.Serendipity;

/// <summary>
/// A note while the piano roll edits it: the start in beats from bar 1 and its whole length, also over bar lines. A note that ends where it was read keeps its original
/// entries (<see cref="Unchanged"/>), so opening and saving a clip changes nothing.
/// </summary>
public sealed class EditNote
{
    private readonly RollChain? original;
    private readonly (double Start, double Length, int Pitch, int Velocity) read;
    private readonly string readMarks = string.Empty;
    private readonly int? readTie;

    /// <summary>Initializes a new instance of the <see cref="EditNote"/> class for a note of the text.</summary>
    /// <param name="chain">The note with its pieces.</param>
    public EditNote(RollChain chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        original = chain;
        TextIndex = chain.First;
        Start = chain.Start;
        Length = chain.Length;
        Pitch = chain.Head.Pitch;
        Velocity = chain.Head.Velocity;
        Marks = readMarks = RollTies.WithoutTie(chain.Head.Marks);
        Voice = RollTies.VoiceOnly(chain.Head.Voice);
        Tie = readTie = RollTies.TieOf(chain.Head);
        read = (Start, Length, Pitch, Velocity);
    }

    /// <summary>Initializes a new instance of the <see cref="EditNote"/> class for a new note.</summary>
    /// <param name="start">The start in beats from bar 1.</param>
    /// <param name="length">The length in beats.</param>
    /// <param name="pitch">The pitch.</param>
    /// <param name="velocity">The velocity.</param>
    public EditNote(double start, double length, int pitch, int velocity)
    {
        Start = start;
        Length = length;
        Pitch = pitch;
        Velocity = velocity;
        read = (double.NaN, double.NaN, -1, -1);
    }

    /// <summary>Gets the place of its first piece in the text that was read, or -1 for a new note.</summary>
    public int TextIndex { get; } = -1;

    /// <summary>Gets or sets the start in beats from bar 1.</summary>
    public double Start { get; set; }

    /// <summary>Gets or sets the length in beats.</summary>
    public double Length { get; set; }

    /// <summary>Gets or sets the pitch.</summary>
    public int Pitch { get; set; }

    /// <summary>Gets or sets the velocity.</summary>
    public int Velocity { get; set; }

    /// <summary>Gets or sets the marks as written (<c>;pan=20</c>), without the tie.</summary>
    public string Marks { get; set; } = string.Empty;

    /// <summary>Gets the channel, bank and program as written (<c>:0:0:33</c>), empty for a plain note.</summary>
    public string Voice { get; init; } = string.Empty;

    /// <summary>Gets or sets the tie id its pieces have, or null.</summary>
    public int? Tie { get; set; }

    /// <summary>Gets or sets a value indicating whether the note is selected.</summary>
    public bool Selected { get; set; }

    /// <summary>Gets a value indicating whether the note has the pitch it was read with.</summary>
    public bool PitchIsRead => read.Pitch == Pitch;

    /// <summary>
    /// Gets the entries of a note that is where it was read, or null when it must be cut anew. A tied note with only another pitch or velocity keeps its pieces and the
    /// marks of each.
    /// </summary>
    public IReadOnlyList<RollNote>? Unchanged
    {
        get
        {
            if (original is null || read.Start != Start || read.Length != Length || Tie != readTie) return null;
            bool sameMarks = Marks == readMarks;
            if (sameMarks && Pitch == read.Pitch && Velocity == read.Velocity) return original.Pieces;
            if (Tie is not { } tie || (!sameMarks && original.Pieces.Count > 1)) return null;   // a changed curve is cut anew over the pieces
            string Written(RollNote piece) => sameMarks ? piece.Marks
                : RollTies.VoiceOnly(piece.Voice) != piece.Voice ? Marks   // its tie is the ninth field
                : NoteExpressionLane.Set(Marks, "tie", tie, -1);
            return [.. original.Pieces.Select(p => p with { Pitch = Pitch, Velocity = Velocity, Marks = Written(p) })];
        }
    }

    /// <summary>The note as one entry, also when it is longer than its bar (for the chords of a selection and the clipboard; the text gets <see cref="RollTies.Write"/>).</summary>
    /// <param name="grid">The bars of the clip.</param>
    /// <returns>The entry.</returns>
    public RollNote Whole(RollBars grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        double start = Math.Max(0, Math.Round(Start, 6));
        int bar = grid.BarOf(start);
        double beat = Math.Round(start - grid.Start(bar), 6);
        return new RollNote(bar, Math.Max(0, beat), Math.Round(Length, 6), Pitch, Velocity, Marks, Voice);
    }

    /// <summary>A copy of the note with its marks and its voice; it gets a tie of its own when it needs one.</summary>
    /// <returns>The copy.</returns>
    public EditNote Copy() => new(Start, Length, Pitch, Velocity) { Marks = Marks, Voice = Voice };
}
