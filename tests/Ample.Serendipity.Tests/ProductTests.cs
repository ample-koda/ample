using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Ample.Serendipity.Tests;

/// <summary>Serendipity carries the version of AMPLE and the same stage (beta); the name shows in two sizes, "AMPLE" small and "Serendipity" large.</summary>
public sealed class ProductTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Fact]
    public void The_About_version_row_shows_the_AMPLE_version_and_the_stage_as_the_CLI_does()
    {
        string row = AboutInfo.Rows("1.1", "1.2.3").Single(r => r.Label == "Version").Value;
        Assert.Equal("AMPLE 1.2.3 (beta)", row);
        Assert.Equal($"AMPLE {Product.AmpleVersion} (beta)", AboutInfo.Rows(null).Single(r => r.Label == "Version").Value);
    }

    [Fact]
    public void The_version_is_the_AMPLE_version_of_the_build()
    {
        Assembly studio = typeof(Product).Assembly;
        Version assembly = studio.GetName().Version!;
        Assert.NotEqual("unknown", Product.AmpleVersion);
        Assert.Equal(Product.AmpleVersion, Product.Version);
        Assert.Equal($"{assembly.Major}.{assembly.Minor}.{assembly.Build}", Product.AmpleVersion);   // the Version of Directory.Build.props, which the installer carries
        Assert.Equal(Product.AmpleVersion, studio.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
        Assert.DoesNotContain(studio.GetCustomAttributes<AssemblyMetadataAttribute>(), a => a.Key.EndsWith("Version", StringComparison.Ordinal) && a.Key != "AmpleVersion");   // no own version line
    }

    [Fact]
    public void The_exe_file_says_AMPLE_Serendipity_for_the_product_and_the_AMPLE_version()
    {
        FileVersionInfo info = FileVersionInfo.GetVersionInfo(typeof(Product).Assembly.Location);
        Assert.Equal(Product.AmpleVersion, info.ProductVersion);
        Assert.StartsWith(Product.AmpleVersion + ".", info.FileVersion, StringComparison.Ordinal);
        Assert.Equal("AMPLE Serendipity", info.ProductName);
        Assert.Equal(Product.Title, info.ProductName);
    }

    [Fact]
    public void The_window_title_is_the_full_name_with_the_stage_of_AMPLE()
    {
        Assert.Equal("AMPLE Serendipity (beta)", Product.WindowTitle);
        Assert.DoesNotContain("alpha", Product.WindowTitle, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_brand_mark_shows_AMPLE_small_and_Serendipity_large() => OnSta(() =>
    {
        System.Windows.Controls.TextBlock block = new();
        BrandMark.Fill(block, 20, withStage: true);
        System.Windows.Documents.Run[] runs = block.Inlines.OfType<System.Windows.Documents.Run>().ToArray();
        Assert.Equal(["AMPLE ", "Serendipity", " (beta)"], runs.Select(r => r.Text));
        Assert.Equal(20, runs[1].FontSize);
        Assert.True(runs[0].FontSize < runs[1].FontSize);
        Assert.True(runs[2].FontSize < runs[1].FontSize);
        BrandMark.Fill(block, 13);
        Assert.Equal("AMPLE Serendipity", new System.Windows.Documents.TextRange(block.ContentStart, block.ContentEnd).Text);
    });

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

    [Fact]
    public void The_window_title_is_set_in_one_place_and_not_in_the_XAML()
    {
        string xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml"));
        string root = xaml[..xaml.IndexOf('>', StringComparison.Ordinal)];   // the opening tag of the window
        Assert.DoesNotContain(" Title=", root, StringComparison.Ordinal);
        string code = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Ample.Serendipity", "MainWindow.xaml.cs"));
        Assert.Contains("Title = Product.WindowTitle;", code, StringComparison.Ordinal);
    }
}
