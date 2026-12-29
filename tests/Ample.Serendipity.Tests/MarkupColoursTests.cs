using System.IO;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>Markup in the code writes the colours of the dark palette; it is read through the theme, or AMPLE Neon and AMPLE Metal get blue sliders and grey lists.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class MarkupColoursTests
{
    [Fact]
    public void Markup_with_colours_of_the_palette_is_read_in_the_theme()
    {
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        List<string> wrong = [];
        int seen = 0;
        foreach (string file in Directory.EnumerateFiles(folder, "*.cs"))
        {
            string text = File.ReadAllText(file);
            if (!text.Contains("XamlReader.Parse(", StringComparison.Ordinal) || !Regex.IsMatch(text, "[A-Za-z]=\"#[0-9A-Fa-f]{6}\"")) continue;
            seen++;
            if (Regex.IsMatch(text, @"XamlReader\.Parse\((?!StudioTheme\.InTheme\()")) wrong.Add(Path.GetFileName(file));
        }

        Assert.True(seen >= 4, $"{seen} files with markup");   // the check looks at something
        Assert.Empty(wrong);
    }

    [Fact]
    public void The_dark_theme_keeps_the_colours_and_neon_has_its_own() => WpfThread.Run(() =>
    {
        const string Markup = "<Border Background=\"#007ACC\" BorderBrush=\"Transparent\" />";
        Assert.Equal(Markup, StudioTheme.InTheme(Markup));
        using InTheme _ = new(StudioTheme.Neon);
        Assert.DoesNotContain("007ACC", StudioTheme.InTheme(Markup), StringComparison.Ordinal);
    });
}
