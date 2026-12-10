using System.IO;
using System.Text;

namespace Ample.Serendipity;

/// <summary>A sound the assistant presented to the person: a WAV next to its copy and the name it gave.</summary>
/// <param name="Label">The name.</param>
/// <param name="File">The WAV (full path).</param>
public sealed record AssistantClip(string Label, string File);

/// <summary>
/// The sounds a task presented (todo R1, the web's present and variants): the tool writes them into <c>presented/</c> of the task's work folder, the panel lists them with a
/// play button. The folder is one the assistant may be able to write, so what is read back is only numbered WAV files of a limited size, never a link.
/// </summary>
public static class AssistantClips
{
    /// <summary>The folder inside the work folder.</summary>
    public const string Folder = "presented";

    /// <summary>The most sounds of a task.</summary>
    public const int Max = 12;

    /// <summary>The largest sound.</summary>
    public const long MaxBytes = 200L * 1024 * 1024;

    /// <summary>Keeps a sound and returns its number, or 0 when there are already <see cref="Max"/>.</summary>
    public static int Add(string workRoot, string label, byte[] wav)
    {
        ArgumentNullException.ThrowIfNull(label);
        ArgumentNullException.ThrowIfNull(wav);
        string folder = Path.Combine(Path.GetFullPath(workRoot), Folder);
        Directory.CreateDirectory(folder);
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return 0;
        for (int n = 1; n <= Max; n++)
        {
            string file = Path.Combine(folder, n.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".wav");
            if (File.Exists(file)) continue;
            File.WriteAllBytes(file, wav);
            File.WriteAllText(file + ".txt", new string([.. label.Where(c => !char.IsControl(c)).Take(80)]), new UTF8Encoding(false));
            return n;
        }

        return 0;
    }

    /// <summary>Takes a sound back: it is no longer listed (its number is not used again).</summary>
    public static bool Retire(string workRoot, int number)
    {
        if (number is < 1 or > Max || !Read(workRoot).Any(c => Number(c.File) == number)) return false;
        string file = Path.Combine(Path.GetFullPath(workRoot), Folder, number.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".wav");
        File.WriteAllText(file + ".old", string.Empty);
        return true;

        static int Number(string path) => int.Parse(Path.GetFileNameWithoutExtension(path), System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The sounds of a work folder, in order.</summary>
    public static IReadOnlyList<AssistantClip> Read(string workRoot)
    {
        string folder = Path.Combine(Path.GetFullPath(workRoot), Folder);
        List<AssistantClip> clips = [];
        try
        {
            if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return clips;
            for (int n = 1; n <= Max; n++)
            {
                FileInfo file = new(Path.Combine(folder, n.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".wav"));
                if (!file.Exists || File.Exists(file.FullName + ".old") || file.Length > MaxBytes || (file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                FileInfo name = new(file.FullName + ".txt");
                string label = name.Exists && name.Length <= 1000 && (name.Attributes & FileAttributes.ReparsePoint) == 0 ? File.ReadAllText(name.FullName) : string.Empty;
                clips.Add(new AssistantClip(label.Length > 0 ? label : "Sound " + n, file.FullName));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // a sound that is being written: it shows at the next look
        }

        return clips;
    }
}
