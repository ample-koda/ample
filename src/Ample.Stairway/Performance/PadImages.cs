using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Stairway.Performance;

/// <summary>
/// The pictures on pads (PF7): only from the project (<c>ProjectPath.Resolve</c>: a path that leads out through a link or a drive is refused), only the picture types a pad can show, a
/// size cap on the file, decoded as a small thumbnail (never the full picture), and kept in memory by path and time so a redraw does not read the file again.
/// </summary>
public static class PadImages
{
    /// <summary>The largest picture file that is read.</summary>
    public const long MaxBytes = 4L * 1024 * 1024;

    /// <summary>The width a picture is decoded to.</summary>
    public const int ThumbnailWidth = 320;

    private static readonly string[] Types = [".png", ".jpg", ".jpeg", ".bmp", ".gif"];
    private static readonly Dictionary<string, (DateTime At, ImageSource? Image)> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The full path a pad picture is read from, or null and why not (outside the project, a link, not a picture type, too large, not there).</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The project path of the picture.</param>
    /// <returns>The full path and the reason it is refused.</returns>
    public static (string? Path, string? Reason) Resolve(string? projectRoot, string? relative)
    {
        if (string.IsNullOrWhiteSpace(projectRoot) || !PerformanceStyle.IsImagePath(relative)) return (null, "That is not a path inside the project.");
        try
        {
            string full = ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, relative!);
            if (ProjectPath.IsPrivate(relative!)) return (null, "That folder is private.");
            if (!Types.Contains(System.IO.Path.GetExtension(full), StringComparer.OrdinalIgnoreCase)) return (null, "A pad shows a png, jpg, bmp or gif picture.");
            FileInfo info = new(full);
            if (!info.Exists) return (null, "The picture is not in the project.");
            if (info.Length > MaxBytes) return (null, $"The picture is larger than {MaxBytes / 1024 / 1024} MB.");
            return (full, null);
        }
        catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return (null, "That path cannot be used in the project.");
        }
    }

    /// <summary>The thumbnail of a pad picture, or null when it cannot be shown.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="relative">The project path of the picture.</param>
    /// <returns>A frozen picture, or null.</returns>
    public static ImageSource? Load(string? projectRoot, string? relative)
    {
        if (Resolve(projectRoot, relative).Path is not { } full) return null;
        try
        {
            DateTime at = File.GetLastWriteTimeUtc(full);
            if (Cache.TryGetValue(full, out (DateTime At, ImageSource? Image) kept) && kept.At == at) return kept.Image;
            BitmapImage bitmap = new();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;   // read now, so the file is not held open
            bitmap.DecodePixelWidth = ThumbnailWidth;
            bitmap.UriSource = new Uri(full);
            bitmap.EndInit();
            bitmap.Freeze();
            if (Cache.Count > 200) Cache.Clear();
            Cache[full] = (at, bitmap);
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FileFormatException)
        {
            return null;   // a file that is not a picture shows no picture
        }
    }
}
