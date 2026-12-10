namespace Ample.Serendipity.Tests;

/// <summary>M1: where a new project goes and how a recent project's age reads.</summary>
public sealed class NewProjectRulesTests
{
    [Fact]
    public void A_new_project_is_a_folder_with_the_name_inside_the_chosen_folder()
    {
        (string? path, string? problem) = NewProjectRules.Target(@"C:\music", "my song", _ => false);
        Assert.Null(problem);
        Assert.Equal(@"C:\music\my song", path);
    }

    [Theory]
    [InlineData(@"C:\music", "")]
    [InlineData(@"C:\music", "..")]
    [InlineData(@"C:\music", @"a\b")]
    [InlineData(@"C:\music", "a/b")]
    [InlineData(@"C:\music", " lead")]
    [InlineData("music", "x")]
    [InlineData(null, "x")]
    public void A_name_that_is_not_one_folder_name_or_a_parent_that_is_not_rooted_is_refused(string? parent, string name)
    {
        (string? path, string? problem) = NewProjectRules.Target(parent, name, _ => false);
        Assert.Null(path);
        Assert.NotNull(problem);
    }

    [Fact]
    public void A_name_that_is_taken_is_refused()
    {
        (string? path, string? problem) = NewProjectRules.Target(@"C:\music", "taken", _ => true);
        Assert.Null(path);
        Assert.Contains("already", problem);
    }

    [Theory]
    [InlineData(1, "today")]
    [InlineData(30, "yesterday")]
    [InlineData(24 * 5, "5 days ago")]
    [InlineData(24 * 90, "3 months ago")]
    [InlineData(24 * 800, "2 years ago")]
    public void The_age_reads_in_days_months_and_years(int hours, string expected) => Assert.Equal(expected, NewProjectRules.AgeText(TimeSpan.FromHours(hours)));

    [Fact]
    public void The_window_starts_in_the_last_folder_when_it_is_there_else_in_documents()
    {
        Assert.Equal(@"D:\music", NewProjectDialog.StartFolder(@"D:\music", _ => true));
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        Assert.Equal(documents, NewProjectDialog.StartFolder(@"D:\gone", _ => false));
        Assert.Equal(documents, NewProjectDialog.StartFolder(string.Empty, _ => true));
        Assert.Equal(documents, NewProjectDialog.StartFolder("relative", _ => true));
    }
}
