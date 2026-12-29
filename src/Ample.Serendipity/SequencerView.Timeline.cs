using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The rest of the sequencer workspace (plan/native-studio-gaps.md I1, the web's <c>sectionDialog</c>, <c>markerDialog</c>, <c>loopDialog</c>, the range band, the details
/// row of the rack, <c>hearGm</c> and <c>dropOnChannel</c>): markers, sections and the loop edited by mouse and dialog, a range dragged on the ruler that the loop player
/// repeats, the settings of a channel, hearing a channel on its own and a sound of the project dropped on a channel.
/// </summary>
public sealed partial class SequencerView
{
    private (int At, int Bars)? rulerRange;

    /// <summary>Gets the bars a drag on the ruler chose: the loop player repeats them while the playlist plays (null: the whole playlist).</summary>
    internal (int At, int Bars)? RulerRange => rulerRange;

    /// <summary>Chooses the bars that repeat (null: none); while the playlist plays they apply at once.</summary>
    /// <param name="range">The bars.</param>
    internal void ChooseRange((int At, int Bars)? range)
    {
        rulerRange = range;
        if (playedAlone is null && player.Loaded && user is { } u)
        {
            repeat = range;
            if (range is { } r) player.Position = TimeSpan.FromSeconds(u.SecondsAt(r.At));
        }

        if (range is { } chosen) Say($"Bars {chosen.At} to {chosen.At + chosen.Bars - 1} repeat while the playlist plays (a click on the ruler lets it go).");
        playlist.InvalidateVisual();
    }

    /// <summary>The menu of the ruler and the section band at a bar.</summary>
    /// <param name="target">Where it opens.</param>
    /// <param name="seq">The sequence.</param>
    /// <param name="bar">The bar (a part of a bar).</param>
    /// <param name="onSections">True on the section band.</param>
    internal ContextMenu TimelineMenu(FrameworkElement target, SequenceFile seq, double bar, bool onSections)
    {
        int at = Math.Max(1, (int)Math.Floor(bar));
        ContextMenu menu = new() { PlacementTarget = target };
        int section = SequenceReads.SectionAt(seq, bar);
        int marker = SequenceReads.MarkerNear(seq, bar, 0.5);
        if (onSections && section >= 0)
        {
            string name = seq.Sections[section].Name;
            menu.Items.Add(MenuItemOf($"Section {name}…", () => SectionDialog(section, at)));
            menu.Items.Add(MenuItemOf($"Repeat {name} while it plays", () => ChooseRange((seq.Sections[section].At, seq.Sections[section].Bars))));
            menu.Items.Add(MenuItemOf($"Remove the section {name}", () => Edit(s => SequenceEdits.RemoveSection(s, section), $"Removed the section {name} (Undo brings it back).")));
            menu.Items.Add(new Separator());
        }

        if (!onSections && marker >= 0)
        {
            string name = seq.Markers[marker].Name;
            menu.Items.Add(MenuItemOf($"Marker {name}…", () => MarkerDialog(marker, at)));
            menu.Items.Add(MenuItemOf($"Remove the marker {name}", () => Edit(s => SequenceEdits.RemoveMarker(s, marker), $"Removed the marker {name}.")));
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MenuItemOf($"New section at bar {at}…", () => SectionDialog(-1, at)));
        menu.Items.Add(MenuItemOf($"New marker at bar {at}…", () => MarkerDialog(-1, at)));
        menu.Items.Add(MenuItemOf(seq.Loop is null ? "Loop…" : "Loop of the file…", LoopDialog));
        if (seq.Loop is not null) menu.Items.Add(MenuItemOf("Remove the loop of the file", () => Edit(s => SequenceEdits.SetLoop(s, null), "The file has no loop now.")));
        if (rulerRange is { } r) menu.Items.Add(MenuItemOf($"Let bars {r.At} to {r.At + r.Bars - 1} go", () => ChooseRange(null)));
        if (rulerRange is { } keep)
        {
            string done = $"The file loops bars {keep.At} to {keep.At + keep.Bars - 1}.";
            menu.Items.Add(MenuItemOf("Make these bars the loop of the file", () => Edit(s => SequenceEdits.SetLoop(s, keep), done)));
        }
        return menu;
    }

    /// <summary>Names, places and colours a section (index -1: a new one at a bar).</summary>
    /// <param name="index">The section, or -1.</param>
    /// <param name="at">The bar of a new one.</param>
    internal void SectionDialog(int index, int at)
    {
        if (Sequence is not { } seq) return;
        SeqSection s = index >= 0 && index < seq.Sections.Count ? seq.Sections[index] : new SeqSection("Section", at, 8, string.Empty);
        if (Ask(index >= 0 ? "Section" : "New section", "A named stretch of the song, shown as a band above the tracks.", "OK",
            ("name", "Name", s.Name),
            ("at", "First bar", s.At.ToString(CultureInfo.InvariantCulture)),
            ("bars", "Bars", s.Bars.ToString(CultureInfo.InvariantCulture)),
            ("color", "Colour (#rrggbb, empty: the palette)", s.Color)) is not { } values) return;
        if (Whole(values["at"], "First bar") is not { } first || Whole(values["bars"], "Bars") is not { } bars) return;
        string color = values["color"].Trim();
        if (index >= 0) Edit(q => SequenceEdits.UpdateSection(q, index, values["name"], first, bars, color), $"Section {values["name"].Trim()} is bars {first} to {first + bars - 1}.");
        else Edit(q => SequenceEdits.AddSection(q, values["name"], first, bars, color), $"Added the section {values["name"].Trim()}.");
    }

    /// <summary>Names or moves a marker (index -1: a new one at a bar).</summary>
    /// <param name="index">The marker, or -1.</param>
    /// <param name="at">The bar of a new one.</param>
    internal void MarkerDialog(int index, int at)
    {
        if (Sequence is not { } seq) return;
        SeqMarker m = index >= 0 && index < seq.Markers.Count ? seq.Markers[index] : new SeqMarker("Marker", at);
        if (Ask(index >= 0 ? "Marker" : "New marker", "A named point of the song. It does not change the sound.", "OK",
            ("name", "Name", m.Name),
            ("at", "Bar", m.At.ToString(CultureInfo.InvariantCulture))) is not { } values) return;
        if (Whole(values["at"], "Bar") is not { } bar) return;
        if (index >= 0) Edit(q => SequenceEdits.UpdateMarker(q, index, values["name"], bar), $"The marker is at bar {bar}.");
        else Edit(q => SequenceEdits.AddMarker(q, values["name"], bar), $"Added a marker at bar {bar}.");
    }

    /// <summary>Sets the loop of the file: from its first bar on, its bars play again and again to the end of the block.</summary>
    internal void LoopDialog()
    {
        if (Sequence is not { } seq) return;
        (int At, int Bars) now = seq.Loop is { } l ? (l.At, l.Bars) : rulerRange ?? (1, 4);
        if (Ask("Loop", "From the first bar on, the bars of the loop play again and again to the end of the block (this changes the sound of the block).", "OK",
            ("at", "First bar of the loop", now.At.ToString(CultureInfo.InvariantCulture)),
            ("bars", "Bars of the loop", now.Bars.ToString(CultureInfo.InvariantCulture))) is not { } values) return;
        if (Whole(values["at"], "First bar of the loop") is not { } first || Whole(values["bars"], "Bars of the loop") is not { } bars) return;
        (int At, int Bars) loop = (first, bars);
        Edit(q => SequenceEdits.SetLoop(q, loop), $"The file loops bars {loop.At} to {loop.At + loop.Bars - 1}.");
    }

    /// <summary>The settings of a channel by its type, in a form; what changed is written as one change.</summary>
    /// <param name="name">The channel.</param>
    internal void ChannelSettings(string name)
    {
        if (Sequence?.Channels.FirstOrDefault(c => c.Name == name) is not { } channel) return;
        IReadOnlyList<ChannelSetting> settings = SequencerChannels.SettingsOf(channel.Type);
        List<ToolField> fields = [.. settings.Select(s => new ToolField(
            s.Key,
            s.Label,
            channel.Get(s.Key, s.Fallback),
            s.Options?.Select(o => (o, o)).ToList()))];
        const string Hint = "Paths are project paths (samples/kick.wav). An empty field takes the setting away.";
        if (ToolForm.Ask(Window.GetWindow(this), $"Settings of {name} ({channel.Type})", Hint, "Apply", fields) is not { } values) return;
        (IReadOnlyList<(string Key, string? Value)> changes, string? error) = SequencerChannels.Changes(channel, values);
        if (error is not null) { Say(error); return; }
        if (changes.Count == 0) return;
        Edit(s => SequenceEdits.SetChannel(s, name, changes), $"Changed {string.Join(", ", changes.Select(c => c.Key))} of {name}.");
    }

    /// <summary>Hears a channel on its own: its sample or loop file, a note of its General MIDI instrument, or its tone.</summary>
    /// <param name="name">The channel.</param>
    /// <param name="at">The pitch, or null for the one that suits the channel.</param>
    /// <returns>The task.</returns>
    internal async Task HearChannelAsync(string name, int? at = null)
    {
        if (Sequence?.Channels.FirstOrDefault(c => c.Name == name) is { } channel) await HearChannelAsync(session, channel, at, Say);
    }

    /// <summary>Hears a channel on its own, also where no sequencer is open (the channel rack).</summary>
    /// <param name="session">The project.</param>
    /// <param name="channel">The channel.</param>
    /// <param name="at">The pitch, or null for the one that suits the channel.</param>
    /// <param name="say">The status line.</param>
    /// <returns>The task.</returns>
    internal static async Task HearChannelAsync(StudioSession session, SeqChannel channel, int? at, Action<string> say)
    {
        string name = channel.Name;
        int pitch = at ?? SequencerChannels.AuditionPitch(channel);
        if (SequencerChannels.SoundFile(channel) is { } file)
        {
            if ((SampleLibrary.Read(session.ProjectRoot, file) ?? SampleLibrary.Read(session.ProjectRoot, SoundShelf.FileValue(file))) is { } wav)
            {
                NotePreview.Shared.PlaySound(wav, pitch, 100);
                say($"Hearing {name}: {file}.");
            }
            else
            {
                say($"{file} cannot be played: it is not in the project, or it is not a small WAV.");
            }

            return;
        }

        if (SequencerChannels.NoSound(channel) is { } none)
        {
            say(none.Tip);
            return;
        }

        if (SequencerChannels.VoiceOf(channel) is { } voice)
        {
            say($"Hearing {name}: {GmPrograms.NameOf(voice.Program)}…");
            byte[]? note = await session.NoteSounds.RenderAsync(voice, pitch);
            if (note is not null) NotePreview.Shared.PlaySound(note, pitch, 100);
            else NotePreview.Shared.Play(pitch, 100);   // the soundfont cannot be read: the simple tone
            return;
        }

        NotePreview.Shared.Play(pitch, 100);   // a notes channel: its pitch (a set or llama is heard in the build)
        say($"Hearing {name} at note {pitch} (the tone; its set or voice is heard when it plays).");
    }

    // a file that was dropped, in the project: one from outside is copied into it after the question; null when that was refused
    private async Task<string?> InsideAsync(string fullPath)
    {
        if (session.InProject(fullPath) is null && File.Exists(fullPath))
        {
            if (FileKinds.KindOf(fullPath) is not { } kind)
            {
                Say(Path.GetFileName(fullPath) + ": no channel plays this kind of file.");
                return null;
            }

            Window? window = Window.GetWindow(this);
            (string? copied, string? why) = await FilePickerCopy.CopyAsync(new PhysicalFileSystem(), session.ProjectRoot, fullPath, kind,
                plan => FilePickerCopy.ChoiceOf(window is null ? -1 : ChoiceDialog.Ask(window, "File already exists",
                    FilePickerCopy.Question(plan, new FileInfo(plan.Full).Length, new FileInfo(fullPath).Length), FilePickerCopy.Answers)),
                DateTime.UtcNow);
            if (copied is null)
            {
                if (why is not null) Say(why);
                return null;
            }

            fullPath = ProjectPathRules.Resolve(session.ProjectRoot, copied);   // the project path FilePickerCopy made and checked
        }

        return fullPath;
    }

    /// <summary>
    /// A file or folder dropped on a channel replaces its sound (one change). A file from outside the project is copied into the upload folder of its kind first
    /// (I1, as a drop on the board: a taken name asks Overwrite / Keep both / Cancel); a folder from outside and the private folder are refused.
    /// </summary>
    /// <param name="name">The channel.</param>
    /// <param name="fullPath">The dropped path.</param>
    internal async void DropOnChannel(string name, string fullPath)
    {
        if (Sequence?.Channels.FirstOrDefault(c => c.Name == name) is null) return;
        if (await InsideAsync(fullPath) is not { } project) return;
        fullPath = project;
        if (Sequence?.Channels.FirstOrDefault(c => c.Name == name) is not { } channel) return;   // the sequence may have changed while the file was copied
        if (session.InProject(fullPath) is not { } inside || ProjectPath.IsPrivate(session.RelativePath(inside)))
        {
            Say("Only a file of the project can be dropped on a channel: add a folder to the project first.");
            return;
        }

        bool folder = Directory.Exists(inside);
        string relative = session.RelativePath(inside);
        (string? key, string? problem) = SequencerChannels.DropKey(channel, relative, folder);
        if (key is null) { Say(problem ?? "That cannot be dropped here."); return; }
        Edit(s => SequenceEdits.SetChannel(s, name, [(key, relative)]), $"{name} plays {relative} now.");
    }

    // a whole number typed into a dialog; a text that is none is refused with the reason (the range is checked by the edit), and nothing changes
    private int? Whole(string? typed, string label)
    {
        int? number = SequenceEdits.WholeOf(typed);
        if (number is null) Say($"{label} takes a whole number.");
        return number;
    }
}
