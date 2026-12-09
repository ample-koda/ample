using System.IO;

namespace Ample.Stairway.Tests;

/// <summary>Q1: the Guide, the help page and the language reference of the Help menu; only pages of this installation of one shape are ever opened.</summary>
public sealed class HelpGuideTests
{
    private static string Installation()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-help-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "docs", "guide"));
        Directory.CreateDirectory(Path.Combine(root, "docs", "help"));
        File.WriteAllText(Path.Combine(root, "docs", "guide", "index.html"), "<p>guide</p>");
        File.WriteAllText(Path.Combine(root, "docs", "guide", "piano-roll.html"), "<p>roll</p>");
        File.WriteAllText(Path.Combine(root, "docs", "help", "help.html"), "<p>help</p>");
        File.WriteAllText(Path.Combine(root, "secret.html"), "<p>not a guide page</p>");
        return root;
    }

    [Fact]
    public void The_guide_and_the_help_page_of_this_installation_open()
    {
        string root = Installation();
        try
        {
            Assert.EndsWith("/docs/guide/index.html", HelpAnchors.GuideUrl(root), StringComparison.Ordinal);
            Assert.EndsWith("/docs/guide/piano-roll.html", HelpAnchors.GuideUrl(root, HelpAnchors.GuidePageFor(3)), StringComparison.Ordinal);
            Assert.EndsWith("/docs/help/help.html", HelpAnchors.PageUrl(root), StringComparison.Ordinal);
            Assert.EndsWith("/docs/help/help.html#language-index", HelpAnchors.Url(root, HelpAnchors.ForSection("language-index")), StringComparison.Ordinal);
            Assert.Null(HelpAnchors.GuideUrl(root, "missing.html"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("../secret.html")]
    [InlineData("..\\secret.html")]
    [InlineData("/secret.html")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("sub/index.html")]
    [InlineData("INDEX.HTML")]
    [InlineData("index.html\n")]
    [InlineData("index.exe")]
    [InlineData("")]
    public void A_guide_page_that_is_not_a_plain_page_name_is_never_opened(string page)
    {
        string root = Installation();
        try
        {
            Assert.Null(HelpAnchors.GuideUrl(root, page));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Theory]
    [InlineData("language-03-syntax--meter", true)]
    [InlineData("language-index", true)]
    [InlineData("language-index\n", false)]
    [InlineData("language-", false)]
    [InlineData("javascript:alert(1)", false)]
    public void A_section_anchor_has_one_shape(string section, bool ok) => Assert.Equal(ok, HelpAnchors.ForSection(section) is not null);

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("calc.exe")]
    [InlineData("ms-settings:")]
    [InlineData(null)]
    public void Only_a_file_address_reaches_the_shell(string? url)
    {
        bool launched = false;
        Assert.False(HelpAnchors.OpenUrl(url, _ => launched = true));
        Assert.False(launched);
    }

    [Fact]
    public void Every_view_has_a_guide_page_that_exists_in_the_repository()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        foreach (int? view in new int?[] { null, 0, 1, 2, 3, 4, 5 })
        {
            Assert.True(File.Exists(Path.Combine(dir, "docs", "guide", HelpAnchors.GuidePageFor(view))), HelpAnchors.GuidePageFor(view));
        }
    }

    [Fact]
    public void Report_a_problem_opens_a_new_issue_with_the_versions_and_nothing_personal()
    {
        string url = ProblemReport.Url();
        Assert.True(ProblemReport.IsAllowed(url));
        List<string> opened = [];
        Assert.True(HelpAnchors.OpenSite(url, u => { opened.Add(u); return true; }));
        Assert.Equal([url], opened);
        Assert.False(HelpAnchors.OpenUrl(url, _ => true));   // the help path stays file-only
        Dictionary<string, string> fields = Fields(url);
        Assert.Equal(["title", "body"], fields.Keys);
        Assert.Equal("Problem: ", fields["title"]);
        string body = fields["body"];
        Assert.Contains("## What happened", body, StringComparison.Ordinal);
        Assert.Contains("AMPLE " + Product.AmpleVersion + " (Stairway " + Product.Version + ", commit ", body, StringComparison.Ordinal);   // as About
        Assert.Contains($"Windows {Environment.OSVersion.Version.Major}.{Environment.OSVersion.Version.Minor}, build {Environment.OSVersion.Version.Build}", body, StringComparison.Ordinal);
        Assert.Contains("\n.NET " + Environment.Version + "\n", body, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(body, @"\.NET"));   // the label once, not ".NET .NET 9.0"
        Assert.Matches(@"\n\.NET [0-9][0-9.]*\n", body);
        foreach (string personal in new[] { Environment.UserName, Environment.MachineName, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Path.GetTempPath() })
        {
            if (personal.Length >= 3) Assert.DoesNotContain(personal, url, StringComparison.OrdinalIgnoreCase);
            if (personal.Length >= 3) Assert.DoesNotContain(personal, body, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(":\\", body, StringComparison.Ordinal);
    }

    [Fact]
    public void A_version_with_odd_characters_stays_inside_the_body()
    {
        const string odd = "1 & 2 #x ?title=evil&body=y é ü 漢 %41 +";
        string url = ProblemReport.Url(ProblemReport.Body(odd, "0.1.0-alpha.1", "g&h", odd, odd));
        Assert.True(ProblemReport.IsAllowed(url));
        Dictionary<string, string> fields = Fields(url);
        Assert.Equal(["title", "body"], fields.Keys);
        Assert.Equal("Problem: ", fields["title"]);
        Assert.Contains("AMPLE " + odd + " (Stairway 0.1.0-alpha.1, commit unknown)", fields["body"], StringComparison.Ordinal);   // a commit that is not a sha is not written
        Assert.Contains("Windows " + odd + "\n", fields["body"], StringComparison.Ordinal);
        Assert.DoesNotContain("#", url, StringComparison.Ordinal);
        Assert.Equal(1, url.Count(c => c == '?'));
        Assert.Contains("commit 0123abc)", ProblemReport.Body("1", "0.1.0", "0123abc", "w", "n"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://github.com/ample-koda/ample/issues")]
    [InlineData("https://github.com/ample-koda/ample/issues/new")]
    [InlineData("http://github.com/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://evil.example/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://github.com.evil.example/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://gist.github.com/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://GITHUB.COM/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://github.com:8443/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://user@github.com/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://github.com@evil.example/ample-koda/ample/issues/new?title=a&body=b")]
    [InlineData("https://github.com/ample-koda/ample/x/../issues/new?title=a&body=b")]
    [InlineData("https://github.com/ample-koda/ample/issues%2Fnew?title=a&body=b")]
    [InlineData("https://github.com/ample-koda%2Fample/issues/new?title=a&body=b")]
    [InlineData("https://github.com/other/ample/issues/new?title=a&body=b")]
    [InlineData("https://github.com/ample-koda/ample/issues/new/?title=a&body=b")]
    [InlineData("https://github.com/ample-koda/ample/issues/new?title=a&body=b&labels=x")]
    [InlineData("https://github.com/ample-koda/ample/issues/new?title=a&title=b")]
    [InlineData("https://github.com/ample-koda/ample/issues/new?title=a&body=b#x")]
    [InlineData("https://github.com/ample-koda/ample/issues/new?title=a b&body=b")]
    [InlineData("https://github.com/ample-koda/ample/issues/new?assignees=x")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("calc")]
    public void Any_other_address_is_refused_by_the_site_path(string? url)
    {
        bool launched = false;
        Assert.False(HelpAnchors.OpenSite(url, _ => launched = true));
        Assert.False(launched);
    }

    private static Dictionary<string, string> Fields(string url) =>
        url[(url.IndexOf('?', StringComparison.Ordinal) + 1)..].Split('&').Select(p => p.Split('=', 2))
            .ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]), StringComparer.Ordinal);

    [Fact]
    public void A_help_file_address_still_opens_through_the_file_path()
    {
        string file = new Uri(Path.Combine(Path.GetTempPath(), "help.html")).AbsoluteUri + "#amp1234";
        List<string> opened = [];
        Assert.True(HelpAnchors.OpenUrl(file, u => { opened.Add(u); return true; }));
        Assert.Equal([file], opened);
        Assert.False(HelpAnchors.OpenSite(file, _ => true));
    }
}
