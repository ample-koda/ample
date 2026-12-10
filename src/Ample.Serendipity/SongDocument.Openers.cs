using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The openers of the editor windows of agent FI that read a file the block names (plan/native-studio-gaps.md I4, I12, I13).</summary>
public sealed partial class SongDocument
{
    /// <summary>The value of a parameter of a block as written (quotes taken away), or empty.</summary>
    /// <param name="block">The block.</param>
    /// <param name="parameter">The parameter.</param>
    internal string WrittenValue(string block, string parameter) =>
        Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Parameters.LastOrDefault(p => p.Name == parameter)?.Value.Trim().Trim('"') ?? string.Empty;

    /// <summary>
    /// Opens the clipper of an import-audio block (I7) and writes the part as one change: start and end (0 for the whole file) and, when the block does not loop, the
    /// length of its first part in whole bars, as the web's <c>fitLengthToAudio</c>.
    /// </summary>
    /// <param name="block">The block.</param>
    public void ChooseAudioPart(string block)
    {
        string file = WrittenValue(block, "file");
        if (file.Length == 0 || ProjectFileAccess.Resolve(ProjectRoot, file) is not { } full || !System.IO.File.Exists(full))
        {
            Say(file.Length == 0 ? $"{block} has no file yet: choose one in Properties first." : $"{file} is not a sound file of the project.");
            return;
        }

        if (ClipperWindow.Ask(System.Windows.Window.GetWindow(this), file, full, WrittenValue(block, "start"), WrittenValue(block, "end"), Say) is not { } part) return;
        string F(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        List<(string Name, string Value)> changes = [("start", part.Whole ? "0" : F(part.Start)), ("end", part.Whole ? "0" : F(part.End))];
        bool loops = WrittenValue(block, "loop") == "on";
        double seconds = part.Whole ? part.Total : part.End - part.Start;
        ApplyEdit(
            (doc, text) =>
            {
                string current = text;
                AmpleDocument model = doc;
                foreach ((string name, string value) in changes)
                {
                    (string? next, string? error) = BlockGraph.WithParameter(model, current, block, name, value);
                    if (next is null) return (null, error);
                    current = next;
                    model = session.Parse(current);
                }

                if (!loops && model.Blocks.FirstOrDefault(b => b.Name == block)?.Parts.FirstOrDefault() is { } first && model.Project is { } project)
                {
                    double barSeconds = (project.BeatsPerBar > 0 ? project.BeatsPerBar : 4) * 60 / (project.Tempo > 0 ? project.Tempo : 120);
                    int bars = Math.Max(1, (int)Math.Ceiling((seconds / barSeconds) - 1e-6));
                    (string? fitted, _) = TimelineEdits.WithPart(model, current, block, 0, first.At, bars);
                    if (fitted is not null) current = fitted;
                }

                return (current, null);
            },
            $"{block} uses {(part.Whole ? "the whole file" : $"{F(part.Start)} s to {F(part.End)} s")}.");
    }

    /// <summary>Opens the lyrics editor of a lyrics block (I4): the file it names, or lyrics/&lt;block&gt;.lyr, which is named in the block when Apply writes it.</summary>
    /// <param name="block">The block.</param>
    public void OpenLyrics(string block)
    {
        string file = WrittenValue(block, "file");
        bool named = file.Length > 0;
        if (!named) file = "lyrics/" + block + ".lyr";
        if (ProjectFileAccess.ReadText(ProjectRoot, file) is not { } text)
        {
            Say($"{file} cannot be read: it is not a text file of the project (or it is very big).");
            return;
        }

        OpenEditor("lyrics\n" + block, () => new LyricsEditorWindow(this, block, file, named, text));
    }
}
