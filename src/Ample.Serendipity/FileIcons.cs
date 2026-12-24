using System.IO;
using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>What kind of file it is, for its icon.</summary>
public enum FileKind
{
    /// <summary>A song (.amplet).</summary>
    Song,

    /// <summary>A component (.amplec).</summary>
    Component,

    /// <summary>A sequence (.seq).</summary>
    Sequence,

    /// <summary>A MIDI file.</summary>
    Midi,

    /// <summary>A tracker module or its text.</summary>
    Tracker,

    /// <summary>An audio file.</summary>
    Audio,

    /// <summary>An instrument (a SoundFont or an SFZ file).</summary>
    Instrument,

    /// <summary>A text file.</summary>
    Text,

    /// <summary>Any other file.</summary>
    Other,
}

/// <summary>
/// The icon of a file by its kind: one rule for the Solution Explorer and for the tabs (the kind from the extension, the glyph, the colour),
/// and the glyph drawn as an image for the places that need one (the dock tabs).
/// </summary>
public static class FileIcons
{
    private const string FontNames = "Segoe Fluent Icons, Segoe MDL2 Assets";
    private static readonly Dictionary<FileKind, ImageSource> Images = [];

    /// <summary>Gets the kind of a file from its name.</summary>
    /// <param name="name">The file name or path.</param>
    /// <returns>The kind.</returns>
    public static FileKind KindOf(string name) => Path.GetExtension(name ?? string.Empty).ToLowerInvariant() switch
    {
        ".amplet" => FileKind.Song,
        ".amplec" => FileKind.Component,
        ".seq" => FileKind.Sequence,
        ".mid" or ".midi" => FileKind.Midi,
        ".mod" or ".nst" or ".m15" or ".stk" or ".wow" or ".s3m" or ".xm" or ".it" or ".mptm" or ".ampletracker" => FileKind.Tracker,
        ".wav" or ".mp3" or ".flac" or ".ogg" => FileKind.Audio,
        ".sf2" or ".sfz" => FileKind.Instrument,
        ".txt" or ".md" or ".lrc" or ".json" => FileKind.Text,
        _ => FileKind.Other,
    };

    /// <summary>Gets the glyph (a character of the Segoe icon font) of a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The glyph.</returns>
    public static string GlyphOf(FileKind kind) => kind switch
    {
        FileKind.Song => "\uEC4F",
        FileKind.Component => "\uEA86",
        FileKind.Sequence => "\uE8FD",
        FileKind.Midi => "\uE765",
        FileKind.Tracker => "\uE80A",
        FileKind.Audio => "\uE8D6",
        FileKind.Instrument => "\uE7F5",
        _ => "\uE8A5",
    };

    /// <summary>Gets the colour of a kind (the same colours as the Solution Explorer).</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The colour.</returns>
    public static Color ColorOf(FileKind kind) => kind switch
    {
        FileKind.Song => StudioTheme.Rgb(0x75, 0xBE, 0xFF),
        FileKind.Component => StudioTheme.Rgb(0xB1, 0x80, 0xD7),
        FileKind.Sequence => StudioTheme.Rgb(0x89, 0xD1, 0x85),
        FileKind.Midi => StudioTheme.Rgb(0xE8, 0xA3, 0x5A),
        FileKind.Tracker => StudioTheme.Rgb(0xE5, 0x6B, 0x8A),
        FileKind.Audio => StudioTheme.Rgb(0x4E, 0xC9, 0xB0),
        FileKind.Instrument => StudioTheme.Rgb(0xF2, 0xD7, 0x5C),
        FileKind.Text => StudioTheme.Rgb(0xC5, 0xC5, 0xC5),
        _ => StudioTheme.Rgb(0x9D, 0x9D, 0x9D),
    };

    /// <summary>
    /// Gets the icon of a file as an image (a frozen drawing, made once per kind): the glyph as a shape in the colour of the kind. Used for the tabs.
    /// </summary>
    /// <param name="name">The file name or path.</param>
    /// <returns>The image.</returns>
    public static ImageSource ImageOf(string name)
    {
        FileKind kind = KindOf(name);
        lock (Images)
        {
            if (Images.TryGetValue(kind, out ImageSource? made)) return made;
            ImageSource image = Draw(GlyphOf(kind), ColorOf(kind));
            Images[kind] = image;
            return image;
        }
    }

    /// <summary>
    /// Draws a glyph of the icon font as a frozen 16 x 16 image. A glyph without a shape (a font that lacks it, which happens outside Windows) gives a plain page.
    /// </summary>
    /// <param name="glyph">The glyph.</param>
    /// <param name="color">The colour.</param>
    /// <returns>The image.</returns>
    internal static ImageSource Draw(string glyph, Color color)
    {
        Typeface face = new(new FontFamily(FontNames), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        FormattedText text = new(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 14, Brushes.White, 1.0);
        Geometry shape = text.BuildGeometry(new Point(0, 0));
        // without a shape WPF gives the shared, frozen Geometry.Empty: it has no bounds and takes no transform
        if (shape.Bounds.IsEmpty) shape = new RectangleGeometry(new Rect(0, 0, 10, 13));
        SolidColorBrush brush = new(color);
        brush.Freeze();
        // a fixed 16 x 16 square with the glyph in its middle: an image without a size is not shown in a tab
        Rect bounds = shape.Bounds;
        shape.Transform = new TranslateTransform((16 - bounds.Width) / 2 - bounds.X, (16 - bounds.Height) / 2 - bounds.Y);
        shape.Freeze();
        DrawingGroup group = new();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        group.Children.Add(new GeometryDrawing(brush, null, shape));
        group.Freeze();
        DrawingImage image = new(group);
        image.Freeze();
        return image;
    }
}
