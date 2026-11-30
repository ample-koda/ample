using System.IO;
using System.Text;
using Ample.Language;

namespace Ample.Stairway;

/// <summary>The lanes strip of the sequencer workspace writes the <c>lanes</c> parameter of the sequencer block of a song (plan I1).</summary>
public partial class MainWindow
{
    // an open song gets one change (Undo takes it back); a song that is not open is changed on disk, in one write
    private void WriteLanes(string songPath, string block, string value)
    {
        if (session is not { } current) return;
        string full = Path.GetFullPath(songPath);
        SongDocument? open = OpenDocuments().OfType<SongDocument>().FirstOrDefault(d => string.Equals(Path.GetFullPath(d.Path), full, StringComparison.OrdinalIgnoreCase));
        if (open is not null)
        {
            if (value.Length == 0) open.RemoveParameter(block, "lanes");
            else open.SetParameter(block, "lanes", value);
            Status.Text = value.Length == 0 ? $"{block}: no lanes." : $"{block}: lanes {value}.";
            return;
        }

        try
        {
            string text = File.ReadAllText(full);
            AmpleDocument parsed = current.Parse(text);
            EditResult result = value.Length == 0 ? Edits.RemoveParameter(parsed, block, "lanes") : Edits.SetParameter(parsed, block, "lanes", value);
            if (!result.Ok)
            {
                Status.Text = "The lanes were not written: " + result.Error;
                return;
            }

            string temp = full + ".lanes.tmp";
            File.WriteAllText(temp, Edits.Apply(text, result.Edits), new UTF8Encoding(false));
            SafeFile.MoveOver(temp, full);
            Status.Text = $"{block}: lanes written to {Path.GetFileName(full)}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status.Text = "The lanes were not written: " + ex.Message;
        }
    }
}
