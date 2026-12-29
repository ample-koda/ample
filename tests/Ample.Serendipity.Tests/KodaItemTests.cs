using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The things Koda looks at follow the web Studio (<c>web/lib/koda-context.mjs</c>): the same name in the bubble, the same sentence in the question, and several
/// things together are all named. A piece of code is exactly its characters. Pure: no window.
/// </summary>
public sealed class KodaItemTests
{
    private static readonly string Web = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "web", "lib", "koda-context.mjs"));

    private static void InWeb(string text) => Assert.Contains(text, Web, StringComparison.Ordinal);

    [Fact]
    public void A_thing_is_said_with_the_sentence_of_the_web()
    {
        InWeb("`The user is looking at the block ${subject.block} (a ${subject.type}).`");
        Assert.Equal("The user is looking at the block bass (a synth).", KodaItems.Block("bass", "synth").Says);
        InWeb("`The user is looking at the field ${subject.param} (now: ${subject.value || 'empty'}) of the block ${subject.block} (a ${subject.type}).`");
        Assert.Equal("The user is looking at the field gain (now: -3 dB) of the block bass (a synth).", KodaItems.Field("bass", "synth", "gain", "-3 dB").Says);
        Assert.Equal("The user is looking at the field gain (now: empty) of the block bass (a synth).", KodaItems.Field("bass", "synth", "gain", string.Empty).Says);
        InWeb("`The user is looking at the group ${subject.title}, a box around ${subject.count} block${subject.count === 1 ? '' : 's'}: ");
        Assert.Equal(
            "The user is looking at the group Drums, a box around 2 blocks: kick (a drums), hat (a sampler).",
            KodaItems.Group("g1", "Drums", [("kick", "drums"), ("hat", "sampler")]).Says);
        InWeb("`The user is looking at the block type ${subject.title} (${subject.type}) in the block library.`");
        Assert.Equal("The user is looking at the block type Reverb (reverb) in the block library.", KodaItems.Type("reverb", "Reverb").Says);
        InWeb("`The user is looking at the ${subject.isDir ? 'folder' : 'file'} ${subject.path} of the project.`");
        Assert.Equal("The user is looking at the folder samples/kicks of the project.", KodaItems.File("samples/kicks", folder: true).Says);
        InWeb("`The user is looking at the tab ${subject.path}: a file that is open in the studio's tab row.");
        Assert.StartsWith("The user is looking at the tab songs/a.amplet: a file that is open in the studio's tab row.", KodaItems.Tab("songs/a.amplet").Says, StringComparison.Ordinal);
        InWeb("that is placed in the arrangement at bar ${subject.at} for ${subject.length} bars");
        Assert.StartsWith("The user is looking at the part of the block lead that is placed in the arrangement at bar 5 for 4 bars (verse).",
            KodaItems.Bar("lead", 5, 4, "verse").Says, StringComparison.Ordinal);
        InWeb("`The user is looking at the arrangement (the timeline of the song with the bars of every block)${subject.bar ? `, around bar ${subject.bar}` : ''}.`");
        Assert.Equal("The user is looking at the arrangement (the timeline of the song with the bars of every block), around bar 9.", KodaItems.Arrangement(9).Says);
        InWeb("`The user is looking at the ${subject.dir === 'in' ? 'input' : 'output'} port \"${subject.name}\"");
        Assert.Equal("The user is looking at the input port \"sidechain\" of the block comp; it carries audio.", KodaItems.Port("comp", output: false, "sidechain", "audio").Says);
        InWeb("`The user is looking at the ${subject.project ? 'project ' : ''}template \"${subject.name}\"${subject.say ? `: ${subject.say}` : ''}.`");
        Assert.Equal("The user is looking at the project template \"Pad\": a wide pad.", KodaItems.Template("Pad", "a wide pad", project: true).Says);
        InWeb(
            "`The user is looking at the whole song${subject.name ? ` ${subject.name}` : ''}${subject.path ? ` (file ${subject.path})` : ''}"
            + ": every block in it and how they work together, not one block.");
        Assert.StartsWith("The user is looking at the whole song demo (file songs/demo.amplet): every block in it", KodaItems.Song("demo", "songs/demo.amplet").Says, StringComparison.Ordinal);
    }

    [Fact]
    public void The_name_in_the_bubble_is_the_name_of_the_web()
    {
        InWeb("if (s.kind === 'field') return `${s.param} of ${s.block}`;");
        InWeb("if (s.kind === 'group') return `the group ${s.title}`;");
        InWeb("if (s.kind === 'bar') return `${s.block} at bar ${s.at}`;");
        InWeb("if (s.kind === 'type') return `the ${s.title} block`;");
        InWeb("return s.startLine === s.endLine ? `line ${s.startLine}` : `lines ${s.startLine} to ${s.endLine}`;");
        Assert.Equal("bass", KodaItems.Block("bass", "synth").Name);
        Assert.Equal("gain of bass", KodaItems.Field("bass", "synth", "gain", "1").Name);
        Assert.Equal("the group Drums", KodaItems.Group("g1", "Drums", []).Name);
        Assert.Equal("lead at bar 5", KodaItems.Bar("lead", 5, 4).Name);
        Assert.Equal("the Reverb block", KodaItems.Type("reverb", "Reverb").Name);
        Assert.Equal("kicks", KodaItems.File("samples/kicks", folder: true).Name);
        Assert.Equal("the tab a.amplet", KodaItems.Tab("songs/a.amplet").Name);
        Assert.Equal("the strip Lead of an input (the mixer of mix)", KodaItems.Part("the mixer", "the strip Lead", context: "an input", block: "mix").Name);
    }

    [Fact]
    public void Several_things_are_all_named_and_all_said()
    {
        InWeb("return s.items.length > 3 ? `${s.items.slice(0, 3).map(subjectName).join(', ')} and ${s.items.length - 3} more` : s.items.map(subjectName).join(' and ');");
        InWeb("`The user is looking at ${subject.items.length} things together, and the request is about how they relate:`");
        InWeb("subject.items.forEach((item, i) => lines.push(`${i + 1}. ${describe(item).join(' ')}`));");
        KodaItem[] five = [.. "abcde".Select(n => KodaItems.Block(n.ToString(), "synth"))];
        Assert.Equal("a and b", KodaItems.Name(five[..2]));
        Assert.Equal("a and b and c", KodaItems.Name(five[..3]));
        Assert.Equal("a, b, c and 2 more", KodaItems.Name(five));
        string said = KodaItems.Describe([five[0], KodaItems.Field("b", "reverb", "mix", "25"), KodaItems.Tab("x.amplet")]);
        string[] lines = said.Split('\n');
        Assert.Equal("The user is looking at 3 things together, and the request is about how they relate:", lines[0]);
        Assert.Equal("1. The user is looking at the block a (a synth).", lines[1]);
        Assert.Equal("2. The user is looking at the field mix (now: 25) of the block b (a reverb).", lines[2]);
        Assert.StartsWith("3. The user is looking at the tab x.amplet", lines[3], StringComparison.Ordinal);
        Assert.Equal("The user is looking at the block a (a synth).", KodaItems.Describe([five[0]]));
        Assert.Equal(string.Empty, KodaItems.Describe([]));
    }

    [Fact]
    public void A_piece_of_code_is_exactly_its_characters_and_never_the_first_text_that_looks_like_it()
    {
        const string Song = "reverb a {\n  mix 25\n}\n\nreverb b {\n  mix 25\n}\n";
        int second = Song.LastIndexOf("  mix 25", StringComparison.Ordinal);
        KodaItem item = KodaItems.Code("song.amplet", Song, second, second + 8, "b");
        Assert.Equal(("line 6", second, second + 8, "  mix 25", "b"), (item.Name, item.From, item.To, item.Text, item.Block));
        Assert.Equal("The user selected line 6, inside the block b:", item.Says);
        Assert.EndsWith("inside the block b:\n  mix 25", KodaItems.Describe([item]), StringComparison.Ordinal);
        int first = Song.IndexOf("  mix 25", StringComparison.Ordinal);
        Assert.NotEqual(item.Key, KodaItems.Code("song.amplet", Song, first, first + 8, "a").Key);   // the same text in another place is another thing
        Assert.Equal("lines 1 to 3", KodaItems.Code("song.amplet", Song, 0, Song.IndexOf("}\n", StringComparison.Ordinal) + 2).Name);   // a selection that ends after a line break stops on that line
        Assert.Equal("line 2", KodaItems.Code("song.amplet", Song, first, first + 8).Name);
        Assert.Equal(2001, KodaItems.Code("big", new string('x', 9000), 0, 9000).Text.Length);   // a big selection goes along in part, as on the web
    }

    [Fact]
    public void A_thing_is_never_there_twice_and_a_new_look_without_shift_starts_again()
    {
        KodaItem a = KodaItems.Block("a", "synth"), b = KodaItems.Block("b", "synth");
        IReadOnlyList<KodaItem> now = KodaItems.With([], a, add: false);
        now = KodaItems.With(now, b, add: true);
        Assert.Equal(["a", "b"], now.Select(i => i.Name));
        Assert.Same(now, KodaItems.With(now, KodaItems.Block("a", "synth"), add: true));
        Assert.Equal(["b"], KodaItems.With(now, b, add: false).Select(i => i.Name));
        Assert.Equal(["b"], KodaItems.Without(now, a.Key).Select(i => i.Name));
        for (int i = 0; i < 20; i++) now = KodaItems.With(now, KodaItems.Block("n" + i, "synth"), add: true);
        Assert.Equal(KodaItems.Most, now.Count);
        Assert.NotEqual(KodaItems.Part("the mixer", "the strip Lead", id: "1").Key, KodaItems.Part("the mixer", "the strip Lead", id: "2").Key);
        Assert.NotEqual(KodaItems.Port("a", true, "audio").Key, KodaItems.Port("a", false, "audio").Key);
    }

    [Fact]
    public void Selected_text_in_the_Source_view_wins_from_a_block_that_is_still_chosen_on_the_board()
    {
        Assert.Null(KodaItems.Chosen(sourceInFront: true, boardInFront: false, selected: 12, ["bass"], "bass"));   // the text
        Assert.Equal(["bass"], KodaItems.Chosen(sourceInFront: true, boardInFront: false, selected: 0, ["bass"], "bass"));
        Assert.Equal(["bass", "lead", "pad"], KodaItems.Chosen(sourceInFront: false, boardInFront: true, selected: 12, ["bass", "lead", "pad"], "bass"));   // all of them
        Assert.Empty(KodaItems.Chosen(sourceInFront: false, boardInFront: true, selected: 0, [], null)!);
    }

    [Theory]
    [InlineData("Tempo", true)]
    [InlineData("Song key", true)]
    [InlineData("Password", false)]
    [InlineData("Access token of the server", false)]
    [InlineData("API key", false)]
    public void The_value_of_a_box_that_holds_a_secret_never_goes_into_a_question(string name, bool told) => Assert.Equal(told, KodaItems.MayTellValue(name));
}
