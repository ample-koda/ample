using System.ComponentModel.Composition;
using Ample.Language.Highlighting;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Classification;
using Microsoft.VisualStudio.Utilities;

namespace Ample.VisualStudio;

/// <summary>
/// Colours .amplet and .amplec files with the AMPLE palette, by the same rules as every other AMPLE editor (<see cref="AmpleHighlighter"/>).
/// Switched off (<see cref="AmplePalette.Enabled"/>), it gives nothing and Visual Studio's own colours show.
/// </summary>
[Export(typeof(IClassifierProvider))]
[ContentType(AmpleContentType.Name)]
internal sealed class AmpleClassifierProvider : IClassifierProvider
{
    [Import] internal IClassificationTypeRegistryService Registry { get; set; } = null!;

    public IClassifier GetClassifier(ITextBuffer buffer) =>
        buffer.Properties.GetOrCreateSingletonProperty(() => new AmpleClassifier(buffer, Registry));
}

/// <summary>
/// The classifier of one buffer. It keeps what each line starts in (<see cref="HighlightStates"/>), so Visual Studio pays for the lines it shows and an edit for the
/// lines it changes, not for the whole file each time.
/// </summary>
internal sealed class AmpleClassifier : IClassifier
{
    private readonly IClassificationTypeRegistryService registry;
    private readonly object gate = new();   // Visual Studio also asks from background threads
    private readonly HighlightStates states = new();
    private bool logged;
    private ITextSnapshot? known;           // the snapshot the states are for

    public AmpleClassifier(ITextBuffer buffer, IClassificationTypeRegistryService registry)
    {
        this.registry = registry;
        buffer.Changed += (_, e) => Raise(e.After, ChangedLines(e));
        AmplePalette.Changed += (_, _) => Raise(buffer.CurrentSnapshot, (1, buffer.CurrentSnapshot.LineCount));
    }

    public event EventHandler<ClassificationChangedEventArgs>? ClassificationChanged;

    public IList<ClassificationSpan> GetClassificationSpans(SnapshotSpan span)
    {
        List<ClassificationSpan> result = [];
        if (!AmplePalette.Enabled) return result;
        List<HighlightPiece> pieces = [];
        List<(int Start, int Length, string Kind)> tokens = [];
        lock (gate)
        {
            if (!ReferenceEquals(known, span.Snapshot)) Reset(span.Snapshot);
            int last = span.Snapshot.GetLineNumberFromPosition(span.End);
            for (int line = span.Snapshot.GetLineNumberFromPosition(span.Start); line <= last; line++)
            {
                ITextSnapshotLine row = span.Snapshot.GetLineFromLineNumber(line);
                AmpleLexer.Tokenize(row.GetText(), row.Start.Position, states.StateAt(line + 1), pieces, tokens);
            }
        }

        if (!logged)
        {
            logged = true;
            AmpleLog.Write($"palette: classifier used by Visual Studio, {tokens.Count} tokens, dark theme {AmplePalette.IsDarkTheme()}, first {(tokens.Count > 0 ? tokens[0].Kind : "none")}");
        }

        foreach ((int start, int length, string kind) in tokens)
        {
            if (start + length < span.Start || start > span.End) continue;
            result.Add(new ClassificationSpan(new SnapshotSpan(span.Snapshot, start, length), registry.GetClassificationType(kind)));
        }

        return result;
    }

    /// <summary>Takes a change over in the states; gives the lines (from 1) that need new colours.</summary>
    private (int First, int Last) ChangedLines(TextContentChangedEventArgs e)
    {
        lock (gate)
        {
            if (e.Changes.Count == 0) return (1, 0);
            if (!ReferenceEquals(known, e.Before))
            {
                Reset(e.After);
                return (1, e.After.LineCount);
            }

            known = e.After;
            // several changes at once (a rename) count as one from the first to the last
            int first = e.After.GetLineNumberFromPosition(e.Changes[0].NewPosition) + 1;
            int last = e.After.GetLineNumberFromPosition(e.Changes[e.Changes.Count - 1].NewEnd) + 1;
            return (first, states.Change(first, last, e.After.LineCount, line => e.After.GetLineFromLineNumber(line - 1).GetText()));
        }
    }

    private void Reset(ITextSnapshot snapshot)
    {
        known = snapshot;
        states.Reset(snapshot.LineCount, line => snapshot.GetLineFromLineNumber(line - 1).GetText());
    }

    private void Raise(ITextSnapshot snapshot, (int First, int Last) lines)
    {
        if (lines.Last < lines.First) return;
        int start = snapshot.GetLineFromLineNumber(lines.First - 1).Start.Position, end = snapshot.GetLineFromLineNumber(lines.Last - 1).EndIncludingLineBreak.Position;
        ClassificationChanged?.Invoke(this, new ClassificationChangedEventArgs(new SnapshotSpan(snapshot, start, end - start)));
    }
}
