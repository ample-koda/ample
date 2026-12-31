using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// A new sound is heard at once (issues 2, 5 and 32): the block, its file, its bars and its cable to the mixer are one change of the text, and a few words beside the card say where it
/// plays, with Undo. Alt while it is dropped, and the behaviour <c>sound.connect</c>, leave the cable out; a sound that is dropped on the Playlist
/// gets it whatever the behaviour is, because only a connected sound has a line there. The rules of the cable are <see cref="RouteEdits"/>, the same as in the web.
/// </summary>
public sealed partial class SongDocument
{
    private BoardNotice? notice;

    // whether Alt is held now: then a sound that is dropped stays loose, on purpose
    private static bool AltHeld => (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

    // the text with a cable from a new block to the mixer, and where it plays; the text as it is for a block that makes no sound, and with the setting off.
    // The value "files" (the AMPLE workflow) is about the web, where a dropped file always got its cable; the Studio leaves the cable to the person then, as it always did
    private (string Text, string? Note) Routed(string text, string block, bool alone, bool always = false)
    {
        if (alone || (!always && StudioBehaviour.Of("sound.connect") != "on")) return (text, null);
        AmpleDocument doc = session.Parse(text);
        SpecData spec = doc.Spec ?? session.Spec;
        if (doc.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !RouteEdits.IsSound(BlockTemplates.Of(doc, node, spec))) return (text, null);
        SongEditResult made = RouteEdits.Auto(text, new SongEditContext(session.Spec, session.Parse, session.NoteOptions), block, optional: true);
        return (made.Text ?? text, made.Summary);
    }

    // the free place on the board nearest to the middle of what is shown; a card lies on no other card
    private Point FreeSpot(AmpleDocument doc, string type)
    {
        SpecData spec = doc.Spec ?? session.Spec;
        Point centre = board.ViewCentre;
        BlockGraph graph = BlockGraph.From(doc, spec);
        int ports = spec.Templates.TryGetValue(type, out TemplateSpec? kind) ? Math.Max(1, Math.Max(kind.Inputs.Count, kind.Outputs.Count)) : 1;
        Size size = new(BlockGraph.NodeWidth, BlockGraph.PortsTop + (ports * BlockGraph.PortRow) + BlockGraph.WaveRow + 40);
        List<Rect> cards = [.. graph.Nodes.Select(n => new Rect(n.X, n.Y, BlockGraph.NodeWidth, n.Height))];
        return BoardSpots.Free(cards, new Point(centre.X - (BlockGraph.NodeWidth / 2), centre.Y - 30), size);
    }

    // chooses a new card and says beside it where it plays, once the board has drawn it
    private void Announce(string block, string? note)
    {
        long made = Revision;
        Dispatcher.BeginInvoke(
            () =>
            {
                board.SelectBlock(block);
                if (note is null) return;
                StatusChanged?.Invoke(note);
                if (views.SelectedIndex != 0 || !board.IsVisible) return;
                Rect card = board.CardRectInView(block) ?? new Rect(20, 20, 0, 0);
                double x = Math.Clamp(card.Right + 10, 8, Math.Max(8, board.ActualWidth - 260)), y = Math.Clamp(card.Top, 8, Math.Max(8, board.ActualHeight - 40));
                (notice ??= new BoardNotice(board)).Show(note, new Point(x, y), () =>
                {
                    if (Revision == made) Undo();
                    else StatusChanged?.Invoke("The song changed since then: use Undo to go back step by step.");
                });
            },
            DispatcherPriority.ApplicationIdle);
    }

    /// <summary>How many bars a sound file lasts from a bar on, read off the thread of the window; 1 when it cannot be read. For the outline that shows while it is dragged.</summary>
    /// <param name="path">The full path.</param>
    /// <param name="bar">The first bar.</param>
    /// <returns>The bars.</returns>
    private Task<int> BarsOfFileAsync(string path, int bar)
    {
        ProjectInfo? line = Parsed?.Project;
        return Task.Run(() =>
        {
            try
            {
                using NAudio.Wave.WaveStream sound = Playback.SoundFiles.Open(path);
                return SongTime.BarsOf(line, sound.TotalTime.TotalSeconds, bar);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.IO.InvalidDataException or Ample.Core.Abstractions.AmpleException
                or System.Runtime.InteropServices.COMException or FormatException)
            {
                return 1;
            }
        });
    }

    // a file that is dropped on the Playlist: on the line that plays the same file it is played once more, anywhere else it gets a line of its own
    internal async Task DropOnPlaylistAsync(string path, int bar, PlaylistLine? line, bool alone)
    {
        string? relative = PathInSong(path);
        if (relative is not null && line is not null && Parsed is { } doc
            && line.Clips.FirstOrDefault(c => doc.Blocks.FirstOrDefault(b => b.Name == c.Block) is { Type: "import-audio" } b && PlaylistEditors.FileOf(b) == relative) is { } same)
        {
            Repeat(same.Block, same.Index, bar, same.Implicit ? null : same.Length);
            return;
        }

        await DropFileAsync(path, FreeSpot(Parsed ?? session.Parse(editor.Text), "import-audio") + new Vector(BlockGraph.NodeWidth / 2, 14), null, bar, alone, connect: true);
    }

    // the cable from a loose sound to the mixer, as one change; the status line says where it plays, or why it cannot
    internal void ConnectSound(string block)
    {
        SongEditResult? made = EditSong((t, context) => RouteEdits.Auto(t, context, block), $"Connected {block}.");
        if (made?.Summary is { } note) Say(note);
    }

    /// <summary>Plays a clip again on other bars, so that the copy sounds (<see cref="ClipRepeats"/>): one change, and the status line says whether the copy has notes of its own.</summary>
    /// <param name="block">The block of the clip.</param>
    /// <param name="part">Which part of it.</param>
    /// <param name="at">The first bar.</param>
    /// <param name="bars">The bars, or null for the length of the clip.</param>
    /// <returns>True when it was made.</returns>
    internal bool Repeat(string block, int part, int at, int? bars)
    {
        bool all = FileWaveFresh(block) && playlist.OnlyFirstClipSounds(block);   // never on a waveform of another file or another reading
        SongEditResult? made = EditSong((t, context) => RepeatClip(t, context, block, at, bars, part, all), $"{block} plays again at bar {at}.");
        if (made?.Summary is { } note) StatusChanged?.Invoke(note);
        return made is not null;
    }

    // with `all` the sound file begins again in every clip first, so the clips that were silent sound too and the new one stays on the line
    internal static SongEditResult RepeatClip(string text, SongEditContext context, string block, int at, int? bars, int part, bool all)
    {
        if (!all) return ClipRepeats.Repeat(text, context, block, at, bars, part, restart: true);
        SongEditResult again = ClipRepeats.RestartFile(text, context, block);
        if (!again.Ok) return again;
        SongEditResult made = ClipRepeats.Repeat(again.Text!, context, block, at, bars, part, restart: true);
        return made.Ok ? made with { Summary = $"{block} begins again in every clip: the silent ones sound now too." } : made;
    }

    // clips that were drawn on a line: they play the pattern again, or go on in the notes, as the behaviour clip.place says; all of them are one change
    private void PlaceClips(string block, IReadOnlyList<int> places, int length)
    {
        bool repeat = StudioBehaviour.Of("clip.place") == "repeat" || PlaysFile(block);   // to go on in a sound file that is over is silence
        bool all = repeat && FileWaveFresh(block) && playlist.OnlyFirstClipSounds(block);
        SongEditResult? made = EditSong(
            (t, context) =>
            {
                SongEditResult last = SongEditResult.Of(t);
                foreach (int at in places)
                {
                    last = repeat ? RepeatClip(last.Text!, context, block, at, length, 0, all) : ClipEdits.Add(last.Text!, context, block, at, length, playlist.Layout.SongBars);
                    if (!last.Ok) return last;
                }

                return last;
            },
            places.Count == 1 ? $"Made a clip of {block} at bar {places[0]} for {length} bar(s)." : $"Made {places.Count} clips of {block}.");
        if (made?.Summary is { } note) StatusChanged?.Invoke(note);
    }

    private static bool menuSaid;   // where the menu of a clip is, said once

    // clips that were wiped in one sweep go in one change. The only clip of a block stays, because the block would play the whole song without it, and the status line says which
    private void RemoveClips(IReadOnlyList<(string Block, int Part)> clips)
    {
        List<PlaylistClip> all = [.. playlist.Layout.Lines.SelectMany(l => l.Clips)];
        ILookup<string, int> gone = clips.ToLookup(c => c.Block, c => c.Part);
        List<string> stay = [.. gone.Where(g => all.Where(c => c.Block == g.Key).Select(c => c.Index).Distinct().All(g.Contains)).Select(g => g.Key)];
        string kept = stay.Count == 0 ? string.Empty : $" {string.Join(" and ", stay)} would lose its only clip, so it stays: remove its line for that.";
        int count = clips.Distinct().Count(c => !stay.Contains(c.Block));
        if (count == 0)
        {
            StatusChanged?.Invoke(kept.Trim());
            return;
        }

        SongEditResult? made = EditSong(
            (text, context) =>
            {
                SongEditResult last = SongEditResult.Of(text);
                List<string> notes = [];
                AmpleDocument was = context.Parse(text);
                // the instruments first: a midi-clip takes the clips of its instrument along
                foreach (IGrouping<string, int> block in gone.Where(g => !stay.Contains(g.Key)).OrderBy(g => was.Blocks.Any(b => b.Name == g.Key && b.Type == "midi-clip")))
                {
                    bool fine = all.Any(c => c.Block == block.Key && c.Fine);
                    last = TrackPreview.WithoutParts(last.Text!, context, block.Key, [.. block], fine, was.Blocks.FirstOrDefault(b => b.Name == block.Key)?.Parts);
                    if (!last.Ok) return last;
                    if (last.Summary is { } note && !notes.Contains(note)) notes.Add(note);
                }

                return last with { Summary = notes.Count == 0 ? null : string.Join(' ', notes) };
            },
            $"Removed {count} clip{(count == 1 ? string.Empty : "s")}.{kept}{(menuSaid ? string.Empty : " The right button deletes; right-click the name of a clip, or hold Alt, for its menu.")}");
        menuSaid = true;
        if (made?.Summary is { } said) Say($"Removed {count} clip{(count == 1 ? string.Empty : "s")}.{kept} {said}");
    }

    private void WireNewClips()
    {
        playlist.FileBars = BarsOfFileAsync;
        playlist.AllowDrop = true;
        playlist.ConnectRequested += ConnectSound;
        playlist.FileDropped += (path, bar, line, alone) => _ = DropOnPlaylistAsync(path, bar, line, alone);
        playlist.ClipRepeatRequested += (block, part, at, length) => Repeat(block, part, at, length);
        playlist.ClipFillRequested += (block, part) =>
        {
            if (PlaysFile(block))
            {
                EditSong((t, context) => ClipRepeats.RestartFile(t, context, block), $"{block} begins again in every clip.");
                return;
            }

            SongEditResult? made = EditSong((t, context) => ClipRepeats.Repeat(t, context, block, 0, into: part, restart: true), $"Gave clip {part + 1} of {block} the notes of the first one.");
            if (made?.Summary is { } note) StatusChanged?.Invoke(note);
        };
        playlist.ClipUniqueRequested += (block, part) =>
        {
            SongEditResult? made = EditSong((t, context) => ClipRepeats.Unique(t, context, block, part), $"Clip {part + 1} of {block} has notes of its own.");
            if (made?.Summary is { } note) StatusChanged?.Invoke(note);
        };
        playlist.ClipsPlaceRequested += PlaceClips;
        playlist.ClipsRemoveRequested += RemoveClips;
        playlist.ClipsLayoutRequested += (block, wishes, done) =>
        {
            SongEditResult? made = EditSong((t, context) => ClipRepeats.Layout(t, context, block, wishes), done);
            if (made?.Summary is { } note) StatusChanged?.Invoke(note);
        };
    }
}
