using Ample.Storage.Projects;

namespace Ample.Storage.Tests;

/// <summary>A python that answers is not always Python: on Windows it can be the Microsoft Store shortcut, which installs nothing.</summary>
public sealed class PythonJudgeTests
{
    private const string StoreStub = "Python was not found; run without arguments to install from the Microsoft Store, or disable this shortcut from Settings > Manage App Execution Aliases.";

    private static EnvironmentFinding Probed(string detail) => new("python (voice worker)", true, detail, string.Empty);

    [Theory]
    [InlineData("Python 3.12.4")]
    [InlineData("Python 3.10.0")]
    [InlineData("python 3.10.0")]
    [InlineData("Python 3.13.0rc1")]
    [InlineData("Python 4.0.0")]
    public void A_python_of_3_10_or_newer_stays_ok(string detail)
    {
        EnvironmentFinding found = EnvironmentCheck.JudgePython(Probed(detail), InstallEnvironment.Windows);
        Assert.True(found.Ok);
        Assert.Equal(detail, found.Detail);
    }

    [Theory]
    [InlineData(StoreStub)]
    [InlineData("")]
    [InlineData("python3.12")]
    [InlineData("Pythonista 1.0")]
    public void An_answer_that_is_not_a_python_version_counts_as_missing(string detail)
    {
        EnvironmentFinding found = EnvironmentCheck.JudgePython(Probed(detail), InstallEnvironment.Windows);
        Assert.False(found.Ok);
        Assert.False(found.NoFix);   // the installer can still offer to install Python
        Assert.Contains("winget install Python.Python.3.12", found.Hint, StringComparison.Ordinal);
        Assert.Contains("App execution aliases", found.Hint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Python 3.9.1")]
    [InlineData("python 3.9.18")]
    [InlineData("Python 3.0.1")]
    [InlineData("Python 3.7.17")]
    public void A_python_3_older_than_3_10_is_refused_with_the_way_to_get_a_newer_one(string detail)
    {
        EnvironmentFinding found = EnvironmentCheck.JudgePython(Probed(detail), InstallEnvironment.Windows);
        Assert.False(found.Ok);
        Assert.False(found.NoFix);   // the installer can still offer a newer Python
        Assert.Equal(detail, found.Detail);
        Assert.Contains("needs Python 3.10 or newer", found.Hint, StringComparison.Ordinal);
        Assert.Contains("winget install Python.Python.3.12", found.Hint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3, 10, true)]
    [InlineData(3, 9, false)]
    [InlineData(3, 0, false)]
    [InlineData(3, 13, true)]
    [InlineData(2, 99, false)]
    [InlineData(4, 0, true)]
    public void The_rule_for_a_usable_python_is_one_function(int major, int minor, bool usable) => Assert.Equal(usable, EnvironmentCheck.IsUsablePython(major, minor));

    [Theory]
    [InlineData("Python 3.12.4", true, 3, 12)]
    [InlineData("Python 3.13.0rc1", true, 3, 13)]
    [InlineData("python 2.7.18", true, 2, 7)]
    [InlineData("Python 3", false, 0, 0)]
    [InlineData("python3.12", false, 0, 0)]
    [InlineData("", false, 0, 0)]
    [InlineData("Python was not found; run without arguments to install from the Microsoft Store", false, 0, 0)]
    public void A_version_is_read_only_from_a_python_answer(string detail, bool read, int major, int minor)
    {
        Assert.Equal(read, EnvironmentCheck.TryReadPythonVersion(detail, out int gotMajor, out int gotMinor));
        Assert.Equal((major, minor), (gotMajor, gotMinor));
    }

    [Fact]
    public void The_alias_advice_is_for_windows_only()
    {
        EnvironmentFinding found = EnvironmentCheck.JudgePython(Probed(StoreStub), InstallEnvironment.Debian);
        Assert.False(found.Ok);
        Assert.DoesNotContain("App execution aliases", found.Hint, StringComparison.Ordinal);
    }

    [Fact]
    public void Python_2_is_still_refused_and_a_missing_python_is_left_alone()
    {
        Assert.False(EnvironmentCheck.JudgePython(Probed("Python 2.7.18"), InstallEnvironment.Windows).Ok);
        EnvironmentFinding missing = new("python (voice worker)", false, "not found", "hint");
        Assert.Same(missing, EnvironmentCheck.JudgePython(missing, InstallEnvironment.Windows));
    }
}
