using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The step to ample 4 for a <c>fail</c> that a <c>try</c> catches in the process of an audio component: a <c>fail</c> is not caught from ample 4 (<see cref="AmpleVersions.FailUncaughtFrom"/>),
/// so such a statement is written as <c>require false, ...</c>, which a <c>catch</c> still handles and which says the same message. Found with the warning AMP6023 of the old reading.
/// A <c>fail</c> that is caught but is not a statement of its own on that line (inside a nested component, or after a <c>;</c>) cannot be rewritten here: the migration says where.
/// </summary>
public static partial class FailMigration
{
    private const double CheckTempo = 120;

    [GeneratedRegex(@"^(\s*)fail(\s*\()?(\s+)?", RegexOptions.None, 1000)]
    private static partial Regex Statement();

    private static string CatchName(string head) => head.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "e";

    // every fail written inside the body of a try, wherever the defaults would run it;
    // a catch that reads the code of the error is refused, because a require has another code (AMP6005)
    private static void ScanText(ComponentDefinition def, SortedSet<int> found)
    {
        string body = string.Join('\n', def.ProcessBody);
        if (NotePipeline.ReadAudioProcess(body) is not { } statements)
        {
            // a process that the reader cannot read is not scanned: with a try in it nothing can be promised, so the migration stops
            if (Regex.IsMatch(body, @"\btry\b", RegexOptions.None, TimeSpan.FromSeconds(1)))
            {
                throw new InvalidOperationException($"Not migrated: the process of {def.Name} cannot be read, so a fail in its try cannot be found. Fix the process first, then migrate.");
            }

            return;
        }

        List<(string Kind, string Name)> open = [];
        foreach (NotePipeline.AudioStatement s in statements)
        {
            int line = def.ProcessLine + 1 + s.BodyLine;
            switch (s.Kind)
            {
                case "if" or "try": open.Add((s.Kind, string.Empty)); break;
                case "catch" or "finally" when open.Count > 0: open[^1] = (s.Kind, s.Kind == "catch" ? CatchName(s.Text) : string.Empty); break;
                case "end" when open.Count > 0: open.RemoveAt(open.Count - 1); break;
                case "fail" when open.Any(o => o.Kind == "try"): found.Add(line); break;
                case "other" when open.Count > 0:
                    // a block or statement the scan does not walk into (the inside of it could hold a fail)
                    throw new InvalidOperationException(
                        $"Not migrated: line {line + 1} of {def.Name} is inside a try or an if and is not read by the migration; "
                        + "a fail in it cannot be found. Fix it first, then migrate.");
            }

            foreach ((string kind, string name) in open.Where(o => o.Kind == "catch"))
            {
                if (Regex.IsMatch(s.Text, @"(?<![\w.])" + Regex.Escape(name) + @"\.code\b", RegexOptions.None, TimeSpan.FromSeconds(1)))
                {
                    throw new InvalidOperationException(
                        $"Not migrated: the catch on line {line + 1} of {def.Name} reads {name}.code; "
                        + "a require has the code AMP6005 where a fail has AMP6002. Change that line, then migrate.");
                }
            }
        }
    }

    /// <summary>Writes every <c>fail</c> that an audio process catches as a <c>require</c>; the text is returned as it is when there is none.</summary>
    /// <param name="text">The text of a component file or of a song, at the version it states.</param>
    /// <param name="spec">The language data.</param>
    /// <returns>The text.</returns>
    /// <exception cref="InvalidOperationException">A caught <c>fail</c> that cannot be written as a <c>require</c>; the message says where.</exception>
    public static string Rewrite(string text, SpecData spec)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(spec);
        string[] lines = text.Split('\n');
        ComponentFile file = ComponentFileMigration.Read(lines);
        SortedSet<int> found = [];
        foreach (ComponentDefinition def in file.Definitions.Where(d => d.IsAudio && d.ProcessLine >= 0))
        {
            ScanText(def, found);
            Dictionary<string, string> values = new(StringComparer.Ordinal);
            foreach (ComponentProperty p in def.Properties)
            {
                string value = p.Default?.Trim() ?? string.Empty;
                values[p.Name] = value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
            }

            AudioGraph graph = AudioGraphBuilder.Build(def, spec, values, CheckTempo, file.Definitions);
            foreach (ComponentIssue issue in graph.Issues.Where(i => i.Code == "AMP6023"))
            {
                if (issue.Line < 0 || issue.Line >= lines.Length || !Statement().IsMatch(lines[issue.Line]))
                {
                    throw new InvalidOperationException(
                        $"Not migrated: a fail that a try catches in {def.Name} (line {issue.Line + 1}) is not a statement of its own; "
                        + $"from ample {AmpleVersions.FailUncaughtFrom} a fail is not caught. Write require instead of fail there (in a nested component too), then migrate.");
                }

                found.Add(issue.Line);
            }
        }

        foreach (int line in found.Where(l => l < 0 || l >= lines.Length || !Statement().IsMatch(lines[l])))
        {
            throw new InvalidOperationException($"Not migrated: a fail that a try catches on line {line + 1} is not a statement of its own; write require instead of fail there, then migrate.");
        }

        if (found.Count == 0) return text;
        foreach (int line in found)
        {
            Match m = Statement().Match(lines[line]);
            string rest = lines[line][m.Length..];
            lines[line] = m.Groups[2].Success ? m.Groups[1].Value + "require(false, " + rest : m.Groups[1].Value + "require false, " + rest;
        }

        return string.Join('\n', lines);
    }
}
