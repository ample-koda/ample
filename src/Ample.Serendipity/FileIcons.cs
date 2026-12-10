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
            Typeface face = new(new FontFamily(FontNames), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            FormattedText text = new(GlyphOf(kind), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 14, Brushes.White, 1.0);
            Geometry shape = text.BuildGeometry(new Point(0, 0));
            SolidColorBrush brush = new(ColorOf(kind));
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
            Images[kind] = image;
            return image;
        }
    }
}
