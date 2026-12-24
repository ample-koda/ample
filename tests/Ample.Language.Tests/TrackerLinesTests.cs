using Ample.Language.Highlighting;
using Ample.Tracker;

namespace Ample.Language.Tests;

/// <summary>
/// The colours of a module text in the lexer that all highlighters share, against what the tracker itself says of every word
/// (tools/tracker-colours.test.mjs does this for the web editor).
/// </summary>
public sealed class TrackerLinesTests
{
    // statements that the fixtures do not have
    private const string Rich = """
        tracker 1
        title "Rich"
        made-with "a" saved-with "b"
        origin "x.it" sha256=0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef bytes 1200
        format it   # the family
        profile impulse-tracker-2.14 +it-arpeggio -tempo-clamp
        speed 6  tempo 125
        tempo-mode modern  mix-levels compatible
        flags stereo linear-slides no-instruments
        message {
          | A line with { a brace and "a quote
        }
        channel 1 "Lead" pan 32 color #FF8000
        sample 1 "pluck" file "samples/pluck.wav" rate 44100 volume 64 loop 0..200 ping-pong
        instrument 1 "Synth" {
          plugin 1  midi channel 1
          map C-0..B-9 = 1
        }
        pattern 0 "A" rows 16 {   # rows without notes are left out
           0  1 C-5 01 v64 A06 | 2 ... .. .. #1F # end
           1  1 ===
           2  1 PC 02 005 500
        }
        sequence 1 "Main" { 0 + 0 - }
        plugin 1 "Test tone" {
          id 56737450 414D5054
          data { 00FF AbCd }
        }
        macros {
          sfx 0 "F0F080z"
        }
        chunk "ABCD" at end { QUJD RA== }
        """;

    public static IEnumerable<object[]> Texts() => "tiny turns subs two nna plug ext jump odd rings same seven rich".Split(' ').Select(name => new object[] { name });

    private static string Text(string name) => name == "rich" ? Rich.ReplaceLineEndings("\n") : Corpus.Normalize(Corpus.Read($"spec-tests/tracker-block/fixtures/{name}.ampletracker"));

    private static List<string> OfTracker(string text)
    {
        List<string> found = [];
        foreach (TrackerToken t in TrackerText.Tokens(text).Where(t => t.Kind != TrackerTokenKind.Unknown))
        {
            int start = t.Start == 0 ? 0 : text.LastIndexOf('\n', t.Start - 1) + 1;
            found.Add($"{1 + text.AsSpan(0, t.Start).Count('\n')}:{t.Start - start} {text.Substring(t.Start, t.Length).TrimEnd()} {KindOf(t.Kind)}");
        }

        return found;
    }

    private static HighlightKind KindOf(TrackerTokenKind kind) => kind switch
    {
        TrackerTokenKind.Keyword => HighlightKind.Keyword,
        TrackerTokenKind.Option => HighlightKind.Parameter,
        TrackerTokenKind.Text => HighlightKind.Text,
        TrackerTokenKind.Comment => HighlightKind.Comment,
        TrackerTokenKind.Note => HighlightKind.Type,
        TrackerTokenKind.Instrument => HighlightKind.Name,
        TrackerTokenKind.Volume => HighlightKind.Port,
        TrackerTokenKind.Effect => HighlightKind.Operator,
        TrackerTokenKind.Punctuation => HighlightKind.Punctuation,
        _ => HighlightKind.Number,
    };

    [Theory]
    [MemberData(nameof(Texts))]
    [Trait("Tracker", "H-07")]
    public void The_lexer_gives_every_word_the_colour_the_tracker_gives_it(string name)
    {
        string text = Text(name);
        HighlightState state = default;
        List<HighlightPiece> pieces = [];
        List<string> found = [];
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            state = AmpleHighlighter.TokenizeLine(lines[i], state, pieces);
            foreach (HighlightPiece p in pieces) found.Add($"{i + 1}:{p.Start} {lines[i].Substring(p.Start, p.Length).TrimEnd()} {p.Kind}");
        }

        Assert.Equal(OfTracker(text), found);
    }

    [Fact]
    [Trait("Tracker", "H-07")]
    public void In_a_song_only_the_lines_of_the_source_are_a_module()
    {
        string[] lines =
        [
            "composition \"t\" { ample 4  tempo 125 }",
            "tracker t at 1 for 4 {",
            "  source {",
            "    tracker 1",
            "    pattern 0 rows 4 {",
            "      0  1 C-5 01 v64",
            "    }",
            "  }",
            "  gain -3 dB",
            "}",
            "volume v {",
            "}",
        ];
        HighlightState state = default;
        List<HighlightPiece> pieces = [];
        List<string> kinds = [];
        List<bool> inside = [];
        foreach (string line in lines)
        {
            state = AmpleHighlighter.TokenizeLine(line, state, pieces);
            inside.Add(state.Tracker.Source > 0);
            kinds.Add(string.Join(' ', pieces.Select(p => p.Kind)));
        }

        Assert.Equal([3, 4, 5, 6, 7], inside.Select((open, i) => (open, Line: i + 1)).Where(x => x.open).Select(x => x.Line));   // behind these lines the module is open
        Assert.Equal("Number Number Type Name Port", kinds[5]);
        Assert.Equal("Punctuation", kinds[7]);
        Assert.Equal("Parameter Number Unit", kinds[8]);
        Assert.Equal("BlockType Name Punctuation", kinds[10]);
        Assert.Equal((0, 0), (state.Block, state.Depth));
    }
}
