using Ample.Language;

namespace Ample.Server;

/// <summary>A block that a build left out because of an error in it.</summary>
/// <param name="Block">The block name.</param>
/// <param name="Code">The diagnostic code of the first error of the block.</param>
/// <param name="Message">What is wrong.</param>
/// <param name="Line">The 1-based line of that error.</param>
internal sealed record SkippedBlock(string Block, string Code, string Message, int Line);

/// <summary>
/// "A block with an error does not stop the build" (plan/editor-tabs.md, decision 8): a build of a song whose errors all sit in blocks leaves those blocks out (and the lines that read
/// from them) and builds the rest, saying loudly which blocks were skipped. A song whose text cannot be read into blocks (a graph-breaking error), or with an error that belongs to no
/// block (the composition line, a component that is not right), is still refused as before.
/// </summary>
internal static class BrokenBlocks
{
    /// <summary>Leaves the blocks with errors out of a song text, round after round (a block that read from a skipped one may become an error itself).</summary>
    /// <param name="text">The song text.</param>
    /// <param name="spec">The language data.</param>
    /// <param name="options">Gives the options of a parse, from the factory of the project: a block that breaks a limit of the project is broken too.</param>
    /// <param name="skipped">The blocks that were left out, in the order they were found.</param>
    /// <returns>The cleaned text, or null when the song cannot be built even without its broken blocks.</returns>
    internal static string? Skip(string text, SpecData spec, Func<string, ParseOptions> options, out IReadOnlyList<SkippedBlock> skipped)
    {
        List<SkippedBlock> found = [];
        skipped = found;
        // what is left out leaves its lines empty, so that every line of what is built, and of what a skipped block names, is a line of the song as it is written
        string current = text;
        for (int round = 0; round < 12; round++)
        {
            AmpleDocument document = Parser.Parse(current, spec, options(current));
            List<Diagnostic> errors = [.. document.Diagnostics.Where(d => d.Severity == Severity.Error)];
            if (errors.Count == 0) return current;
            if (DiagnosticKinds.GraphBroken(document)) return null;
            Dictionary<string, Diagnostic> broken = [];
            foreach (Diagnostic error in errors)
            {
                string? block = DiagnosticKinds.BlockOf(document, error);
                if (block is null) return null;   // an error of the song itself: nothing to leave out
                broken.TryAdd(block, error);
            }

            foreach ((string block, Diagnostic error) in broken) found.Add(new SkippedBlock(block, error.Code, error.Message, error.Line));
            current = Remove(current, document, [.. broken.Keys], found);
        }

        return null;
    }

    // Leaves the named blocks out, and in every other block the cables that read from them. A block of which such a cable cannot be taken out on its own goes as a whole, and is
    // named as skipped: nothing leaves a build without being said.
    internal static string Remove(string text, AmpleDocument document, HashSet<string> names, List<SkippedBlock> found)
    {
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        int version = AmpleVersions.Of(document.Project);
        for (bool more = true; more;)
        {
            more = false;
            foreach (BlockNode block in document.Blocks.Where(b => !names.Contains(b.Name)))
            {
                if (Cuts(lines, block, names, version) is not null || block.Froms.FirstOrDefault(f => names.Contains(f.Block)) is not { } cable) continue;
                SkippedBlock cause = found.First(s => s.Block == cable.Block);
                string message = $"It reads from \"{cable.Block}\", which is left out, and that cable cannot be taken out on its own.";
                found.Add(new SkippedBlock(block.Name, cause.Code, message, block.Line + 1));
                names.Add(block.Name);
                more = true;   // what reads from this one loses that cable too
            }
        }

        foreach (BlockNode block in document.Blocks)
        {
            if (names.Contains(block.Name))
            {
                for (int line = block.Line; line <= block.CloseLine && line < lines.Length; line++) lines[line] = string.Empty;
                continue;
            }

            foreach ((int line, string without) in Cuts(lines, block, names, version)!) lines[line] = without;
        }

        return string.Join('\n', lines);
    }

    // The lines of a block without its cables from the named blocks, or null when one of them cannot be told apart from the rest of its line. The statements of a line come from
    // the readers of the language (a block on one line, or the statements of a line), and its cables are, in order, the cables the parser read there: no reading of a name here.
    private static List<(int Line, string Without)>? Cuts(string[] lines, BlockNode block, HashSet<string> names, int version)
    {
        static bool Cable(Statement item) => item.Text.StartsWith("from", StringComparison.Ordinal) && (item.Text.Length == 4 || char.IsWhiteSpace(item.Text[4]));
        List<(int, string)> result = [];
        foreach (IGrouping<int, FromLine> onLine in block.Froms.GroupBy(f => f.Line))
        {
            if (!onLine.Any(f => names.Contains(f.Block))) continue;
            if (onLine.Key < 0 || onLine.Key >= lines.Length) return null;
            string line = lines[onLine.Key];
            IReadOnlyList<Statement> items;
            if (block.CloseLine == block.Line)
            {
                if (OneLineBlock.Read(line) is not { Problem: null } form) return null;
                items = form.Items;
            }
            else
            {
                if (onLine.Key <= block.Line || onLine.Key >= block.CloseLine) return null;
                items = Statements.Split(line, version);
            }

            List<FromLine> read = [.. onLine];
            if (items.Count(Cable) != read.Count || items.Any(i => i.Column < 0 || i.Column + i.Text.Length > line.Length)) return null;
            bool[] gone = new bool[line.Length];
            for (int i = 0, cable = 0; i < items.Count; i++)
            {
                if (!Cable(items[i]) || !names.Contains(read[cable++].Block)) continue;
                // up to the next statement; the last one of the line goes with what parts it from the one before
                int from = i + 1 < items.Count || i == 0 ? items[i].Column : items[i - 1].Column + items[i - 1].Text.Length;
                int to = i + 1 < items.Count ? items[i + 1].Column : items[i].Column + items[i].Text.Length;
                for (int at = from; at < to; at++) gone[at] = true;
            }

            string without = string.Concat(line.Where((_, at) => !gone[at]));
            result.Add((onLine.Key, string.IsNullOrWhiteSpace(without) ? string.Empty : without));
        }

        return result;
    }
}
