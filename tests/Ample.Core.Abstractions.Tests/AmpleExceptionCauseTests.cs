namespace Ample.Core.Abstractions.Tests;

// #2539: the cause of an AmpleException is Exception.InnerException, the trigger parser is one function, and a wrapped failure shows the AMP text
public sealed class AmpleExceptionCauseTests
{
    [Fact]
    public void The_cause_is_the_inner_exception_and_shows_in_ToString()
    {
        IOException io = new("disk full");
        AmpleException ex = new("AMP5601", "The take could not be kept.", io);
        Assert.Same(io, ex.InnerException);
        Assert.Contains("disk full", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_task_that_fails_with_an_AMP5601_around_an_IOException_shows_the_AMP_text()
    {
        Task failed = Task.FromException(new AmpleException("AMP5601", "The take could not be kept.", new IOException("disk full")));
        Assert.Equal("The take could not be kept.", AmpleException.MessageOf(failed.Exception!));
        Assert.Equal("disk full", AmpleException.MessageOf(new AggregateException(new IOException("disk full"))));
    }

    [Theory]
    [InlineData("SQLite Error 19: 'AMP5224: a take cannot be changed'.", "AMP5224", "a take cannot be changed'.")]
    [InlineData("AMP5201: gone", "AMP5201", "gone")]
    public void A_trigger_message_becomes_its_code_with_the_database_error_as_cause(string text, string code, string message)
    {
        InvalidOperationException database = new(text);
        AmpleException? raised = AmpleException.FromTrigger(database);
        Assert.NotNull(raised);
        Assert.Equal(code, raised.DiagnosticCode);
        Assert.Equal(message, raised.Message);
        Assert.Same(database, raised.InnerException);
    }

    [Theory]
    [InlineData("constraint failed")]
    [InlineData("AMP52")]
    [InlineData("AMP52x4: not a code")]
    public void A_message_without_a_trigger_code_is_no_failure(string text) =>
        Assert.Null(AmpleException.FromTrigger(new InvalidOperationException(text)));
}
