using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The Error List keeps its rows when a check finds the same problems, and the rows then go to the problems of the newest check.</summary>
public sealed class ErrorListKeptTests
{
    private static Diagnostic Problem(string message, int line) => new("AMP2001", Severity.Warning, line, 1, 4, message, string.Empty, null, null);

    [Fact]
    public void The_same_problems_keep_the_rows_and_other_problems_make_them_again()
    {
        WpfThread.Run(() =>
        {
            ErrorListPanel list = new();
            list.Show([Problem("a", 3), Problem("b", 7)]);
            int made = list.Refreshes;

            Diagnostic[] again = [Problem("a", 3), Problem("b", 7)];   // a new check, equal problems in new objects
            list.Show(again);
            Assert.Equal(made, list.Refreshes);
            list.SelectFirstForTests();
            Assert.Same(again[0], list.SelectedDiagnostic);   // Go to and the fixes read the problem of the newest check

            list.Show([Problem("a", 4), Problem("b", 7)]);   // a line moved
            Assert.Equal(made + 1, list.Refreshes);
            list.Show([Problem("a", 4)]);
            Assert.Equal(made + 2, list.Refreshes);
        });
    }
}
