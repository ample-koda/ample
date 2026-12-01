using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Ample.Stairway.Tests;

/// <summary>Stairway has its own version line next to the AMPLE version of the installer; both come from the build, and the window title follows the version.</summary>
public sealed class ProductTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public void The_About_version_row_shows_both_versions_when_they_differ()
    {
        string row = AboutInfo.Rows("1.1", "9.9.9-beta.2", "1.2.3").Single(r => r.Label == "Version").Value;
        Assert.Equal("Stairway 9.9.9-beta.2 (AMPLE 1.2.3)", row);
        Assert.Equal($"Stairway {Product.Version} (AMPLE {Product.AmpleVersion})", AboutInfo.Rows(null).Single(r => r.Label == "Version").Value);
    }

    [Fact]
    public void The_two_versions_come_from_the_build_and_are_not_the_same_line()
    {
        Assembly studio = typeof(Product).Assembly;
        Version assembly = studio.GetName().Version!;
        Assert.NotEqual("unknown", Product.Version);
        Assert.NotEqual("unknown", Product.AmpleVersion);
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$", Product.Version);   // SemVer, with or without a pre-release label (a stable 0.1.0 is allowed)
        Assert.Equal($"{assembly.Major}.{assembly.Minor}.{assembly.Build}", Product.AmpleVersion);   // the Version of Directory.Build.props, which the installer carries
        Assert.Equal($"{Product.Version}+ample.{Product.AmpleVersion}", studio.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
    }

    [Fact]
    public void The_exe_file_says_Stairway_for_the_product_and_AMPLE_for_the_file_version()
    {
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(typeof(Product).Assembly.Location);
        Assert.Equal($"{Product.Version}+ample.{Product.AmpleVersion}", info.ProductVersion);
        Assert.StartsWith(Product.AmpleVersion + ".", info.FileVersion, StringComparison.Ordinal);
        Assert.Equal(Product.Title, info.ProductName);
    }

    [Theory]
    [InlineData("0.1.0-alpha.1", "alpha", "AMPLE Stairway (alpha)")]
    [InlineData("0.1.0-beta.2+ample.0.1.40", "beta", "AMPLE Stairway (beta)")]
    [InlineData("0.1.0", "", "AMPLE Stairway")]
    [InlineData("0.1.0+build-123", "", "AMPLE Stairway")]   // the hyphen is in the build metadata, not a pre-release label
    [InlineData("0.1.0-rc.1+build-5", "rc", "AMPLE Stairway (rc)")]
    public void The_stage_and_the_window_title_follow_the_version(string version, string stage, string title)
    {
        Assert.Equal(stage, Product.StageOf(version));
        Assert.Equal(title, Product.WindowTitleOf(version));
    }

    [Fact]
    public void The_window_title_is_set_in_one_place_and_not_in_the_XAML()
    {
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Stairway", "MainWindow.xaml"));
        string root = xaml[..xaml.IndexOf('>', StringComparison.Ordinal)];   // the opening tag of the window
        Assert.DoesNotContain(" Title=", root, StringComparison.Ordinal);
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Stairway", "MainWindow.xaml.cs"));
        Assert.Contains("Title = Product.WindowTitle;", code, StringComparison.Ordinal);
        Assert.Equal(Product.WindowTitleOf(Product.Version), Product.WindowTitle);
    }
}
