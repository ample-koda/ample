namespace Ample.Language.Tests;

public sealed class SettingsCompletionTests
{
    private static readonly SettingHint[] Hints =
    [
        new("acestep.backend", "How the sound is made.", ["server", "cli"], "server"),
        new("acestep.synthModel", "Which model.", ["turbo", "sft"], "default")
        {
            Text = "Which model. The turbo model is the fastest.",
            OptionTexts = new Dictionary<string, string> { ["turbo"] = "Fast, eight steps." },
        },
        new("acestep.endpoint", "The server address.", [], "http://127.0.0.1:8085"),
    ];

    // the language's own settings of live play come after the plugins'
    private static readonly string[] Pulse = ["pulse.mode", "pulse.reverb", "pulse.come-in", "pulse.lead", "pulse.tail", "pulse.buffer", "pulse.parallel", "pulse.keep"];

    private static string[] Labels(string line)
    {
        string text = "composition \"demo\" { ample 1  tempo 120 }\n" + line;
        return [.. Queries.CompletionAt(Parser.Parse(text, Corpus.Spec), Corpus.Spec, 2, line.Length + 1, Hints).Select(c => c.Label)];
    }

    [Fact]
    public void A_settings_line_proposes_the_names_that_are_not_stated_yet()
    {
        Assert.Equal(["acestep.backend", "acestep.synthModel", "acestep.endpoint", .. Pulse], Labels("settings { "));
        Assert.Equal(["acestep.synthModel", "acestep.endpoint", .. Pulse], Labels("settings { acestep.backend server "));
    }

    [Fact]
    public void After_a_name_the_values_of_that_setting_are_proposed()
    {
        Assert.Equal(["turbo", "sft"], Labels("settings { acestep.synthModel "));
        Assert.Equal(["server", "cli"], Labels("settings { acestep.backend "));
        Assert.Empty(Labels("settings { acestep.endpoint "));
        Assert.Empty(Labels("settings { nope.thing "));
    }

    [Fact]
    public void The_settings_word_is_proposed_at_the_top_and_a_brace_after_it()
    {
        Assert.Contains("settings", Labels(""));
        Assert.Equal(["{ "], Labels("settings "));
    }

    [Fact]
    public void A_quoted_value_with_a_space_keeps_the_name_and_value_pairs_in_step()
    {
        Assert.Equal(["acestep.synthModel", "acestep.endpoint", .. Pulse], Labels("settings { acestep.backend \"my file.gguf\" "));
        Assert.Equal(["turbo", "sft"], Labels("settings { acestep.endpoint \"a b\" acestep.synthModel "));
    }

    [Fact]
    public void Nothing_is_proposed_in_an_open_quote_or_after_the_closing_brace()
    {
        Assert.Empty(Labels("settings { acestep.endpoint \"a b"));
        Assert.Empty(Labels("settings { acestep.backend cli } "));
        Assert.Empty(Labels("settings { acestep.backend cli }"));
    }

    private static string? Hover(string line, string word, int into = 1)
    {
        string text = "composition \"demo\" { ample 1  tempo 120 }\n" + line;
        int col = line.IndexOf(word, StringComparison.Ordinal) + into;
        return Queries.HoverAt(Parser.Parse(text, Corpus.Spec), Corpus.Spec, 2, col, Hints);
    }

    private static string? CompositionHover(string word)
    {
        const string Line = "composition \"demo\" { ample 1  takes float  strict on  tempo 120 }";
        return Queries.HoverAt(Parser.Parse(Line + "\n", Corpus.Spec), Corpus.Spec, 1, Line.IndexOf(word, StringComparison.Ordinal) + 1);
    }

    [Fact]
    public void Hovering_a_plugin_setting_gives_its_whole_text_its_values_and_its_default()
    {
        string help = Hover("settings { acestep.synthModel sft }", "acestep.synthModel")!;
        Assert.Equal("`acestep.synthModel`\n\nWhich model. The turbo model is the fastest.\n\n- `turbo`: Fast, eight steps.\n- `sft`\n\nDefault: `default`.", help);
        Assert.Equal("`acestep.synthModel turbo`\n\nFast, eight steps.", Hover("settings { acestep.synthModel turbo }", "turbo"));
        Assert.Equal(help, Hover("settings { acestep.synthModel sft }", "sft"));   // a value without a text of its own: the setting's
        Assert.Equal("`acestep.backend`\n\nHow the sound is made.\n\n- `server`\n- `cli`\n\nDefault: `server`.", Hover("settings { acestep.backend cli }", "backend"));
        Assert.Null(Hover("settings { nope.thing 3 }", "nope.thing"));
    }

    [Fact]
    public void Hovering_a_setting_finds_its_value_after_a_quoted_value_with_a_space()
    {
        Assert.Equal("`acestep.synthModel turbo`\n\nFast, eight steps.", Hover("settings { acestep.endpoint \"a b\" acestep.synthModel turbo }", "turbo"));
        Assert.StartsWith("`acestep.endpoint`", Hover("settings { acestep.endpoint \"a b\" acestep.synthModel turbo }", "\"a b\"", 2), StringComparison.Ordinal);
    }

    [Fact]
    public void Hovering_a_pulse_setting_or_its_value_still_says_what_it_does()
    {
        Assert.Equal(PulseOptions.Help("pulse.come-in"), Hover("settings { pulse.come-in fade }", "pulse.come-in"));
        Assert.Equal(PulseOptions.Help("pulse.come-in", "fade"), Hover("settings { pulse.come-in fade }", "fade"));
    }

    [Fact]
    public void Hovering_a_setting_of_the_composition_line_says_what_it_and_its_value_do()
    {
        Assert.Equal("`takes float`\n\n32-bit float takes between blocks (needs ample 2)", CompositionHover("float"));
        Assert.Equal("`strict on`\n\nEvery warning counts as an error", CompositionHover("on  tempo"));
        Assert.StartsWith("`strict`\n\nstrict on: every warning counts as an error", CompositionHover("strict"), StringComparison.Ordinal);
        Assert.Contains("- `off`: Warnings stay warnings", CompositionHover("strict"), StringComparison.Ordinal);
        Assert.Equal("`tempo`\n\nBeats per minute: tempo 120. A later tempo names its bar: tempo 140 at 17", CompositionHover("120"));   // a number: the setting's text
        Assert.StartsWith("`ample`\n\nThe AMPLE version", CompositionHover("ample"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_completion_of_a_value_gives_the_text_of_that_value()
    {
        string text = "composition \"demo\" { ample 1  tempo 120 }\nsettings { acestep.synthModel ";
        IReadOnlyList<CompletionItem> items = Queries.CompletionAt(Parser.Parse(text, Corpus.Spec), Corpus.Spec, 2, 32, Hints);
        Assert.Equal(["Fast, eight steps.", "Which model."], items.Select(i => i.Detail));
        string strict = "composition \"demo\" { ample 1  strict ";
        Assert.Equal(["on", "off"], Queries.CompletionAt(Parser.Parse(strict, Corpus.Spec), Corpus.Spec, 1, strict.Length + 1).Select(i => i.Label));
    }

    [Fact]
    public void The_words_of_a_pulse_setting_say_which_modes_use_it()
    {
        Assert.Contains("Used in jam mode.", PulseOptions.Help("reverb"), StringComparison.Ordinal);
        Assert.Contains("Used in dynamic and quick mode.", PulseOptions.Help("lead"), StringComparison.Ordinal);
        Assert.Contains("Used in exact, dynamic and quick mode.", PulseOptions.Help("keep"), StringComparison.Ordinal);
        Assert.DoesNotContain("Used in", PulseOptions.Help("mode"), StringComparison.Ordinal);
        Assert.All(PulseOptions.Settings.SelectMany(s => s.Modes), m => Assert.Null(PulseOptions.Problem("mode", m)));
        // the range stands once: in Unit (beside the field in the project settings, after the words in the hover), not again in the words
        foreach (PulseSetting setting in PulseOptions.Settings.Where(s => s.Unit is not null))
        {
            string unit = setting.Unit!;
            Assert.DoesNotContain(unit[(unit.IndexOf(", ", StringComparison.Ordinal) + 2)..], setting.Text, StringComparison.Ordinal);
        }

        Assert.Contains("Value: bars, 0 to 16.", PulseOptions.Help("lead"), StringComparison.Ordinal);
    }
}
