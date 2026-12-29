namespace Ample.Serendipity.Tests;

/// <summary>What the bubble says while Koda works.</summary>
public sealed class KodaWorkTests
{
    [Theory]
    [InlineData("tool", "ample_edit: running", "Changes the song")]
    [InlineData("tool", "ample_midi_import: running", "Uses midi import")]
    [InlineData("command", "running: dir C:\\secret", "Runs a command")]
    [InlineData("thinking", "A **shuffle** in `drums` fits", "A shuffle in drums fits")]
    [InlineData("assistant", "I gave [new-song.amplet](project/new-song.amplet:1) a\nwestern feel", "I gave new-song.amplet a western feel")]
    [InlineData("user", "make it a cowboy song", null)]
    [InlineData("info", "Used: 3 tokens.", null)]
    [InlineData("assistant", "  ", null)]
    public void A_line_of_the_work_is_a_step_in_words(string kind, string text, string? step) =>
        Assert.Equal(step, KodaWork.Step(new AssistantLine(1, kind, text)));

    [Fact]
    public void A_long_step_is_cut_with_an_ellipsis()
    {
        string step = KodaWork.Step(new AssistantLine(1, "thinking", new string('g', 400)))!;
        Assert.Equal(150, step.Length);
        Assert.EndsWith("…", step, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-3, "0:00")]
    [InlineData(9, "0:09")]
    [InlineData(135, "2:15")]
    [InlineData(3725, "62:05")]
    public void The_time_is_minutes_and_seconds(int seconds, string shown) => Assert.Equal(shown, KodaWork.Time(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void An_answer_shows_the_words_of_a_link_alone()
    {
        KodaAnswer answer = KodaAnswer.Of("I gave [new-song.amplet](project/new-song.amplet:1) a western feel.");
        Assert.Equal("I gave new-song.amplet a western feel.", answer.Text);
    }
}
