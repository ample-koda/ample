namespace Ample.Language;

/// <content>The static check of the voice options of synth and sampler (AMP7135).</content>
public static partial class Parser
{
    private sealed partial class Run
    {
        // mono and legato say themselves what a new note does to the one before it, so the options that say it too are refused next to them
        private void CheckVoiceRules(BlockNode b)
        {
            SectionNode? voice = b.Sections.LastOrDefault(s => s.Kind == "voice");
            if (voice is null) return;
            static string Plain(Parameter? p) => p is null ? string.Empty : Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();
            Parameter? mode = voice.Parameters.LastOrDefault(p => p.Name == "mode");
            if (Plain(mode) is not ("mono" or "legato")) return;
            Parameter? rule = voice.Parameters.LastOrDefault(p => p.Name == "new-note")
                ?? voice.Parameters.LastOrDefault(p => p.Name == "duplicate" && Plain(p) is not ("" or "off"));
            if (rule is null) return;
            Add(rule.Line, "AMP7135", Severity.Error, $"\"{b.Name}\" plays one note at a time (mode {Plain(mode)}), so {rule.Name} has nothing to say.",
                new Opts { Needle = rule.Name, Hint = $"Take out {rule.Name}, or the mode.", Related = new Related(mode!.Line + 1, "the mode") });
        }
    }
}
