namespace Ample.Language.Tests;

/// <summary>
/// An option that comes later is not a line in every new block by accident: whoever adds one chooses. The list of what a new block writes is kept by hand
/// (<c>new-block-lines.txt</c>), and an option that is neither in it nor marked <c>"unwritten"</c> in its template fails here.
/// </summary>
public sealed class NewBlockLinesTests
{
    private const string Bare = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n";

    private static readonly string[] Listed = [.. File.ReadAllLines(Path.Combine(Corpus.Root, "tests", "Ample.Language.Tests", "new-block-lines.txt"))
        .Where(l => l.Length > 0 && l[0] != '#')
        .Select(l => l.Split(':', 2))
        .SelectMany(l => l[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(name => l[0] + " " + name))];

    [Fact]
    public void An_option_with_a_default_is_in_the_list_of_what_a_new_block_writes_or_its_template_marks_it_unwritten()
    {
        string[] written = [.. Corpus.Spec.Templates.Values.SelectMany(t => t.NewLines.Select(p => t.Id + " " + p.Key))];
        Assert.True(written.Length > 700, $"{written.Length} lines");
        string[] unchosen = [.. written.Except(Listed)], gone = [.. Listed.Except(written)];
        Assert.True(
            unchosen.Length == 0,
            "Not chosen yet: " + string.Join(", ", unchosen) + ". Does the default only say what a block does without the line, or does it differ between ample versions? "
                + "Then write \"unwritten\": true at the option in spec/templates. Must every new block show it? Then add it to tests/Ample.Language.Tests/new-block-lines.txt.");
        Assert.True(gone.Length == 0, "In new-block-lines.txt, but a new block does not write it any more: " + string.Join(", ", gone));
    }

    [Fact]
    public void A_new_block_has_the_lines_of_the_list_and_no_option_that_is_marked_unwritten()
    {
        AmpleDocument song = Parser.Parse(Bare, Corpus.Spec);
        List<string> wrong = [];
        int marked = 0;
        foreach (TemplateSpec t in Corpus.Spec.Templates.Values)
        {
            string text = Edits.Apply(Bare, Edits.AddBlock(song, Corpus.Spec, t.Id, "zz").Edits);
            string[] lines = [.. text.Split('\n').Where(l => l.StartsWith("  ", StringComparison.Ordinal)).Select(l => t.Id + " " + l.Trim().Split(' ')[0])];
            string[] wanted = [.. Listed.Where(l => l.StartsWith(t.Id + " ", StringComparison.Ordinal))];
            if (!lines.Order(StringComparer.Ordinal).SequenceEqual(wanted.Order(StringComparer.Ordinal))) wrong.Add(t.Id + ": " + string.Join(", ", lines));
            foreach (TemplateParameterSpec p in t.ParameterSpecs.Values.Where(p => p.Unwritten))
            {
                marked++;
                if (p.Default.Length == 0) wrong.Add($"{t.Id} {p.Name}: marked unwritten, but it has no default, so it is never written");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(marked > 40, $"{marked} options are marked");
    }

    [Theory]
    [InlineData("delay", "curves", RoomCurves.Legacy)]
    [InlineData("distortion", "curves", RoomCurves.Legacy)]
    [InlineData("reverb", "curves", RoomCurves.Legacy)]
    [InlineData("sequencer", "meter", SequencerMeter.Legacy030)]
    [InlineData("plugin-effect", Vst3Host.Parameter, Vst3Host.Legacy)]
    [InlineData("plugin-instrument", Vst3Host.Parameter, Vst3Host.Legacy)]
    public void A_new_block_in_an_older_song_plays_the_reading_of_that_song(string type, string option, string older)
    {
        TemplateParameterSpec spec = Corpus.Spec.Templates[type].ParameterSpecs[option];
        Assert.True(spec.Unwritten);
        Assert.Contains(older, spec.Options!);
        foreach (int version in new[] { 3, 4 })
        {
            string bare = Bare.Replace("ample 4", "ample " + version.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            string text = Edits.Apply(bare, Edits.AddBlock(Parser.Parse(bare, Corpus.Spec), Corpus.Spec, type, "zz").Edits);
            text = text.Replace("zz {\n", "zz {\n  plugin \"vst3.maker.tone\"\n", StringComparison.Ordinal);
            BlockNode block = Parser.Parse(text, Corpus.Spec).Blocks.Single(b => b.Name == "zz");
            bool isNew = option switch
            {
                "curves" => RoomCurves.Follows(block, version),
                "meter" => SequencerMeter.FollowsSong(block, version),
                _ => !Vst3Host.IsLegacy(block, version),
            };
            Assert.Equal(version == 4, isNew);
        }
    }
}
