using System.Globalization;
using System.IO;
using System.Windows;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>What the editor takes out of the song: a sample of some bars or of a block, an instrument that is recorded note by note, and the notes of a clip.</summary>
public sealed partial class TrackerView
{
    private CancellationTokenSource? songWork;

    /// <summary>Asks for a song, a block and bars, and puts their sound in the sample that is chosen.</summary>
    /// <returns>Whether there is a new sound.</returns>
    internal async Task<bool> SampleFromSongAsync()
    {
        if (!Allowed() || Host.Songs is not { } songs || await PickSongAsync(songs, "The song to take a sample of", instruments: false) is not { } from) return false;
        TrackerCommandInfo ask = new("sample-from-song", "Sample", "Sample from the song...", $"The sound of {from.Block} in some bars, as the song plays it.", [
            new("first", "First bar", "int", 1, 100000, "1"), new("bars", "Bars", "int", 1, 256, "1"),
        ]);
        if (Values(ask) is not { } given) return false;
        int first = int.Parse(given["first"], CultureInfo.InvariantCulture), bars = int.Parse(given["bars"], CultureInfo.InvariantCulture);
        TrackerSongSound? sound = await MakeAsync("Making the sample…", token => songs.Sound.BarsAsync(from.Text, from.Block, first, bars, token));
        if (sound is null) return false;
        string root = Host.ProjectRoot, folder = Host.SampleFolder(), name = $"{FileKinds.SafeStem(from.Block)}-{given["first"]}.wav";
        string? path = await WriteAsync(() => TrackerNewFiles.Put(root, folder, name, sound.ToWav()));
        return path is not null && await PanelOf<TrackerSamplePanel>().LoadAsync(Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar)));
    }

    /// <summary>Asks for an instrument block and records it as an instrument of the module: a sample every few semitones, in one step of Undo.</summary>
    /// <returns>Whether there is a new instrument.</returns>
    internal async Task<bool> InstrumentFromBlockAsync()
    {
        if (!Allowed() || Host.Songs is not { } songs) return false;
        if (Controller.Module?.ByInstruments == false)
        {
            Say(TrackerSoundOfSong.Instrument(Controller.Module, string.Empty, [(60, string.Empty, 1)]).Problem ?? string.Empty);
            return false;
        }

        if (await PickSongAsync(songs, "The song with the instrument", instruments: true) is not { } from) return false;
        TrackerCommandInfo ask = new("instrument-from-block", "Instrument", "Instrument from a block...",
            $"{from.Block} plays one note after the other and each becomes a sample; every key plays the nearest one.", [
            new("low", "Lowest note", "note", Default: "C-3"), new("high", "Highest note", "note", Default: "C-7"), new("step", "Semitones from one to the next", "int", 1, 12, "3"),
            new("hold", "Key down (seconds)", "number", 0.05, 30, "2"), new("tail", "Ring after that (seconds)", "number", 0, 30, "1"),
            new("velocity", "Strength", "int", 1, 127, "100"),
        ]);
        if (Values(ask) is not { } given) return false;
        TrackerRecordOptions options = new(
            Note(given["low"]), Note(given["high"]), int.Parse(given["step"], CultureInfo.InvariantCulture), double.Parse(given["hold"], CultureInfo.InvariantCulture),
            double.Parse(given["tail"], CultureInfo.InvariantCulture), int.Parse(given["velocity"], CultureInfo.InvariantCulture));
        if (options.Problem() is { } problem)
        {
            Say(problem);
            return false;
        }

        IReadOnlyList<(int Note, TrackerSongSound Sound)>? notes = await MakeAsync("Recording the notes…", token => songs.Sound.NotesAsync(from.Text, from.Block, options, token));
        if (notes is null || Controller.Module is not { } module) return false;
        string folder = Host.SampleFolder(), stem = FileKinds.SafeStem(from.Block);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);
        List<(string Path, byte[] Bytes)> files = [];
        List<(int Note, string Path, int Rate)> recorded = [];
        foreach ((int note, TrackerSongSound sound) in notes)
        {
            string name = CellCodec.NoteName((byte)(note + 1)).Replace("#", "s", StringComparison.Ordinal).Replace("-", string.Empty, StringComparison.Ordinal);
            if (TrackerNewFiles.Free(Host.ProjectRoot, $"{folder}/{stem}-{name}.wav", taken) is not { } path)
            {
                Say("There are too many files with this name.");
                return false;
            }

            taken.Add(path);
            files.Add((path, sound.ToWav()));
            recorded.Add((note, Host.AsWritten(path), sound.Rate));
        }

        (IReadOnlyList<TrackerEditCommand> commands, string? refused) = TrackerSoundOfSong.Instrument(module, from.Block, recorded);
        if (refused is not null)
        {
            Say(refused);
            return false;
        }

        int number = module.Instruments.Length + 1;
        if (!await Controller.RunAll(commands, $"Recorded {from.Block} as instrument {TrackerCells.Number(number)}", files)) return false;
        Controller.Set(g => g with { Instrument = number });
        return true;
    }

    /// <summary>Puts the notes of a block of the song in a pattern.</summary>
    /// <param name="name">What they come from, for the title.</param>
    /// <param name="notes">The notes.</param>
    /// <returns>Whether they are there.</returns>
    internal async Task<bool> TakeNotesAsync(string name, IReadOnlyList<PipeNote> notes)
    {
        if (!Allowed() || Controller.Module is not { } module) return false;
        TrackerGridModel g = Controller.Grid;
        int voices = TrackerFromSong.Voices(notes).Count;
        string help = voices > 1 ? $"{notes.Count} notes, at most {voices} at once: they go to {voices} channels, the first one and free ones behind it." : $"{notes.Count} notes, one at a time.";
        TrackerCommandInfo ask = new("take-notes", "Pattern", "Notes of " + name, help, [
            new("pattern", "Pattern", "int", 0, Math.Max(0, module.Patterns.Length - 1), TrackerCells.Number(g.Pattern)),
            new("row", "First row", "int", 0, 1023, TrackerCells.Number(g.Row)), new("channel", "Channel", "int", 1, module.Channels.Length, TrackerCells.Number(g.Channel)),
            new("instrument", "Instrument", "int", 1, 255, TrackerCells.Number(Math.Max(1, g.Instrument))),
            new("as", "Write them as", "choice", Default: "cells", Choices: "cells,notes"),
        ]);
        if (Values(ask) is not { } given) return false;
        int Whole(string field) => int.Parse(given[field], CultureInfo.InvariantCulture);
        NotePipeline.Context? place = Host.Node(Host.Text())?.NoteContext?.Invoke();
        ClipBars bars = place?.Bars ?? ClipBars.Of((double)(place?.BeatsPerBar ?? 4));
        TrackerFillPlan plan = TrackerFromSong.Fill(module, notes, Whole("pattern"), Whole("channel"), Whole("row"), Whole("instrument"), bars);
        if (plan.Problem is { } problem)
        {
            Say(problem);
            return false;
        }

        if (!await Controller.AddFills(plan.Lines, given["as"] == "cells", "Took the notes of " + name)) return false;
        Controller.Set(now => now with { Pattern = Whole("pattern"), Row = Whole("row"), Channel = Whole("channel") });
        string left = plan.Said();
        if (left.Length > 0) Ask("What does not come along", left, ["OK"]);
        return true;
    }

    private static int Note(string text) => CellCodec.NoteOf(text) - 1;

    private IReadOnlyDictionary<string, string>? Values(TrackerCommandInfo ask)
    {
        Dictionary<string, string> start = ask.Fields.ToDictionary(f => f.Name, f => f.Default, StringComparer.Ordinal);
        return Answered is { } test ? test(ask, start) : TrackerCommandDialog.Ask(Window.GetWindow(this), ask, start);
    }

    /// <summary>Gets or sets what picks from a list in a test, instead of a window: the title and the list.</summary>
    internal Func<string, IReadOnlyList<string>, string?>? Picked { get; set; }

    private string? Pick(string title, IReadOnlyList<string> all) => all.Count == 1 ? all[0] : Picked is { } test ? test(title, all) : TrackerPickWindow.Ask(Window.GetWindow(this), title, all);

    private async Task<(string Text, string Block)?> PickSongAsync(TrackerSongs songs, string title, bool instruments)
    {
        try
        {
            IReadOnlyList<string> names = await Task.Run(songs.Names);
            if (names.Count == 0)
            {
                Say("This project has no song.");
                return null;
            }

            if (Pick(title, names) is not { } song) return null;
            string text = await songs.Text(song);
            IReadOnlyList<string> blocks = await Task.Run(() => instruments ? songs.Sound.Playable(songs.Parse(text)) : songs.Sound.Sounding(songs.Parse(text)));
            if (blocks.Count == 0)
            {
                Say(instruments ? $"{song} has no block that plays notes." : $"{song} has no block that gives a sound.");
                return null;
            }

            return Pick(instruments ? "The instrument" : "The block that sounds", blocks) is { } block ? (text, block) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            Tell("From the song", ex.Message);
            return null;
        }
    }

    // one at a time: a second one stops the first, and so does closing the editor
    private async Task<T?> MakeAsync<T>(string what, Func<CancellationToken, Task<T>> make)
        where T : class
    {
        songWork?.Cancel();
        using CancellationTokenSource mine = new();
        songWork = mine;
        CancellationToken token = mine.Token;
        Say(what);
        try
        {
            return await Task.Run(() => make(token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Tell("From the song", ex.Message);
            return null;
        }
        finally
        {
            if (ReferenceEquals(songWork, mine)) songWork = null;
        }
    }

    // an error of long work is a window too: the status line goes back to the place of the cursor after a few seconds
    private void Tell(string title, string problem)
    {
        Say(problem);
        Ask(title, problem, ["OK"]);
    }

    private async Task<string?> WriteAsync(Func<string> write)
    {
        try
        {
            return await Task.Run(write);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            Tell("From the song", ex.Message);
            return null;
        }
    }
}
