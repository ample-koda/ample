using System.Diagnostics;
using System.Text.RegularExpressions;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A regular expression over text from outside has a match timeout, and the timeout is handled where the expression is used: a hostile long line gives the plain fallback
/// ("nothing found", the text as it is) in bounded time and never throws out of the public method.
/// </summary>
public sealed class RegexTimeoutTests
{
    private const int Hostile = 50_000;
    private const int LimitMilliseconds = 8000;   // the timeout of an expression is 1 s; many of them in one call stay far below this

    // (a+)+$ takes exponential time on "aaaa...b": with one millisecond it always times out
    private static readonly Regex Slow = new("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
    private static readonly string Trap = new string('a', 60) + "b";

    [Fact]
    public void The_helper_treats_a_timeout_as_no_match_and_keeps_the_text()
    {
        Assert.False(SafeRegex.IsMatch(Slow, Trap));
        Assert.False(SafeRegex.Match(Slow, Trap).Success);
        Assert.Empty(SafeRegex.Matches(Slow, Trap));
        Assert.Equal(Trap, SafeRegex.Replace(Slow, Trap, "x"));
        Assert.Equal([Trap], SafeRegex.Split(Slow, Trap));
    }

    [Fact]
    public void The_helper_gives_the_same_answers_as_the_expression_when_it_is_fast()
    {
        Regex digits = new(@"\d+", RegexOptions.None, TimeSpan.FromSeconds(1));
        Assert.True(SafeRegex.IsMatch(digits, "a12"));
        Assert.Equal("12", SafeRegex.Match(digits, "a12b").Value);
        Assert.Equal(["1", "22"], SafeRegex.Matches(digits, "1 22").Select(m => m.Value));
        Assert.Equal("a#b#", SafeRegex.Replace(digits, "a1b22", "#"));
        Assert.Equal(["a", "b"], SafeRegex.Split(digits, "a1b"));
    }

    [Fact]
    public void A_note_row_with_a_hostile_run_of_digits_is_read_in_bounded_time_without_notes()
    {
        string row = new string('1', Hostile) + ":" + new string('1', Hostile);
        Stopwatch watch = Stopwatch.StartNew();
        IReadOnlyList<(int Bar, double Beat, double Length, int Pitch, int Velocity)> notes = SequenceReads.NotesOf(row);
        Assert.Empty(notes);
        // test-pattern-ok: a liveness bound: hostile input is read in bounded time (each expression times out at 1 s); 8 s is not a budget
        Assert.True(watch.ElapsedMilliseconds < LimitMilliseconds, "took " + watch.ElapsedMilliseconds + " ms");
        Assert.Single(SequenceReads.NotesOf("x 1:0:1:60:90 y"));
        Assert.Single(SequenceReads.NotesOf("12345:0:1:60:90"));
    }

    [Fact]
    public void A_notes_line_with_a_hostile_long_literal_is_read_in_bounded_time_and_is_not_literal()
    {
        string song = "midi-clip lead at 1 for 2 {\n  notes \"" + new string('a', Hostile) + "!\"\n}\n";
        Stopwatch watch = Stopwatch.StartNew();
        (int From, int To, int Open, string Type)? span = ListenHighlight.BlockSpan(song, "lead");
        Assert.NotNull(span);
        IReadOnlyList<(int From, int To, bool Literal)> lines = ListenHighlight.NotesLines(song, span.Value);
        Assert.Single(lines);
        Assert.False(lines[0].Literal);
        // test-pattern-ok: a liveness bound: hostile input is read in bounded time (each expression times out at 1 s); 8 s is not a budget
        Assert.True(watch.ElapsedMilliseconds < LimitMilliseconds, "took " + watch.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void A_hostile_literal_made_of_blanks_and_a_hostile_declaration_do_not_throw()
    {
        string song = "midi-clip lead at 1 for 2 {\n  notes \"" + new string(' ', Hostile) + "1:0!\"\n}\n" + new string('x', Hostile) + " " + new string('y', Hostile);
        Stopwatch watch = Stopwatch.StartNew();
        (int From, int To, int Open, string Type)? span = ListenHighlight.BlockSpan(song, "lead");
        if (span is { } s) Assert.NotNull(ListenHighlight.NotesLines(song, s));
        // test-pattern-ok: a liveness bound: hostile input is read in bounded time (each expression times out at 1 s); 8 s is not a budget
        Assert.True(watch.ElapsedMilliseconds < LimitMilliseconds, "took " + watch.ElapsedMilliseconds + " ms");
    }

    [Theory]
    [InlineData("a: ")]
    [InlineData("a ")]
    [InlineData("a (b, version c) ")]
    public void The_help_of_a_block_type_with_a_hostile_long_line_is_not_a_block_type_and_does_not_throw(string unit)
    {
        string markdown = string.Concat(Enumerable.Repeat(unit, Hostile / unit.Length));
        Stopwatch watch = Stopwatch.StartNew();
        Assert.Null(DocTip.ForBlockType(markdown, new Dictionary<string, Ample.Language.TemplateSpec>()));
        DocTipContent read = DocTip.Read(markdown + "\n\n`x` **y** " + markdown);
        Assert.NotEmpty(read.Blocks);
        // test-pattern-ok: a liveness bound: hostile input is read in bounded time (each expression times out at 1 s); 8 s is not a budget
        Assert.True(watch.ElapsedMilliseconds < LimitMilliseconds, "took " + watch.ElapsedMilliseconds + " ms");
    }

    [Fact]
    public void Id_checks_and_melody_words_with_hostile_input_do_not_throw()
    {
        Assert.False(AssistantSessionStore.IsId(new string('a', Hostile)));
        Assert.Null(MelodyText.MidiOf(new string('c', Hostile)));
        Assert.Equal(string.Empty, MelodyText.ParseChord(new string('c', Hostile)).Root);
    }
}
