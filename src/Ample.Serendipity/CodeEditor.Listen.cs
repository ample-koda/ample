using System.Windows;
using System.Windows.Media;
using Ample.Serendipity.Playback;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Ample.Serendipity;

/// <summary>The marks of Live Preview in the source (J1.1): the block listened to as a faint band, what sounds now in the theme's cyan.</summary>
public partial class CodeEditor
{
    private ListenMarks? listenMarks;

    /// <summary>Shows the marks of what plays (empty clears them). Cheap: the layer is only redrawn when the marks change.</summary>
    /// <param name="marks">The marks, as offsets in the text that is shown.</param>
    public void SetListenMarks(IReadOnlyList<ListenMark> marks)
    {
        ArgumentNullException.ThrowIfNull(marks);
        TextView view = editor.TextArea.TextView;
        if (listenMarks is null)
        {
            if (marks.Count == 0) return;
            listenMarks = new ListenMarks();
            view.BackgroundRenderers.Add(listenMarks);
        }

        int length = editor.Document.TextLength;
        List<(ISegment Segment, bool Now)> next = [.. marks
            .Where(m => m.From >= 0 && m.From < m.To && m.To <= length)
            .Select(m => ((ISegment)new TextSegment { StartOffset = m.From, Length = m.To - m.From }, m.Now))];
        if (listenMarks.Same(next)) return;
        listenMarks.Marks = next;
        view.InvalidateLayer(KnownLayer.Selection);
    }

    private sealed class ListenMarks : IBackgroundRenderer
    {
        private static readonly Brush Target = Frozen(StudioTheme.Argb(0x22, 0x2D, 0xE2, 0xFF));
        private static readonly Brush Now = Frozen(StudioTheme.Argb(0x66, 0x2D, 0xE2, 0xFF));

        public List<(ISegment Segment, bool Now)> Marks { get; set; } = [];

        public KnownLayer Layer => KnownLayer.Selection;

        public bool Same(List<(ISegment Segment, bool Now)> other) =>
            other.Count == Marks.Count && other.Zip(Marks).All(p => p.First.Now == p.Second.Now && p.First.Segment.Offset == p.Second.Segment.Offset
                && p.First.Segment.Length == p.Second.Segment.Length);

        public void Draw(TextView textView, DrawingContext drawingContext)
        {
            foreach ((ISegment segment, bool now) in Marks)
            {
                Brush brush = now ? Now : Target;
                foreach (Rect r in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment)) drawingContext.DrawRectangle(brush, null, r);
            }
        }

        private static Brush Frozen(Color c)
        {
            SolidColorBrush b = new(c);
            b.Freeze();
            return b;
        }
    }
}
