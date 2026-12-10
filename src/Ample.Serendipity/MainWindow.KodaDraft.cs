using System.IO;
using System.Runtime.CompilerServices;

namespace Ample.Serendipity;

/// <summary>R3 leftovers: Koda's draft on the open songs (ghosts on the board and the bar above the source), and the answers from that bar back to Koda.</summary>
public partial class MainWindow
{
    private readonly ConditionalWeakTable<SongDocument, object> kodaDraftWired = [];

    // a draft is ready (or decided: null): each open song that it changes shows it, the others show nothing
    private void ShowKodaDraft(AssistantTask? draft)
    {
        if (session is not { } current) return;
        foreach (SongDocument song in OpenDocuments().OfType<SongDocument>())
        {
            if (!kodaDraftWired.TryGetValue(song, out _))
            {
                kodaDraftWired.Add(song, new object());
                song.KodaDraftAnswered += value => KodaHelper.AnswerDraft(value);
            }

            string relative = current.RelativePath(song.Path);
            AssistantChange? change = draft?.Changes.FirstOrDefault(c => string.Equals(c.Path, relative, StringComparison.OrdinalIgnoreCase));
            song.ShowKodaDraft(change?.Text);
        }

        if (draft is not null && draft.Changes.Count > 0)
        {
            string names = string.Join(", ", draft.Changes.Take(3).Select(c => Path.GetFileName(c.Path)));
            Status.Text = "Koda has a draft for " + names + (draft.Changes.Count > 3 ? " and more" : string.Empty) + ". Nothing changed yet.";
        }
    }
}
