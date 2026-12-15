using System.Text.RegularExpressions;

namespace Ample.Language;

public static partial class Parser
{
    private sealed partial class Run
    {
        // where each parameter of a song ui line was written, to say so when the plugin has no such parameter
        private readonly Dictionary<(string Id, string Name), int> parameterUiLines = [];

        // ui "plugin.id" { decay fader alt; feedback knob color cyan }: how a song shows the parameters of a plugin
        partial void ExtraLine(int i, string line, ref bool handled)
        {
            Match m = UiLine().Match(line);
            if (!m.Success) return;
            handled = true;
            string id = m.Groups[1].Value;
            Dictionary<string, string> found = parameterUi.TryGetValue(id, out IReadOnlyDictionary<string, string>? had) ? new(had) : [];
            foreach (string part in PluginUi.SplitLines(m.Groups[2].Value))
            {
                string text = part.Trim();
                if (text.Length == 0) continue;
                int space = text.IndexOfAny([' ', '\t']);
                string name = space < 0 ? text : text[..space];
                string words = space < 0 ? string.Empty : text[(space + 1)..].Trim();
                PluginUi.Parse(words, out string? problem);
                if (problem is not null)
                {
                    Add(i, "AMP5005", Severity.Warning, $"{name}: '{problem}' is not understood in the ui line of {id}; the line is ignored.", new Opts());
                    continue;
                }

                found[name] = words;
                parameterUiLines[(id, name)] = i;
            }

            parameterUi[id] = found;
        }

        [GeneratedRegex("^ui\\s+\"([^\"]+)\"\\s*\\{(.*)\\}$")]
        private static partial Regex UiLine();
    }
}
