using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Breakpoints on block lines and watch expressions of the Debug build (BL6, Z122).</summary>
public sealed class BlockBreakpointsTests
{
    private static readonly (string, int, int)[] Blocks = [("kick", 3, 6), ("bass", 8, 12), ("one", 14, -1)];

    [Fact]
    public void A_breakpoint_inside_a_block_stops_once_when_it_starts_running()
    {
        BlockBreakpoints stops = new(Blocks, [10]);
        Assert.Equal(1, stops.Count);
        Assert.Null(stops.Starting("bass", "queued"));
        Assert.Equal(10, stops.Starting("bass", "running"));
        Assert.Null(stops.Starting("bass", "running"));
        Assert.Null(stops.Starting("kick", "running"));
    }

    [Fact]
    public void Header_close_and_one_line_blocks_count_and_lines_between_blocks_do_not()
    {
        BlockBreakpoints stops = new(Blocks, [3, 12, 14, 7, 13]);
        Assert.Equal(3, stops.Starting("kick", "running"));
        Assert.Equal(12, stops.Starting("bass", "running"));
        Assert.Equal(14, stops.Starting("one", "running"));
        Assert.Equal(3, stops.Count);
    }

    [Fact]
    public void An_inner_block_of_an_instance_stops_at_the_instance_line()
    {
        BlockBreakpoints stops = new([("pad", 2, 4)], [2]);
        Assert.Equal(2, stops.Starting("pad.voice", "running"));
        Assert.Equal(2, stops.Starting("pad/fx", "running"));
        Assert.Null(stops.Starting("padding", "running"));
    }

    [Fact]
    public void Parallel_reports_of_one_block_stop_once()
    {
        BlockBreakpoints stops = new(Blocks, [4]);
        int hits = 0;
        Parallel.For(0, 64, _ =>
        {
            if (stops.Starting("kick", "running") is not null) Interlocked.Increment(ref hits);
        });
        Assert.Equal(1, hits);
    }

    private static readonly NotePipeline.DebugVariable[] Vars =
    [
        new("bar", "5", "Int"), new("name", "\"lead\"", "String"), new("gain", "0.5", "Float"),
    ];

    [Theory]
    [InlineData("bar", "5")]
    [InlineData("bar * 2 + 1", "11")]
    [InlineData("(bar - 1) / 2", "2")]
    [InlineData("bar % 2", "1")]
    [InlineData("bar > 4 && gain < 1", "true")]
    [InlineData("!(bar == 5) || false", "false")]
    [InlineData("len(name)", "4")]
    [InlineData("name + \"!\"", "lead!")]
    [InlineData("name == 'lead'", "true")]
    [InlineData("-gain", "-0.5")]
    public void A_watch_expression_is_evaluated_on_the_variables(string expression, string expected)
    {
        Assert.Equal(expected, WatchExpression.Evaluate(expression, Vars));
    }

    [Theory]
    [InlineData("missing + 1", "missing is not in scope")]
    [InlineData("bar / 0", "division by zero")]
    [InlineData("name * 2", "not a number")]
    [InlineData("(bar", "')' is missing")]
    [InlineData("bar bar", "unexpected")]
    [InlineData("'open", "quote is not closed")]
    public void A_watch_expression_that_cannot_be_evaluated_says_why(string expression, string part)
    {
        string shown = WatchExpression.Evaluate(expression, Vars);
        Assert.StartsWith("(", shown);
        Assert.Contains(part, shown);
    }

    [Fact]
    public void A_watch_expression_is_bounded_in_length_and_nesting()
    {
        Assert.Equal("(too long)", WatchExpression.Evaluate(new string('1', 201), Vars));
        Assert.Contains("nested too deep", WatchExpression.Evaluate(new string('(', 40) + "1" + new string(')', 40), Vars));
    }
}
