using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

public sealed class PluginRulesTests : IDisposable
{
    private const string Vst3 = "vst3.surge-synth-team.surge-xt";
    private const string Clap = "clap.surge-synth-team.surge-xt";
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-rules-" + Guid.NewGuid().ToString("N"));

    public PluginRulesTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private static PluginRuleEntry Entry(string match, string? check = null, string? notice = null, string? text = null) =>
        new() { Match = [match], Check = check, Notice = notice, Text = text };

    [Theory]
    [InlineData("*.surge-synth-team.surge-xt", Vst3, true)]
    [InlineData("*.surge-synth-team.surge-xt", Clap, true)]
    [InlineData("*.surge-synth-team.surge-xt", "vst3.surge-synth-team.surge-xt-fx", false)]
    [InlineData("*.surge-synth-team.surge-xt", "vst3.other.surge-xt", false)]
    [InlineData("*.surge-synth-team.surge-xt", "VST3.Surge-Synth-Team.Surge-XT", true)]
    [InlineData("vst3.*", Clap, false)]
    [InlineData("vst3.surge-synth-team.surge-xt", Vst3, true)]
    public void A_pattern_fits_the_id_in_any_format_and_only_that_plugin(string pattern, string id, bool fits) =>
        Assert.Equal(fits, PluginRules.Matches(pattern, id));

    [Fact]
    public void The_built_in_list_has_Surge_XT_with_the_eight_settings_and_no_other_plugin()
    {
        PluginRule surge = PluginRules.Effective(Vst3, [], PluginRules.BuiltIn);
        Assert.StartsWith("Surge XT starts notes on a random phase", surge.Text, StringComparison.Ordinal);
        Assert.Equal(8, surge.Settings.Count);
        Assert.Contains(surge.Settings, s => s is { Name: "A Osc Drift", Value: 0 });
        Assert.Equal(surge.Text, PluginRules.Effective(Clap, [], PluginRules.BuiltIn).Text);
        Assert.Equal(PluginRule.Default, PluginRules.Effective("vst3.delay-lama.delay-lama", [], PluginRules.BuiltIn));
    }

    [Fact]
    public void Project_entry_beats_built_in_entry_beats_defaults_per_field()
    {
        PluginRuleEntry[] builtIn = [Entry("*.x.y", "off", "show", "built-in text")];
        Assert.Equal(new PluginRule("off", "show", "built-in text", []), PluginRules.Effective("vst3.x.y", [], builtIn));
        PluginRuleEntry[] project = [Entry("vst3.x.y", notice: "hide")];
        PluginRule mixed = PluginRules.Effective("vst3.x.y", project, builtIn);
        Assert.Equal("off", mixed.Check);
        Assert.Equal("hide", mixed.Notice);
        Assert.Equal("built-in text", mixed.Text);
        Assert.Equal("auto", PluginRules.Effective("vst3.x.y", [Entry("*.x.y", "auto")], builtIn).Check);
        Assert.Equal(PluginRule.Default, PluginRules.Effective("vst3.a.b", project, builtIn));
        // a word that is not known counts as not set
        Assert.Equal("show", PluginRules.Effective("vst3.x.y", [Entry("*.x.y", notice: "mute")], []).Notice);
    }

    [Fact]
    public void The_list_notice_shows_without_a_result_and_the_check_result_wins()
    {
        PluginRule rule = PluginRules.Effective(Vst3, [], PluginRules.BuiltIn);
        Assert.Equal(rule.Text, PluginRules.Notice(rule, null));
        Assert.Null(PluginRules.Notice(rule, new ReproResult("a", true, 10, "equal")));
        Assert.Equal(PluginRules.NotReproducible, PluginRules.Notice(rule, new ReproResult("a", false, 10, "differ")));
        PluginRule other = PluginRule.Default;
        Assert.Null(PluginRules.Notice(other, null));
        Assert.Equal(PluginRules.NotReproducible, PluginRules.Notice(other, new ReproResult("a", false, 10, "differ")));
    }

    [Fact]
    public void Notice_hide_silences_both_the_list_text_and_the_check_notice()
    {
        PluginRule hidden = PluginRules.Effective(Vst3, [Entry(Vst3, notice: "hide")], PluginRules.BuiltIn);
        Assert.Null(PluginRules.Notice(hidden, null));
        Assert.Null(PluginRules.Notice(hidden, new ReproResult("a", false, 10, "differ")));
    }

    [Fact]
    public void The_actions_write_the_project_list_and_a_removal_takes_the_entry_out()
    {
        Assert.True(PluginRules.SetProject(root, Vst3, null, "hide", "Surge XT"));
        Assert.True(PluginRules.SetProject(root, Vst3, "off", null));
        IReadOnlyList<PluginRuleEntry> list = PluginRules.ReadProject(root);
        PluginRuleEntry only = Assert.Single(list);
        Assert.Equal("off", only.Check);
        Assert.Equal("hide", only.Notice);
        PluginRule rule = PluginRules.For(Vst3, root);
        Assert.Equal(("off", "hide"), (rule.Check, rule.Notice));
        Assert.Equal(PluginRule.Default.Check, PluginRules.For(Clap, root).Check == "off" ? "off" : "auto");
        Assert.False(PluginRules.SetProject(root, "*.x.y", "off", null));
        Assert.False(PluginRules.SetProject(root, Vst3, "never", null));
        Assert.True(PluginRules.RemoveProject(root, Vst3));
        Assert.Empty(PluginRules.ReadProject(root));
        Assert.False(PluginRules.RemoveProject(root, Vst3));
        Assert.Equal("auto", PluginRules.For(Vst3, root).Check);
    }

    [Fact]
    public void Broken_list_text_gives_no_entries()
    {
        Assert.Empty(PluginRules.Parse("{ not json"));
        Assert.Empty(PluginRules.Parse(null));
    }

    private static IReadOnlyList<(string Role, byte[] Data)> Audio(params byte[] data) => [("audio", data)];

    [Fact]
    public void Compare_finds_equal_and_different_renders()
    {
        Assert.True(ReproCheck.Compare(Audio(1, 2, 3), Audio(1, 2, 3)).Equal);
        (bool equal, _, string text) = ReproCheck.Compare(Audio(1, 2, 3), Audio(1, 9, 3));
        Assert.False(equal);
        Assert.Contains("first difference at byte 1", text, StringComparison.Ordinal);
        Assert.False(ReproCheck.Compare(Audio(1), []).Equal);
    }

    [Fact]
    public async Task Equal_renders_show_nothing_and_are_not_tested_again_for_the_same_identity()
    {
        int renders = 0;
        List<string> lines = [];
        void Take(string r, string b, string line) => lines.Add(line);
        ReproCheck.Logged += Take;
        try
        {
            Task<IReadOnlyList<(string Role, byte[] Data)>> Again(CancellationToken t) { renders++; return Task.FromResult(Audio(1, 2, 3)); }
            PluginRule rule = PluginRule.Default;
            Assert.True(ReproCheck.Needed(rule, root, "lead", "id1"));
            ReproResult? result = await ReproCheck.RunAsync(root, "lead", "Fake", "id1", Audio(1, 2, 3), Again, CancellationToken.None);
            Assert.True(result!.Equal);
            Assert.Null(PluginRules.Notice(rule, ReproCheck.Read(root, "lead")));
            Assert.False(ReproCheck.Needed(rule, root, "lead", "id1"));
            Assert.Equal(1, renders);
            Assert.Contains(lines, l => l.Contains("equal", StringComparison.Ordinal) && l.Contains("3 bytes", StringComparison.Ordinal));
        }
        finally
        {
            ReproCheck.Logged -= Take;
        }
    }

    [Fact]
    public async Task A_new_identity_is_tested_again_and_different_renders_give_the_notice()
    {
        PluginRule rule = PluginRule.Default;
        await ReproCheck.RunAsync(root, "lead", "Fake", "id1", Audio(1), _ => Task.FromResult(Audio(1)), CancellationToken.None);
        Assert.True(ReproCheck.Needed(rule, root, "lead", "id2"));
        await ReproCheck.RunAsync(root, "lead", "Fake", "id2", Audio(1), _ => Task.FromResult(Audio(2)), CancellationToken.None);
        Assert.Equal(PluginRules.NotReproducible, PluginRules.Notice(rule, ReproCheck.Read(root, "lead")));
        Assert.False(ReproCheck.Needed(rule, root, "lead", "id2"));
        // the result is per block
        Assert.Null(ReproCheck.Read(root, "pad"));
    }

    [Fact]
    public async Task Check_off_means_no_second_render_and_a_cancelled_run_keeps_nothing()
    {
        PluginRule off = PluginRules.Effective(Vst3, [Entry(Vst3, "off")], PluginRules.BuiltIn);
        Assert.False(ReproCheck.Needed(off, root, "lead", "id1"));
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        Assert.Null(await ReproCheck.RunAsync(root, "lead", "Fake", "id1", Audio(1), t => { t.ThrowIfCancellationRequested(); return Task.FromResult(Audio(1)); }, cancelled.Token));
        Assert.Null(ReproCheck.Read(root, "lead"));
        Assert.True(ReproCheck.Needed(PluginRule.Default, root, "lead", "id1"));
    }

    [Fact]
    public async Task A_second_render_that_fails_is_tried_twice_and_is_not_called_a_difference()
    {
        PluginRule rule = PluginRule.Default;
        List<string> lines = [];
        void Take(string r, string b, string line) => lines.Add(line);
        ReproCheck.Logged += Take;
        try
        {
            static Task<IReadOnlyList<(string Role, byte[] Data)>> Fails(CancellationToken t) => throw new IOException("the pipe is gone.");
            for (int i = 1; i <= 2; i++)
            {
                Assert.True(ReproCheck.Needed(rule, root, "lead", "id1"));
                Assert.Equal(i, (await ReproCheck.RunAsync(root, "lead", "Fake", "id1", Audio(1), Fails, CancellationToken.None))!.Failed);
            }

            Assert.False(ReproCheck.Needed(rule, root, "lead", "id1"));
            Assert.Null(PluginRules.Notice(rule, ReproCheck.Read(root, "lead")));
            Assert.True(ReproCheck.Needed(rule, root, "lead", "id2"));
            Assert.Equal(
                ["lead (Fake): not checked, the second render failed: the pipe is gone. It is tried again at the next build.",
                    "lead (Fake): not checked, the second render failed: the pipe is gone. It is tried again when the block changes."],
                lines.Where(l => l.Contains("not checked", StringComparison.Ordinal)));
        }
        finally
        {
            ReproCheck.Logged -= Take;
        }
    }

    [Fact]
    public void The_identity_changes_with_every_part()
    {
        byte[] a = [1], b = [2];
        string same = ReproCheck.IdentityOf([a, b]);
        Assert.Equal(same, ReproCheck.IdentityOf([a, b]));
        Assert.NotEqual(same, ReproCheck.IdentityOf([a, [3]]));
        Assert.NotEqual(same, ReproCheck.IdentityOf([b, a]));
        Assert.NotEqual(ReproCheck.IdentityOf([[1, 2], []]), ReproCheck.IdentityOf([[1], [2]]));
    }
}
