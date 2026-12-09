using System.CommandLine;
using Ample.Docs;
using Ample.Language;

namespace Ample.Cli;

/// <summary><c>ample synth upgrade</c> (plan instrument-depth ID06): turns a 1.x synth block into a 2.0 synth block with sections.</summary>
internal static class SynthCommands
{
    internal static IEnumerable<Command> Create(TextWriter output)
    {
        Command group = new("synth", "Tools for the synth block.");
        Argument<string> song = new("song") { Description = "The .amplet file." };
        Argument<string> block = new("block") { Description = "The synth block (a 1.x synth without sections)." };
        Option<bool> write = new("--write") { Description = "Write the upgraded block into the song (without it the new text is only shown)." };
        Option<string?> root = new("--root") { Description = "The AMPLE folder (default: found from the current folder upwards)." };
        Command upgrade = new("upgrade", "Turns a 1.x synth block into a 2.0 synth block with sections (osc, filter, amp) and says what is not the same.") { song, block, write, root };
        upgrade.SetAction(parse =>
        {
            string path = Path.GetFullPath(parse.GetValue(song)!);
            SpecData spec = (parse.GetValue(root) is { } r ? SpecRoot.At(r) : SpecRoot.Find(Directory.GetCurrentDirectory())).LoadSpecData();
            string text = File.ReadAllText(path);
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Enabled | SyntaxFeatures.Sections)) doc = Parser.Parse(text, spec);
            string name = parse.GetValue(block)!;
            if (doc.Blocks.FirstOrDefault(b => b.Name == name) is not { } node)
            {
                output.WriteLine($"There is no block named {name}.");
                return 1;
            }

            SynthUpgrade.Result result = SynthUpgrade.Upgrade(text, node);
            if (result.Text is null)
            {
                output.WriteLine(result.Problem);
                return 1;
            }

            foreach (string note in result.Notes) output.WriteLine("- " + note);
            if (parse.GetValue(write))
            {
                File.WriteAllText(path, result.Text);
                output.WriteLine($"{name} is a synth 2.0 block now (it needs AMPLE_EXPERIMENTAL=sections until the instrument-depth track ships).");
            }
            else
            {
                // Show the lines that would change (the option says the new text is shown).
                string[] before = text.Split('\n'), after = result.Text.Split('\n');
                int head = 0, tail = 0;
                while (head < before.Length && head < after.Length && before[head] == after[head]) head++;
                while (tail < before.Length - head && tail < after.Length - head && before[^(tail + 1)] == after[^(tail + 1)]) tail++;
                for (int i = head; i < after.Length - tail; i++) output.WriteLine(after[i].TrimEnd('\r'));
                output.WriteLine("Nothing was written; add --write to change the song.");
            }

            return 0;
        });
        group.Subcommands.Add(upgrade);
        return [group];
    }
}
