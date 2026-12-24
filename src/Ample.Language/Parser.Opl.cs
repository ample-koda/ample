using System.Globalization;

namespace Ample.Language;

/// <content>The static checks of an opl block (AMP7134). What needs its instrument file is checked by the engine (BlockPreflight).</content>
public static partial class Parser
{
    private sealed partial class Run
    {
        private void CheckOpl(BlockNode b)
        {
            static string Plain(Parameter? p) => p is null ? string.Empty : Comments.WithoutTrailing(p.Value).Trim().Trim('"').Trim();
            Parameter? file = b.Parameters.LastOrDefault(p => p.Name == "file"), preset = b.Parameters.LastOrDefault(p => p.Name == "preset");
            string path = Plain(file);
            SectionNode? operators = b.Sections.FirstOrDefault(s => s.Kind == "op");
            if (path.Length > 0 && operators is not null)
            {
                Add(operators.Line, "AMP7134", Severity.Error, $"\"{b.Name}\" gets its operators twice: from the file and from op {operators.Label}.",
                    new Opts { Needle = "op", From = operators.Column, Hint = "Take out the file line, or the op sections.", Related = new Related(file!.Line + 1, "the file") });
            }
            else if (path.Length > 0 && Plain(preset) is not ("" or "none"))
            {
                Add(preset!.Line, "AMP7134", Severity.Error, $"\"{b.Name}\" gets its sound twice: from the file and from the preset.",
                    new Opts { Needle = "preset", Hint = "Take out one of the two lines.", Related = new Related(file!.Line + 1, "the file") });
            }

            foreach (SectionNode section in b.Sections)
            {
                foreach ((Parameter option, SectionOption o) in OptionsOf(b, section))
                {
                    if (o.Kind != "number") continue;
                    string text = Plain(option);
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)) continue;   // text that is no number has its own message
                    if (value >= o.Min && value <= o.Max && value == Math.Floor(value)) continue;
                    string range = FormattableString.Invariant($"{option.Name} {text}: the chip takes a whole number from {o.Min} to {o.Max}.");
                    Add(option.Line, "AMP1125", Severity.Error, "This section cannot be read: " + range,
                        new Opts { Needle = option.Name, Hint = "Use a whole number inside the range." });
                }

                if (section.Kind == "op" && section.Label is not ("1" or "2" or "3" or "4"))
                {
                    Add(section.Line, "AMP1125", Severity.Error, $"This section cannot be read: the chip has op 1 to op 4, not op {section.Label}.",
                        new Opts { Needle = "op", From = section.Column });
                }
            }

            SectionNode? extra = b.Sections.FirstOrDefault(s => s.Kind == "op" && s.Label is ("3" or "4"));
            string connection = Plain(b.Sections.FirstOrDefault(s => s.Kind == "voice")?.Parameters.LastOrDefault(p => p.Name == "connection"));
            bool four = connection.Length > 0 ? connection.StartsWith("4op-", StringComparison.Ordinal) : Plain(preset) == "wide-organ";
            if (extra is not null && path.Length == 0 && !four)
            {
                Add(extra.Line, "AMP7134", Severity.Error, $"op {extra.Label} plays only in a connection with four operators.",
                    new Opts { Needle = "op", From = extra.Column, Hint = "Write voice { connection 4op-fm-fm } (or 4op-am-fm, 4op-fm-am, 4op-am-am), or take the section out." });
            }
        }
    }
}
