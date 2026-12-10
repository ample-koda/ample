namespace Ample.Serendipity.Tests;

/// <summary>NT19 part 2 without the window: a chord command of the roll writes the voiced chord once, and a read-only roll (what a pipeline makes) takes it back and says so.</summary>
public sealed class RollChordCommandTests
{
    private const string Chord = "1:0:1:72:100 1:0:1:76:100 1:0:1:79:100";

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    [Theory]
    [InlineData("roll-chord-inversion-up", "1:0:1:76:100 1:0:1:79:100 1:0:1:84:100")]
    [InlineData("roll-chord-drop2", "1:0:1:64:100 1:0:1:72:100 1:0:1:79:100")]
    [InlineData("roll-chord-open", "1:0:1:72:100 1:0:1:79:100 1:0:1:88:100")]
    public void A_chord_command_writes_the_voiced_chord_once(string command, string expected) => OnSta(() =>
    {
        PianoRollView roll = new();
        List<string> written = [];
        roll.NotesChanged += written.Add;
        roll.Show(Chord, 4, 1);
        roll.SelectAll();
        Assert.True(roll.RunCommand(command));
        Assert.Equal([expected], written);
    });

    [Fact]
    public void A_read_only_roll_takes_a_chord_command_back_and_says_so() => OnSta(() =>
    {
        PianoRollView roll = new();
        List<string> written = [];
        int refused = 0;
        roll.NotesChanged += written.Add;
        roll.EditRefused += () => refused++;
        roll.Show(Chord, 4, 1);
        roll.ReadOnly = true;   // as SongDocument sets it after Show for a pipeline clip
        roll.SelectAll();
        Assert.True(roll.RunCommand("roll-chord-inversion-up"));
        Assert.Empty(written);
        Assert.Equal(1, refused);
        roll.SelectAll();
        Assert.True(roll.RunCommand("roll-chord-inversion-up"));   // the notes were put back: the same command is refused again
        Assert.Equal(2, refused);
    });
}
